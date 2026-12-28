"""run.json: everything about a run that the report needs, persisted at run time so --report-only reproduces it."""

import json
from dataclasses import replace
from functools import partial
from pathlib import Path

import pytest

import runner
from errors import ConformanceError
from report import ReportInput, assemble_report
from report_helpers import collected, report_input
from run_dir_helpers import CORE_CONFIG, CORE_OVERLAYS
from run_metadata import build_run_metadata as build_metadata, load_run_metadata, report_input_from_metadata

build_run_metadata = partial(build_metadata, overlays=CORE_OVERLAYS)


@pytest.fixture(autouse=True)
def canonical_profile(monkeypatch):
    monkeypatch.setattr("runner._canonical_inputs", lambda _: CORE_CONFIG)

CHECKS = [
    {"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"},
    {"id": "tenant-isolation", "status": "FAIL", "detail": "x"},
]
SERVICE_TEST = "I_EHR_SERVICE/a.robot::A"
INVENTORIES = {"I_EHR_SERVICE": [SERVICE_TEST], "I_EHR_STATUS": ["I_EHR_STATUS/b.robot::B"]}


def full_input() -> ReportInput:
    return report_input(
        compatibility=CORE_CONFIG["compatibility"],
        storage="SqlServer",
        adaptations=[
            {"id": "RA-3", "description": "d", "firstTenantId": 7001, "leafFiles": 3},
            {"id": "RA-4", "description": "s", "files": ["I_DEF/a.robot"], "evidence": "e"},
        ],
        runner_checks=CHECKS,
        suites=[("I_EHR_SERVICE", "EHR", []), ("I_EHR_STATUS", "EHR_STATUS", [])],
    )


def staged_input() -> ReportInput:
    return replace(full_input(), server_commit=runner._git("rev-parse", "HEAD"))


def test_given_a_run_when_metadata_is_serialised_and_read_back_then_the_report_input_is_identical(tmp_path):
    original = full_input()
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, first_tenant_id=7001, tenant_count=3, robot_log_level="DEBUG", inventories=INVENTORIES)), encoding="utf-8")

    restored = report_input_from_metadata(load_run_metadata(path), [(s, t, []) for s, t, _ in original.suites])

    assert restored == original


def test_given_metadata_when_the_report_is_built_then_it_needs_nothing_but_metadata_and_results(tmp_path):
    original = full_input()
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, 7001, 3, "DEBUG", INVENTORIES)), encoding="utf-8")
    meta = load_run_metadata(path)
    results = [("I_EHR_SERVICE", "EHR", [collected("I_EHR_SERVICE/a.robot::A", "PASS")]), ("I_EHR_STATUS", "EHR_STATUS", [])]

    report = assemble_report(report_input_from_metadata(meta, results), [])

    assert report["server"]["storage"] == "SqlServer"
    assert report["server"]["compatibility"] == CORE_CONFIG["compatibility"]
    assert report["runner"]["adaptations"][1]["files"] == ["I_DEF/a.robot"]
    assert report["runner"]["python"] == "3.12.10" and report["runner"]["robotFramework"] == "6.1.1"
    assert report["cnf"]["commit"] == "239dfb4ed2c634ca713aee95df074604a6f5ab56"
    assert report["generatedAt"] == "2026-12-14T00:00:00Z"


def test_given_aql_enabled_run_when_metadata_is_round_tripped_then_the_report_shows_aql_enabled(tmp_path):
    original = report_input(aql_enabled=True, runner_checks=CHECKS)
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, 1, 1, "DEBUG", INVENTORIES)), encoding="utf-8")

    restored = report_input_from_metadata(load_run_metadata(path), original.suites)

    assert assemble_report(restored, [])["server"]["aqlEnabled"] is True


def test_given_metadata_when_built_then_tenant_range_is_recorded():
    meta = build_run_metadata(full_input(), first_tenant_id=7001, tenant_count=3, robot_log_level="DEBUG", inventories=INVENTORIES)

    assert meta["tenants"] == {"firstId": 7001, "count": 3}


