"""A `proposed` named exception is pending: it classifies none of its tests and the run fails until it is approved."""

import pytest

from report import assemble_report, render_markdown
from report_helpers import collected, named, report_input
from run_dir_helpers import stage_dir

TEST_ID = "I_EHR_SERVICE/a.robot::A"


def report_with(exception_approval: str, status: str, message: str = "", vacuous: bool = False) -> dict:
    tests = [collected(TEST_ID, status, message, vacuous=vacuous)]
    exceptions = [named("NE-099", (TEST_ID,), approval=exception_approval)]
    return assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), exceptions)


@pytest.mark.parametrize(
    ("status", "message", "vacuous", "outcome"),
    [
        ("FAIL", "400 != 201", False, "fail"),
        ("SKIP", "not now", False, "fail"),
        ("PASS", "NOT APPLICABLE FOR ADL 1.4", True, "fail"),
        ("PASS", "", False, "pass"),
    ],
)
def test_given_a_proposed_exception_when_assembled_then_its_tests_keep_their_unexcepted_outcome(
    status, message, vacuous, outcome
):
    report = report_with("proposed", status, message, vacuous)

    test = report["suites"][0]["tests"][0]
    assert (test["outcome"], test["exceptionId"]) == (outcome, None)
    assert report["summary"]["namedExceptions"] == report["summary"]["skipped"] == 0


def test_given_a_proposed_exception_listing_a_passing_test_when_assembled_then_it_is_not_reported_stale():
    assert "staleTests" not in report_with("proposed", "PASS")["namedExceptions"][0]


def test_given_a_proposed_exception_when_assembled_then_it_is_reported_as_pending():
    entry = report_with("proposed", "FAIL", "400 != 201")["namedExceptions"][0]

    assert (entry["id"], entry["approval"], entry["pending"]) == ("NE-099", "proposed", True)


def test_given_an_approved_exception_when_assembled_then_it_classifies_and_carries_no_pending_key():
    report = report_with("approved", "FAIL", "400 != 201")

    assert report["suites"][0]["tests"][0]["outcome"] == "named-exception"
    assert "pending" not in report["namedExceptions"][0]


def test_given_a_proposed_exception_when_rendered_then_the_markdown_marks_it_pending():
    markdown = render_markdown(report_with("proposed", "FAIL", "400 != 201"))

    assert "### NE-099: Title (pending approval)" in markdown
    assert "- Pending: proposed, not approved" in markdown


def test_given_a_proposed_exception_whose_tests_all_pass_when_reported_then_exit_one(cli, tmp_path, monkeypatch, capsys):
    stage = stage_dir(tmp_path, "p", {"A": "PASS"})
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: [named("NE-099", (TEST_ID,), approval="proposed")])

    assert cli("--report-only", stage) == 1
    assert "NE-099" in capsys.readouterr().out
    assert cli.written[0]["namedExceptions"][0]["pending"] is True


def test_given_the_same_exception_approved_when_reported_then_exit_zero(cli, tmp_path, monkeypatch):
    stage = stage_dir(tmp_path, "p", {"A": "PASS"})
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: [named("NE-099", (TEST_ID,), approval="approved")])

    assert cli("--report-only", stage) == 0


def test_given_the_committed_exceptions_file_when_loaded_then_every_exception_is_approved():
    from pathlib import Path

    from named_exceptions import load_named_exceptions

    exceptions = load_named_exceptions(Path(__file__).resolve().parent.parent / "named-exceptions.json")

    assert {exception.approval for exception in exceptions} == {"approved"}
