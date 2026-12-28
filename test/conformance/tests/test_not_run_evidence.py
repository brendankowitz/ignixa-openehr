"""Named-exception evidence: the ordered list of steps that did not run in each listed test, checked on every report."""

import json
from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from evidence import check_not_run_evidence, load_not_run_evidence, not_run_evidence
from named_exceptions import load_named_exceptions
from report import collect_tests
from report_helpers import VENDOR, collected, named

CONFORMANCE_DIR = Path(__file__).resolve().parent.parent
REPO_ROOT = CONFORMANCE_DIR.parent.parent

ABORTING_SUITE = """\
*** Settings ***
Library    OperatingSystem

*** Keywords ***
upload OPT
    Log    uploading
    Should Be Equal As Strings    409    201
    Log    not reached inside

create EHR and commit
    Log    creating
    upload OPT
    commit composition (JSON)

commit composition (JSON)
    Log    commit

Replace Uid With Actual
    [Arguments]    ${x}
    Log    ${x}

*** Test Cases ***
Time zone using AQL
    upload OPT
    create EHR and commit
    Replace Uid With Actual    a
    Replace Uid With Actual    b
    Remove File    nothing.txt
    Remove File    nothing.txt

Nested abort
    create EHR and commit
    Set Test Variable    ${x}    1
    Should Be Equal As Strings    ${x}    1

Passes
    Log    ok
"""


@pytest.fixture
def aborted_tests(tmp_path):
    robot_root = tmp_path / "robot"
    (robot_root / "S").mkdir(parents=True)
    (robot_root / "S" / "a.robot").write_text(ABORTING_SUITE, encoding="utf-8")
    output = tmp_path / "output.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    return {test.name: test for test in collect_tests(output, robot_root, VENDOR)}


# --- collecting the steps that did not run ---------------------------------------------------------------------


def test_given_a_test_aborted_at_its_first_keyword_when_collected_then_every_later_step_is_listed_in_order(aborted_tests):
    assert list(aborted_tests["Time zone using AQL"].not_run) == [
        "BuiltIn.Log",  # inside `upload OPT`, after the failing assertion
        "create EHR and commit",  # keywords of the suite file itself carry no owner prefix
        "Replace Uid With Actual",
        "Replace Uid With Actual",
        "OperatingSystem.Remove File",
        "OperatingSystem.Remove File",
    ]


def test_given_an_abort_inside_a_nested_keyword_when_collected_then_inner_steps_come_before_outer_ones(aborted_tests):
    assert list(aborted_tests["Nested abort"].not_run) == [
        "BuiltIn.Log",
        "commit composition (JSON)",
        "BuiltIn.Set Test Variable",
        "BuiltIn.Should Be Equal As Strings",
    ]


def test_given_a_passing_test_when_collected_then_nothing_is_listed(aborted_tests):
    assert aborted_tests["Passes"].not_run == ()


# --- the evidence file and the check ---------------------------------------------------------------------------

TEST_A = "S/a.robot::A"
TEST_B = "S/a.robot::B"
STEPS_A = ["L.commit composition (JSON)", "BuiltIn.Set Test Variable", "BuiltIn.Should Be Equal As Strings"]


def write_evidence(tmp_path: Path, document: object) -> str:
    path = tmp_path / "test" / "conformance" / "evidence" / "ne.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(document), encoding="utf-8")
    return path.relative_to(tmp_path).as_posix()


def results(steps_a=STEPS_A, steps_b=("L.x",)) -> dict:
    return {
        TEST_A: collected(TEST_A, "FAIL", "409 != 201", not_run=tuple(steps_a)),
        TEST_B: collected(TEST_B, "FAIL", "409 != 201", not_run=tuple(steps_b)),
    }


def test_given_recorded_steps_equal_to_the_results_when_checked_then_no_error(tmp_path):
    exception = named("NE-013", (TEST_A, TEST_B), evidence=write_evidence(tmp_path, {TEST_A: STEPS_A, TEST_B: ["L.x"]}))

    check_not_run_evidence([exception], results(), {"S"}, tmp_path)


