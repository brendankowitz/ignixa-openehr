"""Offline checks for generate_oracle.py safety rules (no Docker; network only to in-process loopback
test servers).

Run: python vendor/ehrbase-oracle/tools/test_generate_oracle.py
"""

from __future__ import annotations

import contextlib
import http.server
import io
import json
import shutil
import sys
import tempfile
import threading
import unittest
import urllib.request
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_oracle as g  # noqa: E402


def make_capture(root: Path, files: dict[str, str], generator: str = g.GENERATOR_MARKER) -> Path:
    out = g.Captures(root)
    for rel, text in files.items():
        out.write(rel, text, {"stage": "test"})
    out.write_manifest({"generator": generator})
    return root


def cli(*argv: str) -> tuple[int, str]:
    err = io.StringIO()
    with redirect_stdout(io.StringIO()), redirect_stderr(err):
        code = g.main(list(argv))
    return code, err.getvalue()


def snapshot(root: Path) -> dict[str, bytes]:
    return {p.relative_to(root).as_posix(): p.read_bytes() for p in root.rglob("*") if p.is_file()}


class CompareTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))

    def test_missing_trees_are_invalid_not_identical(self):
        self.assertEqual(cli("compare", str(self.tmp / "a"), str(self.tmp / "b"))[0], 2)

    def test_empty_trees_are_invalid_not_identical(self):
        (self.tmp / "a").mkdir(), (self.tmp / "b").mkdir()
        self.assertEqual(cli("compare", str(self.tmp / "a"), str(self.tmp / "b"))[0], 2)

    def test_manifest_without_files_is_invalid(self):
        for name in "ab":
            make_capture(self.tmp / name, {})
        code, err = cli("compare", str(self.tmp / "a"), str(self.tmp / "b"))
        self.assertEqual(code, 2)
        self.assertIn("lists no captured files", err)

    def test_foreign_manifest_is_invalid(self):
        make_capture(self.tmp / "a", {"x.json": "{}\n"}, generator="something-else")
        make_capture(self.tmp / "b", {"x.json": "{}\n"})
        self.assertEqual(cli("compare", str(self.tmp / "a"), str(self.tmp / "b"))[0], 2)

    def test_tampered_or_unlisted_or_missing_file_is_invalid(self):
        make_capture(self.tmp / "b", {"x.json": "{}\n"})
        for mutate in (lambda a: (a / "x.json").write_text("[]\n"),
                       lambda a: (a / "extra.json").write_text("{}\n"),
                       lambda a: (a / "x.json").unlink()):
            a = make_capture(self.tmp / "a", {"x.json": "{}\n"})
            mutate(a)
            self.assertEqual(cli("compare", str(a), str(self.tmp / "b"))[0], 2)
            shutil.rmtree(a)

    def test_valid_trees_compare(self):
        make_capture(self.tmp / "a", {"x.json": "{}\n", "d/y.txt": "1\n"})
        make_capture(self.tmp / "b", {"x.json": "{}\n", "d/y.txt": "1\n"})
        self.assertEqual(cli("compare", str(self.tmp / "a"), str(self.tmp / "b"))[0], 0)
        make_capture(self.tmp / "c", {"x.json": "{}\n", "d/y.txt": "2\n"})
        self.assertEqual(cli("compare", str(self.tmp / "a"), str(self.tmp / "c"))[0], 1)