def test_given_metadata_with_unsupported_schema_when_loaded_then_error_says_to_rerun(tmp_path):
    path = tmp_path / "run.json"
    path.write_text(json.dumps({"schemaVersion": "9"}), encoding="utf-8")

    with pytest.raises(ConformanceError, match="run metadata predates schema 1.1; re-run the suite"):
        load_run_metadata(path)


def test_given_legacy_metadata_without_schema_version_when_loaded_then_error_says_to_rerun(tmp_path):
    path = tmp_path / "run.json"
    path.write_text(json.dumps({"generatedAt": "x", "serverCommit": "abc", "suitesRun": ["I_EHR_SERVICE"]}), encoding="utf-8")

    with pytest.raises(ConformanceError, match="run metadata predates schema 1.1; re-run the suite"):
        load_run_metadata(path)


def test_given_a_legacy_run_directory_when_report_only_is_run_then_exit_code_is_two(tmp_path, monkeypatch, capsys):
    import run_cnf

    (tmp_path / "run.json").write_text(json.dumps({"serverCommit": "abc"}), encoding="utf-8")
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)

    assert run_cnf.main(["--report-only", str(tmp_path)]) == 2
    assert "re-run the suite" in capsys.readouterr().err


def test_given_metadata_missing_a_section_when_loaded_then_error_names_it(tmp_path):
    meta = build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES)
    del meta["server"]
    path = tmp_path / "run.json"
    path.write_text(json.dumps(meta), encoding="utf-8")

    with pytest.raises(ConformanceError, match="server"):
        load_run_metadata(path)


def test_given_missing_or_invalid_file_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="run.json"):
        load_run_metadata(tmp_path / "run.json")
    (tmp_path / "run.json").write_text("{ nope", encoding="utf-8")
    with pytest.raises(ConformanceError, match="not valid JSON"):
        load_run_metadata(tmp_path / "run.json")


# --- the effective log level is part of the evidence -----------------------------------------------------------


def write_meta(tmp_path: Path, meta: dict) -> Path:
    path = tmp_path / "run.json"
    path.write_text(json.dumps(meta), encoding="utf-8")
    return path


def test_given_a_run_when_metadata_is_built_then_the_effective_log_level_is_recorded():
    assert build_run_metadata(full_input(), 1, 3, "DEBUG:INFO", INVENTORIES)["robotLogLevel"] == "DEBUG:INFO"


def test_given_metadata_without_a_log_level_when_loaded_then_error_says_it_predates_the_schema(tmp_path):
    meta = build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES)
    del meta["robotLogLevel"]

    with pytest.raises(ConformanceError, match="run metadata predates schema 1.1; re-run the suite"):
        load_run_metadata(write_meta(tmp_path, meta))


@pytest.mark.parametrize("level", ["WARN", "NONE", "", 5])
def test_given_metadata_with_a_log_level_above_info_when_loaded_then_error(tmp_path, level):
    meta = {**build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES), "robotLogLevel": level}

    with pytest.raises(ConformanceError, match="INFO or lower"):
        load_run_metadata(write_meta(tmp_path, meta))


# --- incomplete evidence is refused before any report is written ------------------------------------------------

ZERO = {"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"}
ISOLATION = {"id": "tenant-isolation", "status": "PASS", "detail": "ok"}


@pytest.mark.parametrize(
    ("change", "message"),
    [
        ({"suites": []}, "suites"),
        ({"suites": [{"id": "I_EHR_SERVICE", "title": "EHR", "tests": [SERVICE_TEST]}, {"id": "I_EHR_SERVICE", "title": "EHR", "tests": [SERVICE_TEST]}]}, "I_EHR_SERVICE"),
        ({"suites": [{"id": "", "title": "EHR", "tests": [SERVICE_TEST]}]}, "suites"),
        ({"suites": "I_EHR_SERVICE"}, "suites"),
        ({"runnerChecks": []}, "tenant-zero-unreachable"),
        ({"runnerChecks": [ZERO]}, "tenant-isolation"),
        ({"runnerChecks": [ZERO, ISOLATION, ZERO]}, "tenant-zero-unreachable"),
        ({"runnerChecks": [ZERO, {**ISOLATION, "status": "SKIPPED"}]}, "status"),
        ({"runnerChecks": [ZERO, {**ISOLATION, "detail": 3}]}, "detail"),
        ({"runnerChecks": [ZERO, ISOLATION, {"id": "made-up", "status": "PASS", "detail": ""}]}, "made-up"),
        ({"runnerChecks": [ZERO, "tenant-isolation"]}, "runnerChecks"),
    ],
)
def test_given_incomplete_suites_or_runner_checks_when_loaded_then_error(tmp_path, change, message):
    meta = {**build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES), **change}

    with pytest.raises(ConformanceError, match=message):
        load_run_metadata(write_meta(tmp_path, meta))


