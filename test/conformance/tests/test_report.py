"""Outcome classification, test ids, Robot output collection and report assembly."""

from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from named_exceptions import exception_tests_not_run
from report import (
    WITHHELD_MESSAGE,
    assemble_report,
    classify_outcome,
    collect_tests,
    render_markdown,
    serialise_json,
)
from report_helpers import VENDOR, collected, named, report_input


# --- classify_outcome -------------------------------------------------------------------------------------------


def test_given_passing_test_without_exception_when_classified_then_pass():
    assert classify_outcome("PASS", listed=False) == ("pass", False)


def test_given_passing_test_listed_in_exception_when_classified_then_pass_and_stale():
    assert classify_outcome("PASS", listed=True) == ("pass", True)


def test_given_failing_test_listed_in_exception_when_classified_then_named_exception():
    assert classify_outcome("FAIL", listed=True) == ("named-exception", False)


def test_given_failing_test_not_listed_when_classified_then_fail():
    assert classify_outcome("FAIL", listed=False) == ("fail", False)


def test_given_vacuous_pass_listed_in_exception_when_classified_then_skip_and_not_stale():
    assert classify_outcome("PASS", listed=True, vacuous=True) == ("skip", False)


def test_given_vacuous_pass_not_listed_when_classified_then_fail_never_a_conformance_pass():
    assert classify_outcome("PASS", listed=False, vacuous=True) == ("fail", False)


# --- vacuous passes are read from the executed keyword tree -------------------------------------------------------

VACUOUS_SUITE = """\
*** Keywords ***
Wrapper
    Pass Execution    nested reason
Clear Message
    Set Test Message    ${EMPTY}
Pass In Teardown
    No Operation
    [Teardown]    Pass Execution    keyword teardown reason

*** Test Cases ***
Direct
    Pass Execution    NOT APPLICABLE FOR ADL 1.4
    Log    never runs
Nested
    Wrapper
Inside If
    IF    True
        Pass Execution    if reason
    END
Conditional True
    Pass Execution If    True    conditional reason
Conditional False
    Pass Execution If    False    conditional reason
    Log    ran
Teardown Clears The Message
    [Teardown]    Clear Message
    Pass Execution    reason cleared later
Real Pass With A Message
    Log    exercised
    Set Test Message    informational note
Setup Passes Only The Setup
    [Setup]    Pass Execution    setup reason
    Log    body ran
Keyword Teardown Passes Only The Teardown
    Pass In Teardown
"""


@pytest.fixture
def vacuous_output(tmp_path):
    robot_root = tmp_path / "robot"
    (robot_root / "I_DEF").mkdir(parents=True)
    (robot_root / "I_DEF" / "v.robot").write_text(VACUOUS_SUITE, encoding="utf-8")
    output = tmp_path / "output.xml"
    robot_run(str(robot_root / "I_DEF"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    return {test.name: test for test in collect_tests(output, robot_root, VENDOR)}


@pytest.mark.parametrize(
    "name", ["Direct", "Nested", "Inside If", "Conditional True", "Teardown Clears The Message"]
)
def test_given_a_body_that_executed_pass_execution_when_collected_then_the_test_is_vacuous(vacuous_output, name):
    test = vacuous_output[name]

    assert (test.status, test.vacuous) == ("PASS", True)


@pytest.mark.parametrize(
    "name",
    ["Conditional False", "Real Pass With A Message", "Setup Passes Only The Setup", "Keyword Teardown Passes Only The Teardown"],
)
def test_given_a_body_that_did_not_pass_execution_when_collected_then_the_test_is_a_real_pass(vacuous_output, name):
    test = vacuous_output[name]

    assert (test.status, test.vacuous) == ("PASS", False)


def test_given_pass_execution_followed_by_a_teardown_clearing_the_message_when_assembled_then_still_a_skip(
    vacuous_output,
):
    test = vacuous_output["Teardown Clears The Message"]
    exceptions = [named("NE-012", (test.id,), category="upstream-not-ready")]

    report = assemble_report(report_input(suites=[("I_DEF", "Def", [test])]), exceptions)

    assert test.message == ""
    assert report["suites"][0]["tests"][0]["outcome"] == "skip"
    assert "staleTests" not in report["namedExceptions"][0]


def test_given_a_real_pass_that_set_a_test_message_when_assembled_then_it_is_a_pass(vacuous_output):
    test = vacuous_output["Real Pass With A Message"]

    report = assemble_report(report_input(suites=[("I_DEF", "Def", [test])]), [])

    assert test.message == "informational note"
    assert (report["suites"][0]["tests"][0]["outcome"], report["suites"][0]["tests"][0]["message"]) == ("pass", "")


def test_given_skipped_test_listed_in_exception_when_classified_then_skip():
    assert classify_outcome("SKIP", listed=True) == ("skip", False)


def test_given_skipped_test_not_listed_when_classified_then_fail_never_silent():
    assert classify_outcome("SKIP", listed=False) == ("fail", False)


def test_given_not_run_status_when_classified_then_error():
    with pytest.raises(ConformanceError, match="NOT RUN"):
        classify_outcome("NOT RUN", listed=False)


# --- assemble_report ---------------------------------------------------------------------------------------------


def test_given_mixed_results_when_assembled_then_summaries_count_each_outcome():
    tests = [
        collected("I_EHR_SERVICE/a.robot::Pass", "PASS"),
        collected("I_EHR_SERVICE/a.robot::Known", "FAIL", "boom"),
        collected("I_EHR_SERVICE/a.robot::Unknown", "FAIL", "bang"),
        collected("I_EHR_SERVICE/a.robot::Skipped", "SKIP", "why"),
    ]
    exceptions = [named("NE-001", ("I_EHR_SERVICE/a.robot::Known", "I_EHR_SERVICE/a.robot::Skipped"))]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), exceptions)

    assert report["summary"] == {"total": 4, "passed": 1, "failed": 1, "namedExceptions": 1, "skipped": 1}
    assert report["suites"][0]["summary"] == report["summary"]
    outcomes = {t["name"]: (t["outcome"], t["exceptionId"]) for t in report["suites"][0]["tests"]}
    assert outcomes == {
        "Pass": ("pass", None),
        "Known": ("named-exception", "NE-001"),
        "Unknown": ("fail", None),
        "Skipped": ("skip", "NE-001"),
    }