class OutputProtectionTests(unittest.TestCase):
    """`run` must refuse unsafe destinations before touching .env, Docker or any file."""

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        patcher = mock.patch.object(g, "ensure_env", side_effect=AssertionError("run passed output checks"))
        self.ensure_env = patcher.start()
        self.addCleanup(patcher.stop)

    def assert_refused(self, out: Path, *extra: str) -> None:
        code, err = cli("run", "--out", str(out), *extra)
        self.assertEqual(code, 2, err)
        self.ensure_env.assert_not_called()

    def test_protected_roots_are_refused(self):
        for out in (g.REPO, g.VENDOR, g.ORACLE_ROOT, g.TOOLS, g.TOOLS / "captures",
                    g.VENDOR / "openehr-cnf-templates", g.VENDOR / "openehr-cnf-compositions" / "x"):
            with self.subTest(out=out):
                self.assert_refused(out, "--replace")

    def test_non_empty_directory_needs_replace(self):
        tree = make_capture(self.tmp / "out", {"x.json": "{}\n"})
        before = snapshot(tree)
        self.assert_refused(tree)
        self.assertEqual(snapshot(tree), before)

    def test_replace_refuses_tree_that_only_mentions_the_marker(self):
        out = self.tmp / "out"
        out.mkdir()
        (out / "manifest.json").write_text(json.dumps({"note": g.GENERATOR_MARKER}))
        (out / "precious.txt").write_text("keep")
        before = snapshot(out)
        self.assert_refused(out, "--replace")
        self.assertEqual(snapshot(out), before)

    def test_replace_refuses_capture_with_unlisted_file(self):
        tree = make_capture(self.tmp / "out", {"x.json": "{}\n"})
        (tree / "notes.md").write_text("mine")
        before = snapshot(tree)
        self.assert_refused(tree, "--replace")
        self.assertEqual(snapshot(tree), before)

    def test_leftover_staging_is_refused(self):
        (self.tmp / ".out.staging").mkdir()
        self.assert_refused(self.tmp / "out")


class InstallTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))

    def test_install_replaces_valid_capture(self):
        out = make_capture(self.tmp / "out", {"old.json": "{}\n"})
        approved = g.tree_fingerprint(g.validate_capture(out))
        staging = make_capture(self.tmp / ".out.staging", {"new.json": "{}\n"})
        g._install(staging, out, approved)
        self.assertEqual(sorted(snapshot(out)), ["manifest.json", "new.json"])
        self.assertFalse(staging.exists())
        self.assertFalse((self.tmp / ".out.retired").exists())

    def test_install_keeps_existing_tree_changed_during_run(self):
        out = make_capture(self.tmp / "out", {"old.json": "{}\n"})
        approved = g.tree_fingerprint(g.validate_capture(out))
        (out / "old.json").write_text("edited")
        before = snapshot(out)
        staging = make_capture(self.tmp / ".out.staging", {"new.json": "{}\n"})
        with self.assertRaises(g.OracleError):
            g._install(staging, out, approved)
        self.assertEqual(snapshot(out), before)
        self.assertTrue(staging.exists())


