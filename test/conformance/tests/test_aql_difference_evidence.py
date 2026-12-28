"""Replay the archived Robot keyword structure without running Robot suites or a server."""

import json
from copy import deepcopy
from pathlib import Path
from xml.etree import ElementTree as ET

import pytest

from report import assemble_report, collect_tests, render_markdown, serialise_json
from report_helpers import VENDOR, named, report_input

_PRIVATE = "private-payload-sentinel"
_CHECK = "check response (LOADED DB): returns correct content"
_EXECUTE = "execute ad-hoc query and check result (loaded DB)"


def _keyword(parent, library, name, args=(), status="PASS"):
    node = ET.SubElement(parent, "kw", library=library, name=name)
    for arg in args:
        ET.SubElement(node, "arg").text = arg
    ET.SubElement(node, "status", status=status)
    return node


def _output(parent, arg, value):
    output = _keyword(parent, "REST", "Output", (arg,))
    ET.SubElement(output, "msg", level="INFO").text = json.dumps(value)
    return output


def _replay(tmp_path, case, fixture, actual, expected, mutation=None):
    robot = ET.Element("robot", schemaversion="3")
    suite = ET.SubElement(robot, "suite", name="a", source=str(tmp_path / "I_QUERY_SERVICE/a.robot"))
    test = ET.SubElement(suite, "test", name=case)
    operation = _keyword(test, "aql_query_keywords", _EXECUTE, fixture, "FAIL")
    query = _keyword(operation, "aql_query_keywords", "execute ad-hoc query")
    post = _keyword(query, "aql_query_keywords", "POST /query/aql (REST)")
    actual_log = _output(post, "response body", actual)
    ET.SubElement(actual_log, "var").text = "${resp_body}"
    _keyword(post, "BuiltIn", "Set Test Variable", ("${response body}", "${resp_body}"))
    _keyword(operation, "aql_query_keywords", "check response: is positive")
    check = _keyword(operation, "aql_query_keywords", _CHECK, status="FAIL")
    _output(check, "${expected result}", expected)
    comparator = _keyword(
        check, "jsonlib", "Compare Jsons Ignoring Properties",
        ("${response body}", "${expected result}", "report_repetition=${TRUE}",
         "ignore_string_case=${TRUE}", "ignore_order=${ignore_order}"),
    )
    ET.SubElement(comparator, "var").text = "&{diff}"
    assertion = _keyword(check, "BuiltIn", "Should Be Empty", ("${diff}", "msg=DIFF DETECTED!"), "FAIL")
    ET.SubElement(assertion, "msg", level="FAIL").text = "DIFF DETECTED!"
    ET.SubElement(test, "status", status="FAIL").text = "DIFF DETECTED!"
    if mutation == "unparseable":
        actual_log.find("msg").text = '{"rows": [' + _PRIVATE
    elif mutation == "ambiguous-json":
        actual_log.find("msg").text = '{"rows": [], ' + json.dumps(actual)[1:]
    elif mutation == "missing-evidence":
        post.remove(actual_log)
    elif mutation == "ambiguous-source":
        check.append(deepcopy(check.find("./kw[@name='Output']")))
    elif mutation == "unbound-diff":
        comparator.remove(comparator.find("var"))
    elif mutation == "extra-failure":
        failure = _keyword(test, "BuiltIn", "Fail", status="FAIL")
        ET.SubElement(failure, "msg", level="FAIL").text = _PRIVATE
    path = tmp_path / "output.xml"
    ET.ElementTree(robot).write(path, encoding="utf-8")
    return collect_tests(path, tmp_path, VENDOR)


def _payload(rows):
    return {"q": "fixture query", "columns": [{"name": f"#{i}", "path": f"column/{i}"} for i in range(len(rows[0]))],
            "rows": rows}