def test_given_empty_suites_and_runner_checks_when_report_only_is_run_then_exit_two_and_no_report(
    tmp_path, monkeypatch, capsys
):
    import run_cnf

    meta = {**build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES), "suites": [], "runnerChecks": []}
    write_meta(tmp_path, meta)
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.write_reports", lambda *_: pytest.fail("no report may be written"))

    assert run_cnf.main(["--report-only", str(tmp_path)]) == 2
    assert "suites" in capsys.readouterr().err


def test_given_a_recorded_suite_without_test_results_when_report_only_is_run_then_exit_two_and_no_report(
    tmp_path, monkeypatch, capsys
):
    import run_cnf
    from robot import run as robot_run

    stage = tmp_path / "stage"
    suite_dir = stage / "robot" / "I_EHR_SERVICE"
    suite_dir.mkdir(parents=True)
    (suite_dir / "a.robot").write_text("*** Test Cases ***\nT\n    [Tags]    skipme\n    Log    x\n", encoding="utf-8")
    robot_run(
        str(suite_dir), output=str(stage / "results" / "I_EHR_SERVICE" / "output.xml"), log="NONE", report="NONE",
        stdout=None, stderr=None, exclude=["skipme"], runemptysuite=True,
    )
    meta = {**build_run_metadata(staged_input(), 1, 1, "DEBUG", INVENTORIES), "suites": [{"id": "I_EHR_SERVICE", "title": "EHR", "tests": [SERVICE_TEST]}]}
    write_meta(stage, meta)
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.write_reports", lambda *_: pytest.fail("no report may be written"))

    assert run_cnf.main(["--report-only", str(stage)]) == 2
    assert "no test results" in capsys.readouterr().err


def test_given_a_recorded_suite_without_output_when_report_only_is_run_then_exit_two(tmp_path, monkeypatch, capsys):
    import run_cnf

    write_meta(tmp_path, build_run_metadata(staged_input(), 1, 1, "DEBUG", INVENTORIES))
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.write_reports", lambda *_: pytest.fail("no report may be written"))

    assert run_cnf.main(["--report-only", str(tmp_path)]) == 2
    assert "output.xml" in capsys.readouterr().err

# --- the exact test inventory of each suite is part of the evidence ---------------------------------------------


def test_given_a_run_when_metadata_is_built_then_each_suite_records_its_sorted_test_inventory():
    inventories = {"I_EHR_SERVICE": ["I_EHR_SERVICE/b.robot::B", "I_EHR_SERVICE/a.robot::A"], "I_EHR_STATUS": ["S/x::X"]}

    meta = build_run_metadata(full_input(), 1, 3, "DEBUG", inventories)

    assert meta["schemaVersion"] == "1.1"
    assert meta["suites"][0] == {
        "id": "I_EHR_SERVICE", "title": "EHR", "tests": ["I_EHR_SERVICE/a.robot::A", "I_EHR_SERVICE/b.robot::B"],
    }


def test_given_metadata_of_schema_1_0_when_loaded_then_error_says_it_predates_the_schema(tmp_path):
    meta = {**build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES), "schemaVersion": "1.0"}

    with pytest.raises(ConformanceError, match="run metadata predates schema 1.1; re-run the suite"):
        load_run_metadata(write_meta(tmp_path, meta))