@pytest.mark.parametrize(
    "actual",
    [
        STEPS_A[:-1],  # a step now runs
        [*STEPS_A, "BuiltIn.Log"],  # an extra step did not run
        list(reversed(STEPS_A)),  # order matters
        [STEPS_A[0], STEPS_A[0], *STEPS_A[1:]],  # counts matter
    ],
)
def test_given_results_that_differ_from_the_recorded_steps_when_checked_then_error_names_the_test(tmp_path, actual):
    exception = named("NE-013", (TEST_A, TEST_B), evidence=write_evidence(tmp_path, {TEST_A: STEPS_A, TEST_B: ["L.x"]}))

    with pytest.raises(ConformanceError, match=r"NE-013.*S/a\.robot::A"):
        check_not_run_evidence([exception], results(steps_a=actual), {"S"}, tmp_path)


def test_given_evidence_missing_a_listed_test_when_checked_then_error_names_it(tmp_path):
    exception = named("NE-013", (TEST_A, TEST_B), evidence=write_evidence(tmp_path, {TEST_A: STEPS_A}))

    with pytest.raises(ConformanceError, match=r"missing.*S/a\.robot::B"):
        check_not_run_evidence([exception], results(), {"S"}, tmp_path)


def test_given_evidence_for_a_test_the_exception_does_not_list_when_checked_then_error_names_it(tmp_path):
    document = {TEST_A: STEPS_A, TEST_B: ["L.x"], "S/a.robot::C": ["L.y"]}
    exception = named("NE-013", (TEST_A, TEST_B), evidence=write_evidence(tmp_path, document))

    with pytest.raises(ConformanceError, match=r"S/a\.robot::C"):
        check_not_run_evidence([exception], results(), {"S"}, tmp_path)


def test_given_a_listed_test_of_a_suite_that_did_not_run_when_checked_then_it_is_skipped(tmp_path):
    other = "T/b.robot::B"
    exception = named("NE-013", (TEST_A, other), evidence=write_evidence(tmp_path, {TEST_A: STEPS_A, other: ["L.x"]}))

    check_not_run_evidence([exception], {TEST_A: results()[TEST_A]}, {"S"}, tmp_path)


@pytest.mark.parametrize(
    "document",
    [[], {TEST_A: "L.x"}, {TEST_A: [1]}, {TEST_A: [""]}, {TEST_A: []}],
)
def test_given_a_malformed_evidence_file_when_loaded_then_error(tmp_path, document):
    with pytest.raises(ConformanceError, match="evidence"):
        load_not_run_evidence(tmp_path / write_evidence(tmp_path, document))


def test_given_exceptions_without_evidence_when_checked_then_nothing_is_read(tmp_path):
    check_not_run_evidence([named("NE-001", (TEST_A,))], results(), {"S"}, tmp_path)


def test_given_results_when_evidence_is_built_then_it_maps_each_listed_test_to_its_steps_in_exception_order():
    exception = named("NE-013", (TEST_B, TEST_A), evidence="test/conformance/evidence/ne.json")

    document = not_run_evidence(exception, results())

    assert list(document) == [TEST_B, TEST_A]
    assert document[TEST_A] == STEPS_A


# --- the evidence field on a named exception -------------------------------------------------------------------


def exceptions_file(tmp_path: Path, **fields) -> Path:
    entry = {
        "id": "NE-013", "title": "t", "category": "sut-configuration", "reason": "r", "reference": "x",
        "approval": "approved", "tests": [TEST_A], **fields,
    }
    path = tmp_path / "named-exceptions.json"
    path.write_text(json.dumps({"schemaVersion": "1.0", "exceptions": [entry]}), encoding="utf-8")
    return path


def test_given_an_exception_with_an_evidence_path_when_loaded_then_it_is_kept(tmp_path):
    [exception] = load_named_exceptions(exceptions_file(tmp_path, evidence="test/conformance/evidence/ne-013-not-run.json"))

    assert exception.evidence == "test/conformance/evidence/ne-013-not-run.json"


@pytest.mark.parametrize("evidence", ["", 3, "../outside.json", "C:/abs.json", "/abs.json", "test/conformance/evidence/x.txt"])
def test_given_an_invalid_evidence_path_when_loaded_then_error(tmp_path, evidence):
    with pytest.raises(ConformanceError, match="evidence"):
        load_named_exceptions(exceptions_file(tmp_path, evidence=evidence))


# --- the committed NE-013 evidence ----------------------------------------------------------------------------