class StagedInstallTests(unittest.TestCase):
    """`run` re-checks the destination at install time against what it approved at start.

    Docker and the stacks are stubbed; `during` runs while the run is "in progress" (inside the AQL
    stage), which is when a foreign process could change the destination.
    """

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        self.out = self.tmp / "out"

    def run_with(self, during, *flags: str) -> tuple[int, str]:
        class FakeClient:
            def __init__(self, env):
                pass

            def call(self, method, path, **_):
                return g.Response(200, "application/json", None, b"{}")

        def fake_corpus(client, norm, out):
            out.write("aql/summary.json", {"queries": 0}, {"stage": "aql"})
            during()

        patches = [mock.patch.object(g, "ensure_env", return_value={}),
                   mock.patch.object(g, "Client", FakeClient),
                   mock.patch.object(g, "owned_stack", lambda client: contextlib.nullcontext()),
                   mock.patch.object(g, "inventory", return_value=[]),
                   mock.patch.object(g, "source_uuids", return_value=frozenset()),
                   mock.patch.object(g, "capture_templates", return_value=({}, [])),
                   mock.patch.object(g, "capture_formats"),
                   mock.patch.object(g, "capture_variants"),
                   mock.patch.object(g, "seed_aql", return_value={}),
                   mock.patch.object(g, "run_corpus", fake_corpus)]
        with contextlib.ExitStack() as stack:
            for patcher in patches:
                stack.enter_context(patcher)
            return cli("run", "--out", str(self.out), *flags)

    def assert_refused_and_kept(self, result, expected: dict[str, bytes]) -> None:
        code, err = result
        self.assertEqual(code, 2, err)
        self.assertEqual(snapshot(self.out), expected, "the destination changed")
        self.assertIn("aql/summary.json", snapshot(self.tmp / ".out.staging"), "the staged run was discarded")
        self.assertFalse((self.tmp / ".out.retired").exists())

    def test_unchanged_approved_capture_is_replaced(self):
        make_capture(self.out, {"old.json": "{}\n"})
        self.assertEqual(self.run_with(lambda: None, "--replace")[0], 0)
        self.assertIn("aql/summary.json", snapshot(self.out))
        self.assertNotIn("old.json", snapshot(self.out))
        self.assertFalse((self.tmp / ".out.staging").exists())

    def test_absent_destination_is_installed(self):
        self.assertEqual(self.run_with(lambda: None)[0], 0)
        self.assertIn("aql/summary.json", snapshot(self.out))

    def test_approved_capture_swapped_for_another_valid_capture_is_kept(self):
        make_capture(self.out, {"old.json": "{}\n"})

        def swap():
            shutil.rmtree(self.out)
            make_capture(self.out, {"foreign.json": "{}\n"})

        result = self.run_with(swap, "--replace")
        self.assert_refused_and_kept(result, snapshot(make_capture(self.tmp / "expect", {"foreign.json": "{}\n"})))

    def test_approved_capture_edited_during_run_is_kept(self):
        make_capture(self.out, {"old.json": "{}\n"})
        result = self.run_with(lambda: (self.out / "old.json").write_text("edited"), "--replace")
        expected = snapshot(make_capture(self.tmp / "expect", {"old.json": "{}\n"}))
        expected["old.json"] = b"edited"
        self.assert_refused_and_kept(result, expected)

    def test_capture_that_appears_in_an_absent_destination_is_kept(self):
        result = self.run_with(lambda: make_capture(self.out, {"foreign.json": "{}\n"}), "--replace")
        self.assert_refused_and_kept(result, snapshot(make_capture(self.tmp / "expect", {"foreign.json": "{}\n"})))

    def test_approved_capture_replaced_by_a_link_is_not_followed(self):
        make_capture(self.out, {"old.json": "{}\n"})
        twin = self.tmp / "twin"
        shutil.copytree(self.out, twin)
        before = snapshot(twin)

        def relink():
            shutil.rmtree(self.out)
            try:
                self.out.symlink_to(twin, target_is_directory=True)
            except (OSError, NotImplementedError) as exc:
                self.skipTest(f"cannot create a directory symlink here: {exc}")

        code, err = self.run_with(relink, "--replace")
        self.assertEqual(code, 2, err)
        self.assertEqual(snapshot(twin), before)
        self.assertTrue(self.out.is_symlink())


class StackOwnershipTests(unittest.TestCase):
    def test_existing_project_resources_are_refused_and_not_removed(self):
        with mock.patch.object(g, "_project_resources", return_value={"containers": ["abc"], "networks": [], "volumes": []}), \
                mock.patch.object(g, "_compose") as compose, mock.patch.object(g, "stack_down") as down:
            with self.assertRaises(g.OracleError):
                with g.owned_stack(mock.Mock()):
                    self.fail("body must not run")
        compose.assert_not_called()
        down.assert_not_called()

    def test_stack_started_by_run_is_removed_even_when_up_fails(self):
        with mock.patch.object(g, "_project_resources", return_value={"containers": [], "networks": [], "volumes": []}), \
                mock.patch.object(g, "_compose", side_effect=g.OracleError("up failed")), \
                mock.patch.object(g, "stack_down") as down:
            with self.assertRaises(g.OracleError):
                with g.owned_stack(mock.Mock()):
                    self.fail("body must not run")
        down.assert_called_once_with()

    def test_explicit_down_removes_project(self):
        with mock.patch.object(g, "ensure_env"), mock.patch.object(g, "stack_down") as down:
            self.assertEqual(cli("down")[0], 0)
        down.assert_called_once_with()


