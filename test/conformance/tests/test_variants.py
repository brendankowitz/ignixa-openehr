"""Variant runs: a labelled second run (other storage, AQL) carried in the report of a primary run."""

import json
from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from report import assemble_report, render_markdown, variant_entry, with_variants
from report_helpers import collected, report_input
from run_metadata import build_run_metadata

PASSING = ("PASS", "")
CHECKS_PASS = [
    {"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"},
    {"id": "tenant-isolation", "status": "PASS", "detail": "ok"},
]


def report_of(statuses: dict[str, str], **overrides) -> dict:
    """An assembled report for suite I_EHR_SERVICE; `statuses` maps test name -> Robot status."""
    tests = [collected(f"I_EHR_SERVICE/a.robot::{name}", status, "400 != 201") for name, status in statuses.items()]
    fields = dict(runner_checks=CHECKS_PASS, suites=[("I_EHR_SERVICE", "EHR", tests)])
    fields.update(overrides)
    return assemble_report(report_input(**fields), [])


# --- the variant entry -------------------------------------------------------------------------------------------


@pytest.mark.parametrize(
    ("storage", "aql", "label"),
    [("SqlServer", True, "SqlServer, AQL on"), ("InMemory", False, "InMemory, AQL off"), ("SqlServer", False, "SqlServer, AQL off")],
)
def test_given_a_variant_when_its_entry_is_built_then_it_is_labelled_by_storage_and_aql(storage, aql, label):
    entry = variant_entry(report_of({"A": "PASS"}), report_of({"A": "PASS"}, storage=storage, aql_enabled=aql))

    assert entry["label"] == label


def test_given_a_variant_when_its_entry_is_built_then_it_carries_the_variant_server_summary_and_checks():
    variant = report_of({"A": "PASS", "B": "FAIL"}, storage="SqlServer", aql_enabled=True, compatibility={"Api:X": "true"})

    entry = variant_entry(report_of({"A": "PASS", "B": "FAIL"}), variant)

    assert list(entry) == ["label", "server", "cnf", "summary", "runnerChecks", "identicalOutcomes", "differingTests"]
    assert entry["server"] == variant["server"]
    assert entry["cnf"] == variant["cnf"]
    assert list(entry["server"]) == list(report_of({"A": "PASS"})["server"])
    assert entry["summary"] == variant["summary"]
    assert entry["runnerChecks"] == variant["runnerChecks"]


def test_given_identical_outcomes_when_compared_then_identical_and_no_differing_tests():
    entry = variant_entry(report_of({"A": "PASS", "B": "FAIL"}), report_of({"A": "PASS", "B": "FAIL"}, storage="SqlServer"))

    assert (entry["identicalOutcomes"], entry["differingTests"]) == (True, [])


def test_given_different_outcomes_when_compared_per_test_id_then_each_differing_test_is_listed_sorted():
    primary = report_of({"B": "PASS", "A": "PASS", "C": "FAIL"})
    variant = report_of({"B": "FAIL", "A": "PASS", "C": "PASS"}, storage="SqlServer")

    entry = variant_entry(primary, variant)

    assert entry["identicalOutcomes"] is False
    assert entry["differingTests"] == [
        {"id": "I_EHR_SERVICE/a.robot::B", "primary": "pass", "variant": "fail"},
        {"id": "I_EHR_SERVICE/a.robot::C", "primary": "fail", "variant": "pass"},
    ]


def test_given_a_test_present_in_only_one_run_when_compared_then_the_missing_side_is_null():
    entry = variant_entry(report_of({"A": "PASS", "Gone": "PASS"}), report_of({"A": "PASS", "New": "FAIL"}))

    assert entry["differingTests"] == [
        {"id": "I_EHR_SERVICE/a.robot::Gone", "primary": "pass", "variant": None},
        {"id": "I_EHR_SERVICE/a.robot::New", "primary": None, "variant": "fail"},
    ]


def test_given_a_variant_from_another_server_commit_when_its_entry_is_built_then_error():
    with pytest.raises(ConformanceError, match="server commit"):
        variant_entry(report_of({"A": "PASS"}, server_commit="abc"), report_of({"A": "PASS"}, server_commit="def"))


@pytest.mark.parametrize(("primary", "variant"), [("abc", "abc-dirty"), ("abc-dirty", "abc"), ("abc-dirty", "abc-dirty")])
def test_given_a_dirty_server_build_on_either_side_when_compared_then_error(primary, variant):
    with pytest.raises(ConformanceError, match="variant comparison requires clean server builds"):
        variant_entry(report_of({"A": "PASS"}, server_commit=primary), report_of({"A": "PASS"}, server_commit=variant))


@pytest.mark.parametrize(
    "cnf",
    [
        {"cnf_repository": "https://github.com/someone/fork-of-CNF"},
        {"cnf_commit": "0000000000000000000000000000000000000000"},
        {"profile": "FULL"},
    ],
)
def test_given_a_variant_of_another_cnf_repository_commit_or_profile_when_compared_then_error(cnf):
    with pytest.raises(ConformanceError, match="CNF"):
        variant_entry(report_of({"A": "PASS"}), report_of({"A": "PASS"}, **cnf))