def test_given_passing_test_in_exception_when_assembled_then_exception_reports_stale_test():
    tests = [collected("I_EHR_SERVICE/a.robot::A", "PASS")]
    exceptions = [named("NE-001", ("I_EHR_SERVICE/a.robot::A",))]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), exceptions)

    assert report["namedExceptions"][0]["staleTests"] == ["I_EHR_SERVICE/a.robot::A"]
    assert report["suites"][0]["tests"][0]["outcome"] == "pass"


def test_given_no_stale_tests_when_assembled_then_stale_key_is_absent():
    tests = [collected("I_EHR_SERVICE/a.robot::A", "FAIL", "x")]
    exceptions = [named("NE-001", ("I_EHR_SERVICE/a.robot::A",))]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), exceptions)

    assert "staleTests" not in report["namedExceptions"][0]


def test_given_exception_listing_missing_test_when_assembled_then_error_names_it():
    exceptions = [named("NE-001", ("I_EHR_SERVICE/a.robot::Missing",))]

    with pytest.raises(ConformanceError, match="Missing"):
        assemble_report(report_input(), exceptions)


def test_given_exception_for_suite_not_run_when_assembled_then_it_is_ignored_for_that_test():
    exceptions = [named("NE-001", ("I_EHR_STATUS/b.robot::B",))]

    report = assemble_report(
        report_input(), exceptions, configured_suites={"I_EHR_SERVICE", "I_EHR_STATUS"}, suites_in_run={"I_EHR_SERVICE"}
    )

    assert report["suites"][0]["tests"][0]["outcome"] == "pass"


def test_given_exception_for_unconfigured_suite_when_assembled_then_error_even_in_a_partial_run():
    exceptions = [named("NE-001", ("I_TYPO/b.robot::B",))]

    with pytest.raises(ConformanceError, match="I_TYPO"):
        assemble_report(
            report_input(), exceptions, configured_suites={"I_EHR_SERVICE"}, suites_in_run={"I_EHR_SERVICE"}
        )


def test_given_exceptions_when_listing_exception_tests_not_run_then_only_those_ids_are_returned():
    exceptions = [named("NE-001", ("I_EHR_STATUS/b.robot::B", "I_EHR_SERVICE/a.robot::A"))]

    assert exception_tests_not_run(exceptions, {"I_EHR_SERVICE"}) == ["I_EHR_STATUS/b.robot::B"]


def test_given_duplicate_test_ids_when_assembled_then_error():
    tests = [collected("I_EHR_SERVICE/a.robot::A", "PASS"), collected("I_EHR_SERVICE/a.robot::A", "PASS")]

    with pytest.raises(ConformanceError, match="Duplicate test id"):
        assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])


def test_given_failure_message_when_assembled_then_message_is_sanitised_and_empty_for_pass():
    tests = [
        collected("I_EHR_SERVICE/a.robot::Fails", "FAIL", 'Got 400: {"secret": 1}'),
        collected("I_EHR_SERVICE/a.robot::Passes", "PASS"),
    ]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])

    messages = [t["message"] for t in report["suites"][0]["tests"]]
    assert messages == [WITHHELD_MESSAGE, ""]