class FlatTransformTests(unittest.TestCase):
    FLAT = {
        "t/category|code": "433",
        "t/start_time": "2020-01-01T10:00:00Z",
        "t/setting|code": "238",
        "t/setting|value": "other care",
        "t/setting|terminology": "openehr",
        "t/_participation:0|function": "requester",
        "t/_participation:0/relationship|code": "10",
        "t/composer|name": "Dr. X",
        "t/composer|id": "1234",
        "t/obs/value": "5",
    }

    def test_ctx_transform_renames_without_changing_values_and_keeps_unmapped_keys(self):
        payload, key_map, implied, unmapped = g.flat_to_ctx(self.FLAT)
        self.assertEqual(key_map, {"t/start_time": "ctx/time", "t/setting|code": "ctx/setting",
                                   "t/_participation:0|function": "ctx/participation_function:0"})
        self.assertEqual(implied, ["t/setting|value", "t/setting|terminology"])
        self.assertEqual(unmapped, ["t/_participation:0/relationship|code"])
        for source, target in key_map.items():
            self.assertEqual(payload[target], self.FLAT[source])
        self.assertEqual(payload["t/_participation:0/relationship|code"], "10")
        self.assertEqual(payload["t/composer|id"], "1234")
        self.assertEqual(len(payload), len(self.FLAT) - len(implied))

    def test_non_openehr_setting_is_not_implied(self):
        flat = {**self.FLAT, "t/setting|terminology": "local"}
        payload, key_map, implied, unmapped = g.flat_to_ctx(flat)
        self.assertEqual(implied, [])
        self.assertIn("t/setting|code", unmapped)
        self.assertNotIn("ctx/setting", payload)

    def test_lossy_diagnostic_reports_every_dropped_key(self):
        payload, _, _, unmapped = g.flat_to_ctx(self.FLAT)
        lossy, dropped = g.flat_lossy_diagnostic(payload, unmapped, "t")
        self.assertEqual(set(dropped), {"t/_participation:0/relationship|code", "t/composer|id"})
        self.assertTrue(all(dropped.values()))
        self.assertEqual(set(payload) - set(lossy), set(dropped))
        self.assertEqual(lossy["t/composer|name"], "Dr. X")


class PathLayoutTests(unittest.TestCase):
    CASE_FILES = ("canonical.json", "canonical.xml", "flat.json", "structured.json", "stages.json",
                  "reingest-flat.json", "reingest-structured.json", "reingest-flat-ctx.json")
    DIAGNOSTIC_FILES = ("flat-lossy-input.json", "flat-lossy-readback.json", "flat-lossy-stage.json")

    def test_every_fixture_has_a_unique_case_id_within_the_path_budget(self):
        sources = [f.source for f, d in g.inventory() if "format-capture" in d.uses]
        ids = [g.case_id(s) for s in sources]
        self.assertGreater(len(sources), 0)
        self.assertEqual(len(set(ids)), len(ids))
        longest = max(
            [f"{root}/{i}/{name}" for root in ("compositions", "variants/compositions") for i in ids
             for name in self.CASE_FILES]
            + [f"diagnostics/{group}/{i}/{name}" for group in ("compositions", "variants") for i in ids
               for name in self.DIAGNOSTIC_FILES],
            key=len)
        self.assertLessEqual(len(longest), g.MAX_CAPTURE_PATH, longest)

    def test_case_id_is_stable_and_distinguishes_repeated_file_names(self):
        a = g.case_id("openehr-cnf-compositions/x/minimal.composition.json")
        b = g.case_id("openehr-cnf-compositions/y/minimal.composition.json")
        self.assertNotEqual(a, b)
        self.assertEqual(a, g.case_id("openehr-cnf-compositions/x/minimal.composition.json"))
        self.assertTrue(a.startswith("minimal.composition.json-"))

    def test_overlong_capture_path_is_refused(self):
        tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        with self.assertRaises(g.OracleError):
            g.Captures(tmp).write("x" * (g.MAX_CAPTURE_PATH + 1), "{}", {})
        self.assertEqual(list(tmp.iterdir()), [])


