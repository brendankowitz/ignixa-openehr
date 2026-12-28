"""Official evidence is restricted to matching, canonical stages (INV-1)."""

import json
from pathlib import Path

import pytest

import run_cnf
import runner
from report_helpers import named
from run_dir_helpers import CHECKS_PASS, CORE_CONFIG, stage_dir


@pytest.mark.parametrize("operation", ["report", "variant", "evidence"])
@pytest.mark.parametrize(
    ("change", "message"),
    [
        ("marker", "supplementary stage"),
        ("dirty", "dirty server build"),
        ("overlays", "differ from the committed profile"),
        ("compatibility", "differ from the committed profile"),
        ("legacy", "lacks overlay provenance"),
        ("profile", "does not match reporting profile"),
    ],
)
def test_given_ineligible_stage_when_used_as_official_evidence_then_refused(cli, tmp_path, capsys, monkeypatch, operation, change, message):
    stage = stage_dir(tmp_path, "bad", {"A": "PASS"})
    path = stage / "run.json"
    meta = json.loads(path.read_text(encoding="utf-8"))
    if change == "marker":
        meta["supplementary"] = True
    elif change == "dirty":
        meta["server"]["commit"] += "-dirty"
    elif change == "overlays":
        meta["cnf"]["overlays"] = [".work/corrected"]
    elif change == "compatibility":
        meta["server"]["compatibility"] = {}
    elif change == "legacy":
        del meta["cnf"]["overlays"]
    else:
        meta["cnf"]["profile"] = "STANDARD"
    path.write_text(json.dumps(meta), encoding="utf-8")

    evidence = "test/conformance/evidence/test-evidence.json"
    if operation == "variant":
        args = ["--report-only", stage_dir(tmp_path, "primary", {"A": "PASS"}), "--variant", stage]
    elif operation == "evidence":
        exception = named("EX", ("I_EHR_SERVICE/a.robot::A",), evidence=evidence)
        monkeypatch.setattr(runner, "load_named_exceptions", lambda _: [exception])
        monkeypatch.setattr(runner, "REPO_ROOT", tmp_path)
        args = ["--report-only", stage, "--write-evidence", "EX"]
    else:
        args = ["--report-only", stage]

    assert cli(*args) == 2
    assert message in capsys.readouterr().err
    assert not cli.written
    assert not (tmp_path / evidence).exists()


@pytest.mark.parametrize("bad_extension", ["json", "markdown"])
def test_given_wrong_supplementary_filenames_when_requested_then_refused_before_run(cli, tmp_path, monkeypatch, capsys, bad_extension):
    config = dict(CORE_CONFIG, supplementary=True, report={
        "json": "conformance-supplementary-probe.json", "markdown": "conformance-supplementary-probe.md",
    })
    config["report"][bad_extension] = CORE_CONFIG["report"][bad_extension]
    path = tmp_path / "supplementary.json"
    path.write_text(json.dumps(config), encoding="utf-8")
    monkeypatch.setattr(runner, "_run", lambda *_: pytest.fail("must refuse before running"))

    assert cli("--config", path) == 2
    assert "filenames must start with conformance-supplementary-" in capsys.readouterr().err
    assert not cli.written


@pytest.mark.parametrize("profile", ["CORE", "STANDARD"])
def test_given_dirty_stage_when_replayed_for_supplementary_report_then_only_matching_profile_is_allowed(
    cli, tmp_path, capsys, profile
):
    config = dict(CORE_CONFIG, supplementary=True, report={
        "json": "conformance-supplementary-probe.json", "markdown": "conformance-supplementary-probe.md",
    })
    path = tmp_path / "supplementary.json"
    path.write_text(json.dumps(config), encoding="utf-8")
    stage = stage_dir(tmp_path, "dirty", {"A": "PASS"}, profile=profile, server_commit="c0ffee-dirty")

    if profile == "CORE":
        assert cli("--config", path, "--report-only", stage) == 0
        [report] = cli.written
        assert report["supplementary"] is True
        assert report["server"]["commit"] == "c0ffee-dirty"
    else:
        assert cli("--config", path, "--report-only", stage) == 2
        assert "does not match reporting profile" in capsys.readouterr().err
        assert not cli.written


def test_given_edited_worktree_profile_when_effective_config_checked_then_head_is_authoritative(tmp_path, monkeypatch):
    committed = CORE_CONFIG
    working = dict(committed, overlays=["scratch/fixtures"])
    default = tmp_path / "test" / "conformance" / "conformance.json"
    default.parent.mkdir(parents=True)
    default.write_text(json.dumps(working), encoding="utf-8")

    def git(*args):
        assert args == ("show", "HEAD:test/conformance/conformance.json")
        return json.dumps(committed)

    monkeypatch.setattr(runner, "_git", git)
    monkeypatch.setattr(runner, "REPO_ROOT", tmp_path)
    monkeypatch.setattr(runner, "CONFORMANCE_DIR", default.parent)

    assert runner._effective_config(run_cnf.parse_args(["--config", str(default)])).supplementary