_SMOKE = ("A/300_get_ehrs_by_contains_any_composition.json", "A/300.tmp.json")
_NAME = ("D/500_query.tmp.json", "D/500.tmp.json")
_TYPED_NAME = ("D/501_query.tmp.json", "D/501.tmp.json")
_TIME = ("actual_uid_replaced.json", "expected_uid_replaced.json")
_FIRST = ["id-1", "Minimal", "origin", "event", "first value"]
_SECOND = ["id-2", "Minimal", "origin", "event", "second value"]
_TIMES = ["2019-01-28T21:22:19,501+01:00", "2019-01-28T21:22:19,552+01:00", "2019-01-28T21:22:19,562+01:00"]


def _typed(row):
    types = ("OBJECT_VERSION_ID", "DV_TEXT", "DV_DATE_TIME", "DV_DATE_TIME", "DV_TEXT")
    return [{"_type": rm_type, "value": value} for rm_type, value in zip(types, row)]


@pytest.mark.parametrize(("exception", "fixture", "actual_rows", "expected_rows"), [
    ("NS-011", _SMOKE, [[_PRIVATE]] * 5, [[_PRIVATE]]),
    ("NSV-001", _SMOKE, [["a"]] * 11 + [["b"]] * 11, [["b"], ["a"]]),
    ("NS-010", _NAME, [_FIRST], [["id-1", "G_Minimal", *_FIRST[2:]]]),
    ("NS-010", _TYPED_NAME, [_typed(_FIRST)], [_typed(["id-1", "G_Minimal", *_FIRST[2:]])]),
    ("NSV-002", _NAME, [_FIRST, _SECOND],
     [["id-2", "H_Minimal", *_SECOND[2:]], ["id-1", "G_Minimal", *_FIRST[2:]]]),
    ("NCV-001", _TIME, [_TIMES], [[value.replace(",", ".") for value in _TIMES]]),
])
@pytest.mark.parametrize("mutation", [
    None, "extra-column", "missing-row", "unrelated-row", "reverse", "unparseable",
    "ambiguous-json", "missing-evidence", "ambiguous-source", "unbound-diff", "extra-failure",
    "unrelated-envelope-field", "different-query",
])
def test_given_diff_failure_when_replayed_then_only_the_complete_reviewed_difference_is_waived(
    tmp_path, exception, fixture, actual_rows, expected_rows, mutation,
):
    actual, expected = _payload(deepcopy(actual_rows)), _payload(deepcopy(expected_rows))
    if mutation == "extra-column":
        actual["columns"][0]["surprise"] = _PRIVATE
    elif mutation == "missing-row":
        actual["rows"].pop()
    elif mutation == "unrelated-row":
        actual["rows"][0][0] = _PRIVATE + "-other"
    elif mutation == "reverse":
        actual, expected = expected, actual
    elif mutation == "unrelated-envelope-field":
        actual["surprise"] = _PRIVATE
    elif mutation == "different-query":
        actual["q"] = "different query"
    tests = _replay(tmp_path, "AQL example", fixture, actual, expected, mutation)
    report = assemble_report(
        report_input(suites=[("I_QUERY_SERVICE", "Query", tests)]),
        [named(exception, (tests[0].id,))],
    )
    [result] = report["suites"][0]["tests"]
    assert result["outcome"] == ("named-exception" if mutation is None else "fail")
    assert result["exceptionId"] == (exception if mutation is None else None)
    assert _PRIVATE not in serialise_json(report)
    assert _PRIVATE not in render_markdown(report)


def test_given_unknown_single_exception_when_diff_evidence_matches_another_rule_then_it_is_not_waived(tmp_path):
    actual, expected = _payload([["a"]] * 5), _payload([["a"]])
    tests = _replay(tmp_path, "AQL example", _SMOKE, actual, expected)
    report = assemble_report(
        report_input(suites=[("I_QUERY_SERVICE", "Query", tests)]),
        [named("OTHER", (tests[0].id,))],
    )
    assert report["suites"][0]["tests"][0]["outcome"] == "fail"