class EmitterFieldReportTests(unittest.TestCase):
    CANONICAL = {"_type": "COMPOSITION", "uid": {"value": "u"},
                 "origin": {"value": "2021-01-01T00:00:00Z"},     # not emitted, re-derived differently
                 "mode": {"code_string": "193"},                   # not emitted, re-derived equal
                 "relationship": {"value": "sister",               # emitted, refused, dropped by diagnostic,
                                  "terminology": "openehr"},       # ...even where the value recurs elsewhere
                 "magnitude": 10,                                  # emitted as 10.0 and kept
                 "rm_version": "1.0.2"}                            # emitted and posted, altered by the server
    FLAT = {"t/_uid": "u", "t/rel|value": "sister", "t/rel|terminology": "openehr", "t/m|magnitude": 10.0,
            "t/v": "1.0.2", "t/category|terminology": "openehr"}
    LOSSY = {"t/m|magnitude": 10.0, "t/v": "1.0.2", "t/category|terminology": "openehr"}
    DIFF = [{"op": "changed", "path": "/origin/value"}, {"op": "removed", "path": "/relationship"},
            {"op": "changed", "path": "/rm_version"}, {"op": "added", "path": "/other/0"}]

    def report(self, **overrides):
        case = {"case": "c", "canonical": self.CANONICAL, "flat": self.FLAT, "structured": {"x": ["sister", 10]},
                "lossy_input": self.LOSSY, "lossy_diff": self.DIFF, **overrides}
        return g.emitter_field_report([case])

    def test_classifies_emitter_omission_separately_from_parser_and_diagnostic_losses(self):
        fields = {r["field"]: r for r in self.report()["fields"]}
        self.assertEqual(fields["origin/value"]["flat_omitted_lost"], 1)
        self.assertEqual(fields["mode/code_string"]["flat_omitted_restored"], 1)
        self.assertEqual(fields["relationship/value"]["diagnostic_dropped_lost"], 1)
        self.assertEqual(fields["relationship/terminology"]["diagnostic_dropped_lost"], 1)
        self.assertNotIn("parser_altered", fields["relationship/terminology"])
        self.assertNotIn("absent_from_flat", fields["relationship/value"])
        self.assertEqual(fields["rm_version"]["parser_altered"], 1)
        self.assertNotIn("magnitude", fields)
        self.assertNotIn("uid/value", fields)
        self.assertEqual(fields["rm_version"]["absent_from_structured"], 1)

    def test_added_readback_content_is_listed_and_missing_readback_is_not_classified(self):
        self.assertEqual(self.report()["lossy_readback_added"], [{"path": "/other/#", "count": 1, "example_case": "c"}])
        report = self.report(lossy_input=None, lossy_diff=None)
        self.assertEqual(report["cases_with_lossy_readback"], 0)
        fields = {r["field"]: r for r in report["fields"]}
        self.assertEqual(set(fields["origin/value"]), {"field", "leaves", "cases", "example",
                                                        "absent_from_flat", "absent_from_structured"})


