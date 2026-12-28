"""Multi-case exceptions account only for the recorded failure, never another failure (INV-2)."""

import pytest

from errors import ConformanceError
from named_exceptions import load_named_exceptions
from run_dir_helpers import stage_dir
from test_named_exceptions import entry, write


@pytest.mark.parametrize(("skip_reason", "outcome"), [
    ("Not a conformance assertion", "skip"),
    ("Server unavailable", "fail"),
])
def test_given_skipped_case_when_replayed_then_only_the_reviewed_reason_is_waived(
    cli, tmp_path, monkeypatch, skip_reason, outcome
):
    robot = f"*** Test Cases ***\nA\n    Skip    {skip_reason}\n"
    stage = stage_dir(tmp_path, "skip", {"A": "SKIP"}, suite_text=robot)
    registry = write(tmp_path, [entry(
        tests=["I_EHR_SERVICE/a.robot::A"],
        failureSignatures=[{"status": "SKIP", "keyword": "", "count": 0, "message": "Not a conformance assertion"}],
    )])
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: load_named_exceptions(registry))

    assert cli("--report-only", stage) == (0 if outcome == "skip" else 1)
    assert cli.written[0]["suites"][0]["tests"][0]["outcome"] == outcome


@pytest.mark.parametrize("invalid", [
    {"keyword": "BuiltIn.Skip"},
    {"count": 1},
    {"suiteSetup": True},
    {"context": "Request"},
])
def test_given_invalid_test_level_skip_signature_when_loaded_then_registry_is_refused(tmp_path, invalid):
    signature = {"status": "SKIP", "keyword": "", "count": 0, "message": "Known reason"} | invalid
    registry = write(tmp_path, [entry(tests=["I_EHR_SERVICE/a.robot::A"], failureSignatures=[signature])])

    with pytest.raises(ConformanceError, match="invalid failure signature"):
        load_named_exceptions(registry)


def test_given_multiple_cases_without_signatures_when_loaded_then_registry_is_refused(tmp_path):
    path = write(tmp_path, [entry(tests=["I_EHR_SERVICE/a.robot::A", "I_EHR_SERVICE/a.robot::B"])])

    with pytest.raises(ConformanceError, match="NE-001.*failureSignatures"):
        load_named_exceptions(path)


def test_given_mixed_results_when_replayed_then_only_the_case_specific_failures_are_explained(cli, tmp_path, monkeypatch):
    robot = """\
*** Test Cases ***
Expected
    Should Be Equal As Strings    409    201
Other Message
    Should Be Equal As Strings    400    201
Other Keyword
    Fail    409 != 201
Additional Failure
    Should Be Equal As Strings    409    201
    [Teardown]    Fail    Independent failure
Swapped Signature
    Should Be Equal As Strings    409    201
Skipped
    Skip    409 != 201
Now Passes
    No Operation
"""
    names = ["Expected", "Other Message", "Other Keyword", "Additional Failure", "Swapped Signature", "Skipped", "Now Passes"]
    ids = [f"I_EHR_SERVICE/a.robot::{name}" for name in names]
    signature = {"keyword": "BuiltIn.Should Be Equal As Strings", "status": "FAIL", "message": "409 != 201"}
    path = write(tmp_path, [entry(tests=ids, failureSignatures=[
        signature, {**signature, "message": "400 != 201", "tests": [ids[4]]},
    ])])
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: load_named_exceptions(path))
    stage = stage_dir(tmp_path, "run", dict.fromkeys(names, "FAIL"), suite_text=robot)

    assert cli("--report-only", stage) == 1

    [report] = cli.written
    [suite] = report["suites"]
    assert [(t["outcome"], t["exceptionId"]) for t in suite["tests"]] == [
        ("named-exception", "NE-001"), *[("fail", None)] * 5, ("pass", "NE-001"),
    ]
    assert report["namedExceptions"][0]["staleTests"] == [ids[-1]]


@pytest.mark.parametrize(("setup_message", "outcome"), [("422 != 201", "named-exception"), ("400 != 201", "fail")])
def test_given_parent_setup_failure_when_replayed_then_its_own_keyword_must_match(
    cli, tmp_path, monkeypatch, setup_message, outcome,
):
    robot = f"""\
*** Settings ***
Suite Setup    Commit Seed
*** Keywords ***
Commit Seed
    Fail    {setup_message}
*** Test Cases ***
A
    No Operation
B
    No Operation
"""
    path = write(tmp_path, [entry(
        tests=["I_EHR_SERVICE/a.robot::A", "I_EHR_SERVICE/a.robot::B"],
        failureSignatures=[{
            "keyword": "BuiltIn.Fail", "status": "FAIL", "context": "Commit Seed",
            "message": "422 != 201", "suiteSetup": True,
        }],
    )])
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: load_named_exceptions(path))
    stage = stage_dir(tmp_path, "run", {"A": "FAIL", "B": "FAIL"}, suite_text=robot)

    assert cli("--report-only", stage) == (0 if outcome == "named-exception" else 1)
    assert [test["outcome"] for test in cli.written[0]["suites"][0]["tests"]] == [outcome, outcome]