@pytest.mark.parametrize(
    "suite",
    [
        {"id": "I_EHR_SERVICE", "title": "EHR"},  # no inventory
        {"id": "I_EHR_SERVICE", "title": "EHR", "tests": []},
        {"id": "I_EHR_SERVICE", "title": "EHR", "tests": "I_EHR_SERVICE/a.robot::A"},
        {"id": "I_EHR_SERVICE", "title": "EHR", "tests": ["I_EHR_SERVICE/a.robot::A", 3]},
        {"id": "I_EHR_SERVICE", "title": "EHR", "tests": ["I_EHR_SERVICE/a.robot::A", "I_EHR_SERVICE/a.robot::A"]},
    ],
)
def test_given_a_suite_without_a_valid_test_inventory_when_loaded_then_error(tmp_path, suite):
    meta = {**build_run_metadata(full_input(), 1, 3, "DEBUG", INVENTORIES), "suites": [suite]}

    with pytest.raises(ConformanceError, match="inventory"):
        load_run_metadata(write_meta(tmp_path, meta))


SUITE_FILE = (
    "*** Test Cases ***\nPasses\n    Log    ok\nFails\n    Fail    400 != 201\nAlso Fails\n    Fail    409 != 201\n"
)
ALL_IDS = ["I_EHR_SERVICE/a.robot::Also Fails", "I_EHR_SERVICE/a.robot::Fails", "I_EHR_SERVICE/a.robot::Passes"]


def replay_stage(tmp_path: Path, inventory: list[str], tamper=None) -> Path:
    """A completed run directory for I_EHR_SERVICE whose robot/ tree has been deleted, as after a default run."""
    import shutil
    import xml.etree.ElementTree as ElementTree

    from robot import run as robot_run

    stage = tmp_path / "stage"
    suite_dir = stage / "robot" / "I_EHR_SERVICE"
    suite_dir.mkdir(parents=True)
    (suite_dir / "a.robot").write_text(SUITE_FILE, encoding="utf-8")
    output = stage / "results" / "I_EHR_SERVICE" / "output.xml"
    robot_run(str(suite_dir), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    if tamper is not None:
        tree = ElementTree.parse(output)
        tamper(tree)
        tree.write(output, encoding="UTF-8", xml_declaration=True)
    shutil.rmtree(stage / "robot")
    suites = [{"id": "I_EHR_SERVICE", "title": "EHR", "tests": inventory}]
    write_meta(stage, {**build_run_metadata(staged_input(), 1, 1, "DEBUG", INVENTORIES), "suites": suites})
    return stage


def drop_failed_tests(tree) -> None:
    for parent in tree.iter("suite"):
        for test in [t for t in parent.findall("test") if t.find("status").get("status") == "FAIL"]:
            parent.remove(test)


def report_only(stage: Path, monkeypatch) -> int:
    import run_cnf

    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.write_reports", lambda *_: pytest.fail("no report may be written"))
    return run_cnf.main(["--report-only", str(stage)])


def test_given_output_xml_with_the_failed_tests_deleted_when_report_only_is_run_then_exit_two_and_no_report(
    tmp_path, monkeypatch, capsys
):
    stage = replay_stage(tmp_path, ALL_IDS, tamper=drop_failed_tests)

    assert report_only(stage, monkeypatch) == 2
    error = capsys.readouterr().err
    assert "missing 2" in error and "I_EHR_SERVICE/a.robot::Fails" in error


def test_given_output_xml_with_a_test_the_inventory_lacks_when_report_only_is_run_then_exit_two(
    tmp_path, monkeypatch, capsys
):
    stage = replay_stage(tmp_path, [test_id for test_id in ALL_IDS if not test_id.endswith("::Passes")])

    assert report_only(stage, monkeypatch) == 2
    assert "unexpected 1: I_EHR_SERVICE/a.robot::Passes" in capsys.readouterr().err


def test_given_a_recorded_suite_without_an_inventory_when_report_only_is_run_then_exit_two(tmp_path, monkeypatch, capsys):
    stage = replay_stage(tmp_path, ALL_IDS)
    meta = json.loads((stage / "run.json").read_text(encoding="utf-8"))
    del meta["suites"][0]["tests"]
    write_meta(stage, meta)

    assert report_only(stage, monkeypatch) == 2
    assert "inventory" in capsys.readouterr().err


def test_given_results_matching_the_recorded_inventory_when_compared_then_no_error():
    from robot_runner import compare_test_ids

    compare_test_ids("I_EHR_SERVICE", ALL_IDS, list(reversed(ALL_IDS)), "the inventory recorded in run.json")