class CorpusParameterTests(unittest.TestCase):
    """query_parameters reach EHRbase resolved; the unbound probe is still sent without them."""

    EHR = "0b4d5f0e-1111-4c8b-9b2e-aaaaaaaaaaaa"
    COMP = "0b4d5f0e-2222-4c8b-9b2e-bbbbbbbbbbbb"

    def setUp(self):
        self.norm = g.Normalizer(frozenset(), g.RunWindow(g.dt.datetime.now(g.dt.timezone.utc)))
        self.norm.name_uuid(self.EHR, "EHR:EHR01")
        self.norm.name_uuid(self.COMP, "COMPOSITION:EHR01/minimal_observation_1")
        corpus = json.loads(g.CORPUS_FILE.read_text(encoding="utf-8"))
        self.queries = {q["id"]: q for q in corpus["queries"]}

    def test_run_corpus_sends_bound_parameters_and_records_them_as_placeholders(self):
        sent = []

        class FakeClient:
            def call(_, method, path, *, body, content_type):
                request = json.loads(body)
                sent.append(request)
                if "query_parameters" not in request:
                    return g.Response(400, "application/json", None,
                                      b'{"error":"Bad Request","message":"Only primitive operands are supported"}')
                rows = [[f"{self.COMP}::ehrdb::1", "minimal_observation.en.v1"]]
                return g.Response(200, "application/json", None, json.dumps({"meta": {}, "rows": rows}).encode())

        tmp = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, tmp)
        corpus = tmp / "corpus.json"
        corpus.write_text(json.dumps({"queries": [self.queries["where-parameter-probe"],
                                                  self.queries["where-parameter-bound"]]}), encoding="utf-8")
        out = g.Captures(tmp / "out")
        with mock.patch.object(g, "CORPUS_FILE", corpus):
            g.run_corpus(FakeClient(), self.norm, out)

        self.assertEqual(set(sent[0]), {"q"})
        self.assertEqual(sent[1]["query_parameters"], {"ehr_id": self.EHR, "template_id": "minimal_observation.en.v1"})
        self.assertIn("$ehr_id", sent[1]["q"])
        bound = json.loads((tmp / "out/aql/results/where-parameter-bound.json").read_text(encoding="utf-8"))
        self.assertEqual(bound["query_parameters"]["ehr_id"], "{{EHR:EHR01}}")
        self.assertEqual((bound["outcome"], bound["response"]["rows"]),
                         ("result", [["{{COMPOSITION:EHR01/minimal_observation_1}}::{{SYSTEM_ID}}::1",
                                      "minimal_observation.en.v1"]]))
        probe = json.loads((tmp / "out/aql/results/where-parameter-probe.json").read_text(encoding="utf-8"))
        self.assertEqual((probe["outcome"], "query_parameters" in probe), ("refused", False))

    def test_binding_a_name_absent_from_q_fails_the_run(self):
        query = dict(self.queries["where-parameter-bound"], query_parameters={"ehrid": "{{EHR:EHR01}}"})
        with self.assertRaisesRegex(g.OracleError, r"binds \$ehrid"):
            g.corpus_request(query, self.norm)


class CorpusIdTests(unittest.TestCase):
    """Corpus ids become file names, so they are validated before any request or write."""

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        self.norm = g.Normalizer(frozenset(), g.RunWindow(g.dt.datetime.now(g.dt.timezone.utc)))

    def corpus(self, *ids) -> Path:
        path = self.tmp / "corpus.json"
        path.write_text(json.dumps({"queries": [
            {"id": i, "title": "t", "features": ["count"], "q": "SELECT COUNT(e) FROM EHR e", "ordered": True}
            for i in ids]}), encoding="utf-8")
        return path

    def test_unsafe_ids_are_refused_before_any_request_or_write(self):
        class NoClient:
            def call(*_, **__):
                raise AssertionError("a query was sent")

        for bad in ("../escape", "a/b", "a\\b", "Upper", "-lead", "", "a b", "a.json", "a:b", 7):
            with self.subTest(id=bad):
                out = g.Captures(self.tmp / "out")
                with mock.patch.object(g, "CORPUS_FILE", self.corpus("ok-first", bad)):
                    with self.assertRaisesRegex(g.OracleError, "corpus id"):
                        g.run_corpus(NoClient(), self.norm, out)
                self.assertFalse((self.tmp / "out").exists())
                self.assertFalse((self.tmp / "escape.json").exists())

    def test_the_committed_corpus_ids_are_valid(self):
        ids = [q["id"] for q in json.loads(g.CORPUS_FILE.read_text(encoding="utf-8"))["queries"]]
        self.assertTrue(all(g.re.fullmatch(r"[a-z0-9][a-z0-9-]*", i) for i in ids))
        self.assertEqual(len(ids), len(set(ids)))

    def test_run_refuses_an_unsafe_corpus_before_docker(self):
        with mock.patch.object(g, "CORPUS_FILE", self.corpus("../x")), \
                mock.patch.object(g, "ensure_env", side_effect=AssertionError("run passed corpus checks")) as env:
            code, err = cli("run", "--out", str(self.tmp / "out"))
        self.assertEqual(code, 2, err)
        self.assertIn("corpus id", err)
        env.assert_not_called()