def test_given_vacuous_pass_listed_when_assembled_then_it_is_a_skip_with_its_pass_message_and_the_exception_id():
    tests = [
        collected("I_DEF/a.robot::NA", "PASS", "NOT APPLICABLE FOR ADL 1.4", vacuous=True),
        collected("I_DEF/a.robot::Real", "PASS"),
    ]
    exceptions = [named("NE-012", ("I_DEF/a.robot::NA",), category="upstream-not-ready")]

    report = assemble_report(report_input(suites=[("I_DEF", "Def", tests)]), exceptions)

    by_name = {t["name"]: t for t in report["suites"][0]["tests"]}
    assert (by_name["NA"]["robotStatus"], by_name["NA"]["outcome"], by_name["NA"]["exceptionId"]) == ("PASS", "skip", "NE-012")
    assert by_name["NA"]["message"] == "NOT APPLICABLE FOR ADL 1.4"
    assert (by_name["Real"]["outcome"], by_name["Real"]["message"]) == ("pass", "")
    assert report["summary"] == {"total": 2, "passed": 1, "failed": 0, "namedExceptions": 0, "skipped": 1}
    assert "staleTests" not in report["namedExceptions"][0]


def test_given_vacuous_pass_not_listed_when_assembled_then_it_is_a_failure():
    tests = [collected("I_DEF/a.robot::NA", "PASS", "NOT APPLICABLE FOR ADL 1.4", vacuous=True)]

    report = assemble_report(report_input(suites=[("I_DEF", "Def", tests)]), [])

    assert report["suites"][0]["tests"][0]["outcome"] == "fail"
    assert report["summary"]["failed"] == 1


def test_given_pass_with_a_message_but_no_pass_execution_when_assembled_then_it_is_a_pass_without_message():
    tests = [collected("I_DEF/a.robot::Noted", "PASS", "informational note")]

    report = assemble_report(report_input(suites=[("I_DEF", "Def", tests)]), [])

    assert (report["suites"][0]["tests"][0]["outcome"], report["suites"][0]["tests"][0]["message"]) == ("pass", "")


def test_given_recognised_failure_message_when_assembled_then_it_is_published():
    tests = [collected("I_EHR_SERVICE/a.robot::Fails", "FAIL", "409 != 201\nmore")]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])

    assert report["suites"][0]["tests"][0]["message"] == "409 != 201"


def test_given_report_when_assembled_then_top_level_schema_matches_the_agreed_shape():
    report = assemble_report(report_input(compatibility={"Api:Compatibility:X": "true"}), [])

    assert list(report) == [
        "schemaVersion", "generatedAt", "cnf", "server", "runner", "summary", "suites", "namedExceptions", "runnerChecks",
    ]
    assert report["schemaVersion"] == "1.0"
    assert report["cnf"] == {
        "repository": "https://github.com/openEHR/specifications-CNF",
        "commit": "239dfb4ed2c634ca713aee95df074604a6f5ab56",
        "vendorPath": "vendor/openehr-cnf-robot",
        "profile": "CORE",
    }
    assert report["server"]["compatibility"] == {"Api:Compatibility:X": "true"}
    assert report["server"]["aqlEnabled"] is False
    assert report["runner"]["adaptations"] == [{"id": "RA-1", "description": "Variables."}]


def test_given_adaptation_with_extra_fields_when_assembled_then_extra_fields_are_kept():
    adaptation = {"id": "RA-4", "description": "Shim.", "files": ["a.robot"], "evidence": "commit:path:39"}

    report = assemble_report(report_input(adaptations=[adaptation]), [])

    assert report["runner"]["adaptations"] == [adaptation]


def test_given_same_input_when_serialised_twice_then_output_is_identical_lf_with_trailing_newline():
    report = assemble_report(report_input(), [])

    first, second = serialise_json(report), serialise_json(report)

    assert first == second
    assert first.endswith("}\n")
    assert "\r" not in first
    assert first.startswith('{\n  "schemaVersion"')


# --- markdown -----------------------------------------------------------------------------------------------------


def test_given_report_when_rendered_then_markdown_has_title_note_and_escaped_cells():
    tests = [collected("I_EHR_SERVICE/a.robot::A | B", "FAIL", "a | b")]
    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])

    markdown = render_markdown(report)

    assert markdown.startswith("# openEHR CNF conformance report\n")
    assert "test/conformance/run_cnf.py" in markdown
    assert "must not be edited by hand" in markdown
    assert "A \\| B" in markdown
    assert markdown.endswith("\n")
    assert "\r" not in markdown