# --- the report document -----------------------------------------------------------------------------------------


def test_given_no_variants_when_the_report_is_built_then_it_is_unchanged():
    report = report_of({"A": "PASS"})

    assert with_variants(report, []) == report
    assert "variants" not in with_variants(report, [])
    assert "Variant runs" not in render_markdown(report)


def test_given_variants_when_added_then_only_a_top_level_variants_array_is_appended():
    report = report_of({"A": "PASS"})
    entry = variant_entry(report, report_of({"A": "PASS"}, storage="SqlServer", aql_enabled=True))

    combined = with_variants(report, [entry])

    assert list(combined) == [*report, "variants"]
    assert combined["schemaVersion"] == "1.0"
    assert {key: combined[key] for key in report} == report
    assert combined["variants"] == [entry]


def test_given_a_variant_with_identical_outcomes_when_rendered_then_the_section_says_so():
    report = report_of({"A": "PASS"})
    combined = with_variants(report, [variant_entry(report, report_of({"A": "PASS"}, storage="SqlServer", aql_enabled=True))])

    markdown = render_markdown(combined)

    assert "## Variant runs" in markdown
    assert "### SqlServer, AQL on" in markdown
    assert "Outcomes identical to the primary run." in markdown


def test_given_a_variant_with_differing_outcomes_when_rendered_then_the_differing_tests_are_listed():
    primary = report_of({"A": "PASS", "B": "PASS"})
    combined = with_variants(primary, [variant_entry(primary, report_of({"A": "PASS", "B": "FAIL"}, storage="SqlServer"))])

    markdown = render_markdown(combined)

    assert "Outcomes identical" not in markdown
    assert "| `I_EHR_SERVICE/a.robot::B` | pass | fail |" in markdown


# --- the command line --------------------------------------------------------------------------------------------

CHECK_FAIL = [CHECKS_PASS[0], {"id": "tenant-isolation", "status": "FAIL", "detail": "x"}]


def stage_dir(tmp_path: Path, name: str, statuses: dict[str, str], **overrides) -> Path:
    """A completed run directory (robot/ deleted) for suite I_EHR_SERVICE with tests of the given Robot statuses."""
    import shutil

    stage = tmp_path / name
    suite_dir = stage / "robot" / "I_EHR_SERVICE"
    suite_dir.mkdir(parents=True)
    body = "".join(f"{test}\n    {'Log    ok' if status == 'PASS' else 'Fail    400 != 201'}\n" for test, status in statuses.items())
    (suite_dir / "a.robot").write_text(f"*** Test Cases ***\n{body}", encoding="utf-8")
    robot_run(
        str(suite_dir), output=str(stage / "results" / "I_EHR_SERVICE" / "output.xml"), log="NONE", report="NONE",
        stdout=None, stderr=None,
    )
    shutil.rmtree(stage / "robot")
    fields = dict(runner_checks=CHECKS_PASS, suites=[("I_EHR_SERVICE", "EHR", [])], server_commit="c0ffee")
    fields.update(overrides)
    inventory = {"I_EHR_SERVICE": [f"I_EHR_SERVICE/a.robot::{test}" for test in statuses]}
    (stage / "run.json").write_text(
        json.dumps(build_run_metadata(report_input(**fields), 1, 1, "DEBUG", inventory)), encoding="utf-8"
    )
    return stage


@pytest.fixture
def cli(monkeypatch):
    """run_cnf.main with no named exceptions; captures what would be written instead of writing docs/."""
    import run_cnf

    written: list[dict] = []
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.load_named_exceptions", lambda _: [])
    monkeypatch.setattr("runner.write_reports", lambda report, *_: written.append(report))

    def main(*arguments: str) -> int:
        return run_cnf.main([str(argument) for argument in arguments])

    main.written = written
    return main


def test_given_a_variant_option_when_arguments_are_parsed_then_it_is_repeatable_and_empty_by_default():
    import run_cnf

    assert run_cnf.parse_args(["--variant", "a", "--variant", "b"]).variant == ["a", "b"]
    assert run_cnf.parse_args([]).variant == []


def test_given_a_variant_without_report_only_when_run_then_exit_two_before_anything_runs(cli, tmp_path, monkeypatch, capsys):
    monkeypatch.setattr("runner._run", lambda *_: pytest.fail("nothing may run"))

    assert cli("--variant", tmp_path) == 2
    assert "--report-only" in capsys.readouterr().err
    assert cli.written == []


def test_given_a_passing_variant_with_identical_outcomes_when_reported_then_exit_zero_and_it_is_in_the_report(cli, tmp_path):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer", aql_enabled=True)

    assert cli("--report-only", primary, "--variant", variant) == 0
    [entry] = cli.written[0]["variants"]
    assert (entry["label"], entry["identicalOutcomes"]) == ("SqlServer, AQL on", True)