NE_013_FILE = REPO_ROOT / "test/conformance/evidence/ne-013-not-run.json"
TIME_ZONE_TESTS = [
    "I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_Berlin_time_zone.robot::"
    "COMPOSITION JSON with Berlin time zone using AQL",
    "I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_no_time_zone.robot::"
    "COMPOSITION JSON with no time zone using AQL",
    "I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_utc.robot::COMPOSITION JSON with utc time zone using AQL",
]
A4 = "I_EHR_COMPOSITION/get_versioned_composition/C.6__A)_Get_Versioned_COMPOSITION.robot::4. Get Versioned Composition Of Invalid EHR_ID (JSON)"
C3 = (
    "I_EHR_COMPOSITION/get_versioned_composition/C.6__C)_Get_Versioned_COMPOSITION_By_Time.robot::"
    "3. Get Composition via Versioned Composition Of Existing EHR by Time With Query (JSON)"
)


def committed_ne_013():
    [exception] = [e for e in load_named_exceptions(CONFORMANCE_DIR / "named-exceptions.json") if e.id == "NE-013"]
    return exception, load_not_run_evidence(NE_013_FILE)


def test_given_the_committed_ne_013_when_loaded_then_it_points_at_evidence_covering_exactly_its_tests():
    exception, recorded = committed_ne_013()

    assert exception.evidence == "test/conformance/evidence/ne-013-not-run.json"
    assert list(recorded) == list(exception.tests)
    assert "test/conformance/evidence/ne-013-not-run.json" in exception.reason


@pytest.mark.parametrize("test_id", TIME_ZONE_TESTS)
def test_given_the_committed_evidence_when_read_then_the_time_zone_tests_list_the_query_and_both_uid_and_file_steps(test_id):
    _, recorded = committed_ne_013()

    assert recorded[test_id] == [
        "composition_keywords.create EHR",
        "composition_keywords.commit composition (JSON)",
        "aql_query_keywords.Replace Uid With Actual",
        "aql_query_keywords.Replace Uid With Actual",
        "aql_query_keywords.execute ad-hoc query and check result (loaded DB)",
        "OperatingSystem.Remove File",
        "OperatingSystem.Remove File",
        # The test teardown `restart SUT` runs, but its `Delete All Templates` returns early with CONTROL_MODE NONE
        # (RA-1), so its database steps are recorded as NOT RUN as well; the walk is mechanical and lists them too.
        "BuiltIn.Run Keyword And Return If",
        "db_keywords.Connect With DB",
        "DatabaseLibrary.Delete All Rows From Table",
        "DatabaseLibrary.Disconnect From Database",
    ]


def test_given_the_committed_evidence_when_read_then_a4_lists_set_test_variable_and_its_final_assertion():
    _, recorded = committed_ne_013()

    assert recorded[A4] == [
        "composition_keywords.commit composition (JSON)",
        "BuiltIn.Set Test Variable",
        "composition_keywords.get versioned composition of EHR by UID",
        "BuiltIn.Should Be Equal As Strings",
    ]


def test_given_the_committed_evidence_when_read_then_c3_lists_its_three_reads_each_with_its_assertions():
    _, recorded = committed_ne_013()
    steps = recorded[C3]
    read = "composition_keywords.get version of versioned composition of EHR by UID and time"

    reads = [index for index, step in enumerate(steps) if step == read]
    assert len(reads) == 3
    assert all(steps[index + 1 : index + 3] == ["BuiltIn.Should Be Equal As Strings"] * 2 for index in reads)
    assert "composition_keywords.update a composition for versioned composition tests" in steps


# --- the command line: --write-evidence, and the check on every report ------------------------------------------

CLI_SUITE = """\
*** Keywords ***
upload OPT
    Should Be Equal As Strings    409    201

*** Test Cases ***
A
    upload OPT
    Set Test Variable    ${x}    1
    Should Be Equal As Strings    ${x}    1
"""
EVIDENCE_PATH = "test/conformance/evidence/ne-013-not-run.json"
CLI_TEST = "I_EHR_SERVICE/a.robot::A"


@pytest.fixture
def evidence_run(tmp_path, monkeypatch, registry_repo):
    """A completed run with one aborted test listed by an approved NE-013 with evidence; repo root is tmp_path."""
    from run_dir_helpers import stage_dir

    stage = stage_dir(tmp_path, "run", {"A": "FAIL"}, suite_text=CLI_SUITE)
    monkeypatch.setattr(
        "runner.load_named_exceptions",
        lambda *_: [named("NE-013", (CLI_TEST,), category="sut-configuration", evidence=EVIDENCE_PATH)],
    )
    return stage, tmp_path / EVIDENCE_PATH