class CaptureContainmentTests(unittest.TestCase):
    """Captures.write writes only regular files strictly inside its root."""

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        self.root, self.outside = self.tmp / "root", self.tmp / "outside"
        self.root.mkdir(), self.outside.mkdir()
        self.out = g.Captures(self.root)

    def assert_refused(self, rel) -> None:
        with self.assertRaises(g.OracleError):
            self.out.write(rel, "{}\n", {})
        self.assertEqual(list(self.outside.iterdir()), [])
        self.assertNotIn(rel, self.out.provenance)

    def test_non_portable_or_escaping_paths_are_refused(self):
        for rel in ("../outside/x.json", "a/../../outside/x.json", "/abs.json", "C:/x.json", "C:x.json",
                    "a\\..\\x.json", "\\\\host\\share\\x.json", "a//b.json", "./a.json", "a/./b.json", "",
                    "a/b.json:stream", "dir./x.json", "dir /x.json", "x.json.", "aux.json", "a/NUL", "a\x00b",
                    "a\x1fb.json"):
            with self.subTest(rel=rel):
                self.assert_refused(rel)

    def test_every_committed_capture_path_is_accepted(self):
        manifest = json.loads((g.ORACLE_ROOT / "captures" / "manifest.json").read_text(encoding="utf-8"))
        for entry in manifest["files"]:
            self.out.write(entry["path"], "{}\n", {})
        self.assertEqual(len(self.out.provenance), len(manifest["files"]))

    def link_dir(self, link: Path, target: Path) -> None:
        try:
            link.symlink_to(target, target_is_directory=True)
        except (OSError, NotImplementedError) as exc:
            self.skipTest(f"cannot create a directory symlink here: {exc}")

    def test_existing_directory_symlink_is_not_followed(self):
        self.link_dir(self.root / "link", self.outside)
        self.assert_refused("link/x.json")
        self.assert_refused("link/sub/x.json")

    @unittest.skipUnless(sys.platform == "win32", "NTFS junctions are Windows-only")
    def test_existing_junction_is_not_followed(self):
        import _winapi
        _winapi.CreateJunction(str(self.outside), str(self.root / "junction"))
        self.assert_refused("junction/x.json")

    def test_existing_file_symlink_is_not_written_through(self):
        target = self.tmp / "target.json"
        target.write_text("keep")
        try:
            (self.root / "f.json").symlink_to(target)
        except (OSError, NotImplementedError) as exc:
            self.skipTest(f"cannot create a file symlink here: {exc}")
        self.assert_refused("f.json")
        self.assertEqual(target.read_text(), "keep")

    def test_existing_hard_link_is_not_written_through(self):
        target = self.outside / "target.json"
        target.write_text("keep")
        g.os.link(target, self.root / "h.json")
        with self.assertRaises(g.OracleError):
            self.out.write("h.json", "{}\n", {})
        self.assertEqual(target.read_text(), "keep")

    def test_rewriting_an_own_file_is_allowed(self):
        self.out.write("d/x.json", "1\n", {})
        self.out.write("d/x.json", "2\n", {})
        self.assertEqual((self.root / "d/x.json").read_text(), "2\n")


class _Recorder(http.server.BaseHTTPRequestHandler):
    """Loopback test server: records each request; answers a configured redirect or status/body."""

    def _handle(self):
        length = int(self.headers.get("Content-Length") or 0)
        self.server.seen.append((self.command, self.path, dict(self.headers), self.rfile.read(length)))
        if self.server.redirect_to:
            self.send_response(self.server.redirect_status)
            self.send_header("Location", self.server.redirect_to)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        self.send_response(self.server.status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(self.server.body)))
        self.end_headers()
        self.wfile.write(self.server.body)

    do_GET = do_POST = _handle

    def log_message(self, *args):
        pass