@pytest.mark.parametrize("change", ["overlays", "compatibility"])
def test_given_noncanonical_inputs_when_runner_writes_metadata_then_stage_is_marked(tmp_path, monkeypatch, change):
    # Use real git HEAD input even when the working copy's official config has been edited.
    document = json.loads(runner._git("show", "HEAD:test/conformance/conformance.json"))
    document["suites"] = [{"id": "I_EHR_SERVICE", "title": "EHR"}]
    document["layoutShim"] = {"allowedSuites": []}
    document["report"] = {"json": "conformance-supplementary-probe.json", "markdown": "conformance-supplementary-probe.md"}
    argv = []
    if change == "overlays":
        document["overlays"] = ["scratch/fixture-overlay", *document["overlays"][1:]]
    else:
        argv = ["--compat", "Api:Compatibility:EmbedEhrStatusInEhr=false"]
    path = tmp_path / "config.json"
    path.write_text(json.dumps(document), encoding="utf-8")
    stage = tmp_path / "run"

    def stage_fixture(config, destination, shim_enabled):
        leaf = destination / "robot" / "I_EHR_SERVICE" / "a.robot"
        leaf.parent.mkdir(parents=True)
        leaf.write_text("*** Test Cases ***\nOffline\n    No Operation\n", encoding="utf-8")
        assert list(config.overlays) == document["overlays"]
        return destination / "robot", None

    class OfflineServer:
        def __init__(self, *_):
            pass

        def __enter__(self):
            return self

        def __exit__(self, *_):
            pass

        def wait_until_ready(self, *_):
            pass

    monkeypatch.setattr(runner, "new_run_id", lambda _: str(stage))
    monkeypatch.setattr(runner, "_stage", stage_fixture)
    monkeypatch.setattr(runner, "locate_web_dll", lambda *_: None)
    monkeypatch.setattr(runner, "ServerProcess", OfflineServer)
    monkeypatch.setattr(runner, "check_tenant_zero_unreachable", lambda *_: CHECKS_PASS[0])
    monkeypatch.setattr(runner, "check_tenant_isolation", lambda *_: CHECKS_PASS[1])
    monkeypatch.setattr(runner, "load_named_exceptions", lambda _: [])
    written = []
    monkeypatch.setattr(runner, "write_reports", lambda report, *_: written.append(report))

    assert runner.execute(run_cnf.parse_args(["--config", str(path), "--no-build", *argv])) == 0

    metadata = json.loads((stage / "run.json").read_text(encoding="utf-8"))
    assert metadata["cnf"]["overlays"] == document["overlays"]
    assert metadata["supplementary"] is True
    assert written[0]["supplementary"] is True


_CONFORMANCE = Path(__file__).resolve().parent.parent
_OFFICIAL = {"CORE": "conformance.json", "STANDARD": "standard.json"}
_VARIANTS = ["conformance-supplementary-core-variant-config.json", "conformance-supplementary-standard-variant-config.json"]


def _supplementary(config_path):
    return runner._effective_config(run_cnf.parse_args(["--config", str(config_path)])).supplementary


@pytest.mark.parametrize("profile", sorted(_OFFICIAL))
def test_given_committed_official_configs_when_effective_config_checked_then_they_stay_official(profile):
    assert not _supplementary(_CONFORMANCE / _OFFICIAL[profile])


@pytest.mark.parametrize("variant", _VARIANTS)
def test_given_committed_variant_configs_when_effective_config_checked_then_they_are_supplementary(variant):
    assert _supplementary(_CONFORMANCE / variant)


@pytest.mark.parametrize("profile", sorted(_OFFICIAL))
@pytest.mark.parametrize("registry", [
    "test/conformance/conformance-supplementary-standard-variant-exceptions.json",
    "test/conformance/conformance-supplementary-core-variant-exceptions.json",
    "test/conformance/standard-exceptions.json",
    "test/conformance/named-exceptions.json",
    "test/conformance/other-exceptions.json",
])
def test_given_official_inputs_when_the_named_exceptions_registry_is_not_the_committed_one_then_it_is_supplementary(
    tmp_path, profile, registry,
):
    document = json.loads((_CONFORMANCE / _OFFICIAL[profile]).read_text(encoding="utf-8"))
    if registry == document["namedExceptions"]:
        assert not _supplementary(_CONFORMANCE / _OFFICIAL[profile])  # the committed registry itself stays official
        return
    document["namedExceptions"] = registry
    path = tmp_path / "config.json"
    path.write_text(json.dumps(document), encoding="utf-8")
    assert _supplementary(path)