@pytest.mark.parametrize("existing", [None, "stale uncommitted evidence"])
def test_given_write_evidence_when_run_then_the_evidence_file_is_written_from_the_run_and_no_report(
    cli, evidence_run, existing,
):
    stage, evidence_file = evidence_run
    if existing is not None:
        evidence_file.parent.mkdir(parents=True)
        evidence_file.write_text(existing, encoding="utf-8")

    assert cli("--report-only", stage, "--write-evidence", "NE-013") == 0
    assert json.loads(evidence_file.read_text(encoding="utf-8")) == {
        CLI_TEST: ["BuiltIn.Set Test Variable", "BuiltIn.Should Be Equal As Strings"]
    }
    assert evidence_file.read_text(encoding="utf-8").endswith("]\n}\n")
    assert cli.written == []


def test_given_uncommitted_evidence_when_the_report_is_rebuilt_then_it_requires_a_commit(
    cli, evidence_run, registry_repo, capsys,
):
    stage, evidence_file = evidence_run
    _, git = registry_repo
    assert cli("--report-only", stage, "--write-evidence", "NE-013") == 0

    assert cli("--report-only", stage) == 2
    assert "not committed at HEAD" in capsys.readouterr().err
    assert not cli.written

    git("add", str(evidence_file))
    git("commit", "-qm", "Record evidence")
    evidence_file.write_bytes(evidence_file.read_bytes() + b"\n")
    assert cli("--report-only", stage) == 2
    assert "evidence differs from HEAD" in capsys.readouterr().err
    assert not cli.written

    git("add", str(evidence_file))
    git("commit", "-qm", "Review evidence edit")
    assert cli("--report-only", stage) == 0
    assert cli.written[0]["suites"][0]["tests"][0]["outcome"] == "named-exception"
    assert cli.written[0]["namedExceptions"][0]["evidence"] == EVIDENCE_PATH


def test_given_uncommitted_evidence_when_replaying_for_supplementary_report_then_uses_it(
    cli, evidence_run, tmp_path,
):
    from run_dir_helpers import CORE_CONFIG

    stage, _ = evidence_run
    assert cli("--report-only", stage, "--write-evidence", "NE-013") == 0
    config = tmp_path / "supplementary.json"
    config.write_text(json.dumps(dict(CORE_CONFIG, supplementary=True, report={
        "json": "conformance-supplementary-probe.json",
        "markdown": "conformance-supplementary-probe.md",
    })), encoding="utf-8")

    assert cli("--config", config, "--report-only", stage) == 0
    assert cli.written[0]["supplementary"] is True
    assert cli.written[0]["suites"][0]["tests"][0]["outcome"] == "named-exception"


def test_given_evidence_that_differs_from_the_run_when_the_report_is_rebuilt_then_exit_two_naming_the_test(
    cli, evidence_run, registry_repo, capsys
):
    stage, evidence_file = evidence_run
    evidence_file.parent.mkdir(parents=True)
    evidence_file.write_text(json.dumps({CLI_TEST: ["BuiltIn.Set Test Variable"]}), encoding="utf-8")
    _, git = registry_repo
    git("add", str(evidence_file))
    git("commit", "-qm", "Record stale evidence")

    assert cli("--report-only", stage) == 2
    assert CLI_TEST in capsys.readouterr().err
    assert cli.written == []


def test_given_missing_evidence_file_when_the_report_is_rebuilt_then_exit_two(cli, evidence_run, capsys):
    stage, _ = evidence_run

    assert cli("--report-only", stage) == 2
    assert "ne-013-not-run.json" in capsys.readouterr().err


@pytest.mark.parametrize(
    "arguments",
    [
        ["--write-evidence", "NE-013"],  # needs --report-only
        ["--report-only", "{stage}", "--write-evidence", "NE-999"],  # unknown exception
        ["--report-only", "{stage}", "--write-evidence", "NE-013", "--variant", "{stage}"],
    ],
)
def test_given_an_invalid_write_evidence_request_when_run_then_exit_two(cli, evidence_run, monkeypatch, arguments):
    stage, evidence_file = evidence_run
    monkeypatch.setattr("runner._run", lambda *_: pytest.fail("nothing may run"))

    assert cli(*[argument.replace("{stage}", str(stage)) for argument in arguments]) == 2
    assert not evidence_file.exists()


def test_given_write_evidence_for_an_exception_without_an_evidence_path_when_run_then_exit_two(
    cli, evidence_run, monkeypatch, capsys
):
    stage, _ = evidence_run
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: [named("NE-013", (CLI_TEST,))])

    assert cli("--report-only", stage, "--write-evidence", "NE-013") == 2
    assert "evidence" in capsys.readouterr().err