@pytest.mark.parametrize(("aql", "text"), [(False, "- AQL: disabled"), (True, "- AQL: enabled")])
def test_given_report_when_rendered_then_metadata_states_tenancy_base_url_authentication_and_aql(aql, text):
    markdown = render_markdown(assemble_report(report_input(aql_enabled=aql), []))

    assert "- Tenancy: MultiTenant, base URL template `/tenant/{tenantId}/openehr/v1`" in markdown
    assert "- Authentication: LocalDemo" in markdown
    assert text in markdown


def test_given_named_exception_without_tests_when_rendered_then_it_applies_to_the_whole_run():
    exceptions = [named("NE-011", (), category="sut-configuration", title="Config deviation")]
    report = assemble_report(report_input(), exceptions)

    markdown = render_markdown(report)

    assert "applies to the whole run" in markdown
    assert "Tests: 0" not in markdown


def test_given_named_exception_when_rendered_then_it_lists_its_tests_and_metadata():
    tests = [collected("I_EHR_SERVICE/a.robot::A", "FAIL", "x")]
    exceptions = [named("NE-007", ("I_EHR_SERVICE/a.robot::A",), title="Odd thing", reason="It is odd.")]
    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), exceptions)

    markdown = render_markdown(report)

    assert "NE-007" in markdown
    assert "Odd thing" in markdown
    assert "It is odd." in markdown
    assert "I_EHR_SERVICE/a.robot::A" in markdown


# --- reading Robot output -----------------------------------------------------------------------------------------


@pytest.fixture
def robot_output(tmp_path):
    robot_root = tmp_path / "stage" / "robot"
    suite_dir = robot_root / "I_EHR_SERVICE" / "sub"
    suite_dir.mkdir(parents=True)
    (suite_dir / "ok.robot").write_text(
        "*** Test Cases ***\n"
        "Passing test\n    [Tags]    smoke\n    Log    fine\n\n"
        "Failing test\n    Fail    Expected 201 but got 400 for 3f2504e0-4f89-41d3-9a0c-0305e82c3301\n\n"
        "Skipped test\n    Skip    not now\n\n"
        "Multi failure\n    Fail    Several failures occurred:\\n\\n1) first cause\\n\\n2) second cause\n",
        encoding="utf-8",
    )
    (suite_dir / "setup_fails.robot").write_text(
        "*** Settings ***\nSuite Setup    Fail    setup exploded\n\n*** Test Cases ***\nNever runs\n    Log    x\n",
        encoding="utf-8",
    )
    output = tmp_path / "out" / "output.xml"
    robot_run(str(robot_root / "I_EHR_SERVICE"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    return robot_root, output


def test_given_robot_output_when_collected_then_ids_use_staged_relative_path_and_test_name(robot_output):
    robot_root, output = robot_output

    tests = collect_tests(output, robot_root, VENDOR)

    ids = [t.id for t in tests]
    assert "I_EHR_SERVICE/sub/ok.robot::Passing test" in ids
    assert "I_EHR_SERVICE/sub/setup_fails.robot::Never runs" in ids


def test_given_robot_output_when_collected_then_statuses_tags_and_vendored_file_paths_are_reported(robot_output):
    robot_root, output = robot_output

    by_name = {t.name: t for t in collect_tests(output, robot_root, VENDOR)}

    assert by_name["Passing test"].status == "PASS"
    assert by_name["Passing test"].tags == ["smoke"]
    assert by_name["Failing test"].status == "FAIL"
    assert by_name["Skipped test"].status == "SKIP"
    assert by_name["Passing test"].file == f"{VENDOR}/I_EHR_SERVICE/sub/ok.robot"


def test_given_suite_setup_failure_when_collected_then_its_tests_are_failures_with_only_the_first_message_line(robot_output):
    robot_root, output = robot_output

    by_name = {t.name: t for t in collect_tests(output, robot_root, VENDOR)}

    assert by_name["Never runs"].status == "FAIL"
    assert by_name["Never runs"].message == "Parent suite setup failed:"


def test_given_robot_output_when_collected_in_execution_order_then_order_is_stable(robot_output):
    robot_root, output = robot_output

    names = [t.name for t in collect_tests(output, robot_root, VENDOR)]

    assert names == ["Passing test", "Failing test", "Skipped test", "Multi failure", "Never runs"]


def test_given_header_line_ending_in_colon_when_collected_then_only_that_line_is_kept(robot_output):
    robot_root, output = robot_output

    by_name = {t.name: t for t in collect_tests(output, robot_root, VENDOR)}

    assert by_name["Multi failure"].message == "Several failures occurred:"


def test_given_output_outside_the_stage_when_collected_then_error(tmp_path, robot_output):
    _, output = robot_output

    with pytest.raises(ConformanceError, match="outside"):
        collect_tests(output, tmp_path / "elsewhere", VENDOR)
