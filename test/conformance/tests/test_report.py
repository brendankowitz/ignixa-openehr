"""Outcome classification, test ids, Robot output collection and report assembly."""

from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from named_exceptions import NamedException
from report import (
    CollectedTest,
    ReportInput,
    assemble_report,
    classify_outcome,
    collect_tests,
    render_markdown,
    serialise_json,
)

VENDOR = "vendor/openehr-cnf-robot/robot"


def named(id_: str, tests: tuple[str, ...], **overrides) -> NamedException:
    fields = dict(
        id=id_, title="Title", category="spec-deviation", reason="Because.",
        reference="docs/x.md", approval="approved", tests=tests,
    )
    fields.update(overrides)
    return NamedException(**fields)


def collected(test_id: str, status: str, message: str = "") -> CollectedTest:
    name = test_id.split("::", 1)[1]
    return CollectedTest(
        id=test_id, name=name, file=f"{VENDOR}/{test_id.split('::', 1)[0]}", tags=["t"], status=status, message=message
    )


def report_input(**overrides) -> ReportInput:
    fields = dict(
        generated_at="2026-12-14T00:00:00Z",
        cnf_repository="https://github.com/openEHR/specifications-CNF",
        cnf_commit="239dfb4ed2c634ca713aee95df074604a6f5ab56",
        vendor_path="vendor/openehr-cnf-robot",
        profile="CORE",
        server_commit="abc123",
        storage="InMemory",
        tenancy_mode="MultiTenant",
        base_url_template="/tenant/{tenantId}/openehr/v1",
        authentication="LocalDemo",
        aql_enabled=False,
        compatibility={},
        python="3.12.10",
        robot_framework="6.1.1",
        adaptations=[{"id": "RA-1", "description": "Variables."}],
        runner_checks=[{"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"}],
        suites=[("I_EHR_SERVICE", "EHR", [collected("I_EHR_SERVICE/a.robot::A", "PASS")])],
    )
    fields.update(overrides)
    return ReportInput(**fields)


# --- classify_outcome -------------------------------------------------------------------------------------------


def test_given_passing_test_without_exception_when_classified_then_pass():
    assert classify_outcome("PASS", listed=False) == ("pass", False)


def test_given_passing_test_listed_in_exception_when_classified_then_pass_and_stale():
    assert classify_outcome("PASS", listed=True) == ("pass", True)


def test_given_failing_test_listed_in_exception_when_classified_then_named_exception():
    assert classify_outcome("FAIL", listed=True) == ("named-exception", False)


def test_given_failing_test_not_listed_when_classified_then_fail():
    assert classify_outcome("FAIL", listed=False) == ("fail", False)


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

    report = assemble_report(report_input(), exceptions, suites_in_run={"I_EHR_SERVICE"})

    assert report["suites"][0]["tests"][0]["outcome"] == "pass"


def test_given_duplicate_test_ids_when_assembled_then_error():
    tests = [collected("I_EHR_SERVICE/a.robot::A", "PASS"), collected("I_EHR_SERVICE/a.robot::A", "PASS")]

    with pytest.raises(ConformanceError, match="Duplicate test id"):
        assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])


def test_given_failure_message_when_assembled_then_message_is_sanitised_and_empty_for_pass():
    tests = [
        collected("I_EHR_SERVICE/a.robot::Fails", "FAIL", 'Got 400: {"secret": 1}'),
        collected("I_EHR_SERVICE/a.robot::Passes", "PASS", "ignored"),
    ]

    report = assemble_report(report_input(suites=[("I_EHR_SERVICE", "EHR", tests)]), [])

    messages = [t["message"] for t in report["suites"][0]["tests"]]
    assert messages == ["Got 400: <body omitted>", ""]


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
    assert "a \\| b" in markdown
    assert markdown.endswith("\n")
    assert "\r" not in markdown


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


def test_given_suite_setup_failure_when_collected_then_its_tests_are_failures_with_the_message(robot_output):
    robot_root, output = robot_output

    by_name = {t.name: t for t in collect_tests(output, robot_root, VENDOR)}

    assert by_name["Never runs"].status == "FAIL"
    assert "setup exploded" in by_name["Never runs"].message


def test_given_robot_output_when_collected_in_execution_order_then_order_is_stable(robot_output):
    robot_root, output = robot_output

    names = [t.name for t in collect_tests(output, robot_root, VENDOR)]

    assert names == ["Passing test", "Failing test", "Skipped test", "Multi failure", "Never runs"]


def test_given_header_line_ending_in_colon_when_collected_then_the_first_cause_is_kept_with_it(robot_output):
    robot_root, output = robot_output

    by_name = {t.name: t for t in collect_tests(output, robot_root, VENDOR)}

    assert by_name["Multi failure"].message == "Several failures occurred: 1) first cause"


def test_given_output_outside_the_stage_when_collected_then_error(tmp_path, robot_output):
    _, output = robot_output

    with pytest.raises(ConformanceError, match="outside"):
        collect_tests(output, tmp_path / "elsewhere", VENDOR)