def test_given_two_variants_when_reported_then_both_are_listed_in_order(cli, tmp_path):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    first = stage_dir(tmp_path, "v1", {"A": "PASS"}, storage="SqlServer")
    second = stage_dir(tmp_path, "v2", {"A": "PASS"}, aql_enabled=True)

    assert cli("--report-only", primary, "--variant", first, "--variant", second) == 0
    assert [entry["label"] for entry in cli.written[0]["variants"]] == ["SqlServer, AQL off", "InMemory, AQL on"]


def test_given_a_variant_with_a_failing_test_when_reported_then_exit_one(cli, tmp_path):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "FAIL"}, storage="SqlServer")

    assert cli("--report-only", primary, "--variant", variant) == 1
    assert cli.written[0]["variants"][0]["differingTests"] == [
        {"id": "I_EHR_SERVICE/a.robot::A", "primary": "pass", "variant": "fail"}
    ]


def test_given_a_variant_with_a_failed_runner_check_when_reported_then_exit_one(cli, tmp_path):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer", runner_checks=CHECK_FAIL)

    assert cli("--report-only", primary, "--variant", variant) == 1


def test_given_a_variant_from_another_server_commit_when_reported_then_exit_two_and_nothing_written(cli, tmp_path, capsys):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer", server_commit="deadbeef")

    assert cli("--report-only", primary, "--variant", variant) == 2
    assert "server commit" in capsys.readouterr().err
    assert cli.written == []


@pytest.mark.parametrize(("primary_commit", "variant_commit"), [("c0ffee", "c0ffee-dirty"), ("c0ffee-dirty", "c0ffee")])
def test_given_a_dirty_server_build_when_reported_with_a_variant_then_exit_two_and_nothing_written(
    cli, tmp_path, capsys, primary_commit, variant_commit
):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"}, server_commit=primary_commit)
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer", server_commit=variant_commit)

    assert cli("--report-only", primary, "--variant", variant) == 2
    assert "variant comparison requires clean server builds" in capsys.readouterr().err
    assert cli.written == []


def test_given_a_variant_of_another_cnf_commit_when_reported_then_exit_two_and_nothing_written(cli, tmp_path, capsys):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer", cnf_commit="1" * 40)

    assert cli("--report-only", primary, "--variant", variant) == 2
    assert "CNF" in capsys.readouterr().err
    assert cli.written == []


def test_given_a_variant_when_reported_then_its_entry_carries_the_cnf_from_its_run_json(cli, tmp_path):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer")

    assert cli("--report-only", primary, "--variant", variant) == 0
    report = cli.written[0]
    assert report["variants"][0]["cnf"] == json.loads((variant / "run.json").read_text(encoding="utf-8"))["cnf"]
    assert report["variants"][0]["cnf"] == report["cnf"]


def test_given_a_variant_with_old_metadata_when_reported_then_exit_two_and_nothing_written(cli, tmp_path, capsys):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer")
    meta = json.loads((variant / "run.json").read_text(encoding="utf-8"))
    (variant / "run.json").write_text(json.dumps({**meta, "schemaVersion": "1.0"}), encoding="utf-8")

    assert cli("--report-only", primary, "--variant", variant) == 2
    assert "predates schema 1.1" in capsys.readouterr().err
    assert cli.written == []


def test_given_a_variant_whose_output_lacks_an_inventory_test_when_reported_then_exit_two(cli, tmp_path, capsys):
    primary = stage_dir(tmp_path, "p", {"A": "PASS"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer")
    meta = json.loads((variant / "run.json").read_text(encoding="utf-8"))
    meta["suites"][0]["tests"].append("I_EHR_SERVICE/a.robot::Deleted")
    (variant / "run.json").write_text(json.dumps(meta), encoding="utf-8")

    assert cli("--report-only", primary, "--variant", variant) == 2
    assert "missing 1: I_EHR_SERVICE/a.robot::Deleted" in capsys.readouterr().err
    assert cli.written == []


def test_given_a_variant_with_an_unknown_named_exception_test_when_reported_then_exit_two(cli, tmp_path, monkeypatch):
    # The variant is classified with the same named exceptions as the primary, including their validation.
    from report_helpers import named

    primary = stage_dir(tmp_path, "p", {"A": "PASS", "B": "FAIL"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS"}, storage="SqlServer")
    monkeypatch.setattr("runner.load_named_exceptions", lambda _: [named("NE-001", ("I_EHR_SERVICE/a.robot::B",))])

    assert cli("--report-only", primary, "--variant", variant) == 2


def test_given_a_variant_when_classified_then_the_same_named_exceptions_apply(cli, tmp_path, monkeypatch):
    from report_helpers import named

    primary = stage_dir(tmp_path, "p", {"A": "PASS", "B": "FAIL"})
    variant = stage_dir(tmp_path, "v", {"A": "PASS", "B": "FAIL"}, storage="SqlServer")
    monkeypatch.setattr("runner.load_named_exceptions", lambda _: [named("NE-001", ("I_EHR_SERVICE/a.robot::B",))])

    assert cli("--report-only", primary, "--variant", variant) == 0
    entry = cli.written[0]["variants"][0]
    assert entry["summary"]["namedExceptions"] == 1
    assert entry["identicalOutcomes"] is True