class TransportTests(unittest.TestCase):
    """Credentials and payloads go only to the loopback API: no ambient proxy, no redirect."""

    DUMMY_ENV = {"ORACLE_API_PASSWORD": "dummy-not-a-secret", "ORACLE_API_ADMIN_PASSWORD": "dummy-not-a-secret"}

    def server(self, redirect_to=None, redirect_status=302, status=200, body=b"{}"):
        srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), _Recorder)
        srv.seen, srv.redirect_to, srv.redirect_status = [], redirect_to, redirect_status
        srv.status, srv.body = status, body
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        return srv

    @staticmethod
    def url(srv) -> str:
        return f"http://127.0.0.1:{srv.server_address[1]}"

    def test_ambient_proxy_settings_are_ignored(self):
        api, proxy = self.server(), self.server()
        env = {"HTTP_PROXY": self.url(proxy), "http_proxy": self.url(proxy), "NO_PROXY": "", "no_proxy": ""}
        with mock.patch.dict(g.os.environ, env), mock.patch.object(g, "BASE_URL", self.url(api) + "/ehrbase"):
            # Control: the default urllib opener does route this loopback URL through the proxy.
            urllib.request.urlopen(self.url(api) + "/control", timeout=10).close()
            self.assertEqual(len(proxy.seen), 1)
            resp = g.Client(self.DUMMY_ENV).call("POST", "/rest/x", body=b'{"q":"SELECT 1"}',
                                                 content_type="application/json")
        self.assertEqual(resp.status, 200)
        self.assertEqual(len(proxy.seen), 1, "the client sent a request through the ambient proxy")
        self.assertEqual([(m, p) for m, p, _, _ in api.seen], [("POST", "/ehrbase/rest/x")])

    def test_redirects_are_not_followed_even_to_loopback(self):
        for status in (302, 307):
            with self.subTest(status=status):
                target = self.server()
                api = self.server(redirect_to=self.url(target) + "/elsewhere", redirect_status=status)
                with mock.patch.object(g, "BASE_URL", self.url(api) + "/ehrbase"):
                    with self.assertRaisesRegex(g.OracleError, f"HTTP {status} redirect"):
                        g.Client(self.DUMMY_ENV).call("POST", "/rest/x", body=b"{}", content_type="application/json")
                self.assertEqual(len(api.seen), 1)
                self.assertEqual(target.seen, [], "the redirect was followed")

    def test_non_loopback_base_url_is_refused_before_sending(self):
        with mock.patch.object(g, "BASE_URL", "http://example.invalid/ehrbase"):
            with self.assertRaisesRegex(g.OracleError, "non-loopback"):
                g.Client(self.DUMMY_ENV).call("GET", "/rest/status")

    def test_response_bodies_are_bounded_for_success_and_error_statuses(self):
        cap = 64
        for status in (200, 400, 500):
            with self.subTest(status=status):
                at_cap, over_cap = self.server(status=status, body=b"x" * cap), \
                    self.server(status=status, body=b"x" * (cap + 1))
                with mock.patch.object(g, "MAX_RESPONSE_BYTES", cap, create=True):
                    with mock.patch.object(g, "BASE_URL", self.url(at_cap) + "/ehrbase"):
                        resp = g.Client(self.DUMMY_ENV).call("GET", "/rest/x")
                    self.assertEqual((resp.status, len(resp.body)), (status, cap))
                    with mock.patch.object(g, "BASE_URL", self.url(over_cap) + "/ehrbase"):
                        with self.assertRaisesRegex(g.OracleError, f"exceeds {cap} bytes"):
                            g.Client(self.DUMMY_ENV).call("GET", "/rest/x")

    def test_default_response_cap_is_far_above_the_largest_capture(self):
        largest = max(p.stat().st_size for p in (g.ORACLE_ROOT / "captures").rglob("*") if p.is_file())
        self.assertGreaterEqual(getattr(g, "MAX_RESPONSE_BYTES", 0), 16 * largest)


class EnvFileTests(unittest.TestCase):
    def test_new_env_file_is_private_and_an_existing_one_is_kept(self):
        tmp = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, tmp)
        env_file = tmp / ".env"
        with mock.patch.object(g, "ENV_FILE", env_file), mock.patch.object(g, "REPO", tmp), \
                redirect_stdout(io.StringIO()):
            first = g.ensure_env()
            second = g.ensure_env()
        self.assertEqual(set(first), set(g.SECRET_KEYS))
        self.assertTrue(all(len(v) == 48 for v in first.values()))
        self.assertEqual(first, second)
        if g.os.name == "posix":
            self.assertEqual(env_file.stat().st_mode & 0o777, 0o600)


if __name__ == "__main__":
    unittest.main()
