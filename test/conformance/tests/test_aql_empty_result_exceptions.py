"""NS-012, NS-013 and NS-014: Robot keyword structure replayed from the archived official STANDARD run.

Each positive builds the exact structure Robot recorded for one failing test; each mutation changes one fact
that the exception's proof depends on. Operand values never reach a published report.
"""

import json
from copy import deepcopy
from dataclasses import replace
from pathlib import Path
from xml.etree import ElementTree as ET

import pytest

from named_exceptions import load_named_exceptions
from report import assemble_report, collect_tests, render_markdown, serialise_json
from report_helpers import VENDOR, report_input
from test_aql_difference_evidence import _keyword, _output

_PRIVATE = "private-payload-sentinel"
_REGISTRY = Path(__file__).resolve().parent.parent / "standard-exceptions.json"
_RESOURCE = "aql_query_keywords"
_EMPTY_EXECUTE = "execute ad-hoc query and check result (empty DB)"
_EMPTY_CHECK = "check response (EMPTY DB): returns correct content for"
_LOADED_EXECUTE = "execute ad-hoc query and check result (loaded DB)"
_LOADED_CHECK = "check response (LOADED DB): returns correct content"
_EMPTY_FILE = "I_QUERY_SERVICE/execute_ad_hoc_query/I_QUERY_SERVICE.execute_ad_hoc_query-empty_db.robot"
_SMOKE_FILE = "I_QUERY_SERVICE/I_QUERY_SERVICE.smoke_test.robot"

_B100 = "B/100_get_compositions_from_all_ehrs.json"
_B101 = "B/101_get_compositions_top_5.json"
_B102 = "B/102_get_compositions_orderby_name.json"
_B100_QUERY = "SELECT c FROM COMPOSITION c"
_B102_QUERY = "SELECT c FROM COMPOSITION c ORDER BY c/name/value ASC"
_B100_TEST = "B-100 Execute Ad-Hoc Query - Get Composition(s)"
_B100_STAGE = f"C:/{_PRIVATE}/robot/_resources/test_data_sets/query/aql_queries_valid/"

_D311 = "D/311_select_data_values_from_all_ehrs_contains_composition_with_archetype.json"
_D311_TEST = "D-311 Execute Ad-Hoc Query - Get Data"
_D311_ACTUAL_Q = (
    "select e/ehr_id, e/time_created, e/system_id from EHR e CONTAINS COMPOSITION c "
    "WHERE c/archetype_node_id=$archetype_id"
)
_D311_EXPECTED_Q = _D311_ACTUAL_Q.replace("=$archetype_id", "='$archetype_id'")
_D311_COLUMNS = [
    {"name": "#0", "path": "/ehr_id"}, {"name": "#1", "path": "/time_created"}, {"name": "#2", "path": "/system_id"},
]

_B102_TEST = "B-102 Execute Ad-Hoc Query - Get Compositions (ordered by: name)"
_B102_NAMES = ["A_Minimal", "C_Minimal", "E_Minimal", "G_Minimal", "I_Minimal"]


def _message(parent, level, text):
    ET.SubElement(parent, "msg", level=level).text = text


def _assign(node, name):
    ET.SubElement(node, "var").text = name


def _is_positive(iteration, status="PASS"):
    positive = _keyword(iteration, _RESOURCE, "check response: is positive", status=status)
    _keyword(positive, "REST", "Integer", ("response status", "200"), status)


def _post(query, actual, *, http_status=200, status="PASS"):
    post = _keyword(query, _RESOURCE, "POST /query/aql (REST)", ("JSON",), status)
    rest = _keyword(post, "REST", "POST", ("/query/aql", "${payload}", "headers=${headers}"), status)
    _assign(rest, "${resp}")
    _message(rest, "INFO", f"${{resp}} = {{'seconds': 0.154934, 'status': {http_status}, 'body': {{'meta': {{")
    _keyword(post, "REST", "Integer", ("response status", "200"), status)
    log = _output(post, "response body", actual)
    _assign(log, "${resp_body}")
    _message(log, "INFO", "${resp_body} = {'meta': {'_type': 'RESULT_SET'")
    set_body = _keyword(post, "BuiltIn", "Set Test Variable", ("${response body}", "${resp_body}"))
    return post, log, set_body


def _load_request(query, fixture_text):
    load = _keyword(query, _RESOURCE, "load valid query test-data-set", ("${valid_test_data_set}",))
    loader = _keyword(
        load, "JSONLibrary", "Load JSON From File", ("${VALID QUERY DATA SETS}/${valid_test_data_set}",),
    )
    _assign(loader, "${file}")
    _message(loader, "INFO", f"${{file}} = {{'q': '{fixture_text}'}}")
    return load


def _empty_check(iteration, expected, *, differs):
    check = _keyword(iteration, _RESOURCE, _EMPTY_CHECK, ("${aql_payload}",), "FAIL" if differs else "PASS")
    _output(check, "${expected result}", expected)
    comparator = _keyword(
        check, "jsonlib", "Compare Jsons Ignoring Properties", ("${response body}", "${expected result}"),
    )
    _assign(comparator, "&{diff}")
    assertion = _keyword(
        check, "BuiltIn", "Should Be Empty", ("${diff}", "msg=DIFF DETECTED!"), "FAIL" if differs else "PASS",
    )
    if differs:
        _message(assertion, "FAIL", "DIFF DETECTED!")
    return check


def _empty_iteration(test, fixture, actual, expected, *, differs=False, http_status=200):
    iteration = _keyword(test, _RESOURCE, _EMPTY_EXECUTE, (fixture,), "FAIL" if differs else "PASS")
    query = _keyword(iteration, _RESOURCE, "execute ad-hoc query", ("${aql_payload}",))
    _load_request(query, "request")
    _post(query, actual, http_status=http_status)
    _is_positive(iteration)
    _empty_check(iteration, expected, differs=differs)
    return iteration


def _write(tmp_path, source, test, status_text, build, before=None):
    robot = ET.Element("robot", schemaversion="3")
    suite = ET.SubElement(robot, "suite", name="a", source=str(tmp_path / source))
    if before is not None:
        before(suite)
    node = ET.SubElement(suite, "test", name=test)
    build(node)
    ET.SubElement(node, "status", status="FAIL").text = status_text
    path = tmp_path / "output.xml"
    ET.ElementTree(robot).write(path, encoding="utf-8")
    return collect_tests(path, tmp_path, VENDOR)


def _extra_failure(test):
    failure = _keyword(test, "BuiltIn", "Fail", status="FAIL")
    _message(failure, "FAIL", _PRIVATE)


# ---- NS-012: B-100 (empty DB) names a fixture that upstream does not contain --------------------------------

def _empty_body(query, rows=None):
    return {
        "meta": {"_type": "RESULT_SET"}, "q": query,
        "columns": [{"name": "#0", "path": "/"}], "rows": [] if rows is None else rows,
    }


def _b100(tmp_path, mutation=None):
    sent = {
        _B100: (_B100_QUERY, _empty_body(_B100_QUERY), _empty_body(_B100_QUERY)),
        _B102: (_B102_QUERY, _empty_body(_B102_QUERY), _empty_body(_B102_QUERY)),
    }
    missing_path = _B100_STAGE + _B101
    if mutation == "nonempty-rows":
        sent[_B100][1]["rows"] = [[_PRIVATE]]
    elif mutation == "different-q":
        sent[_B102][1]["q"] = _PRIVATE
    elif mutation == "other-path":
        missing_path = _B100_STAGE + "B/103_get_compositions_within_timewindow.json"
    elif mutation == "wrong-directory":
        missing_path = f"C:/{_PRIVATE}/other/B/{_B101}"

    def build(test):
        for fixture in (_B100, _B101, _B102):
            if fixture == _B101:
                other = "B/103_get_compositions_within_timewindow.json"
                _missing_iteration(test, missing_path, mutation, other if mutation == "other-fixture" else _B101)
                continue
            _, actual, expected = sent[fixture]
            iteration = _empty_iteration(
                test, fixture, actual, expected, http_status=500 if mutation == "http-500" and fixture == _B100 else 200,
            )
            if mutation == "unparseable" and fixture == _B100:
                iteration.find(".//kw[@name='Output']/msg").text = '{"rows": [' + _PRIVATE
        if mutation == "extra-iteration":
            _empty_iteration(test, _B102, *sent[_B102][1:])
        elif mutation == "missing-iteration":
            test.remove(test.findall("kw")[-1])
        elif mutation == "extra-failure":
            _extra_failure(test)

    return _write(tmp_path, _EMPTY_FILE, _B100_TEST, "OSError", build)


def _missing_iteration(test, path, mutation, fixture):
    iteration = _keyword(test, _RESOURCE, _EMPTY_EXECUTE, (fixture,), "FAIL")
    query = _keyword(iteration, _RESOURCE, "execute ad-hoc query", ("${aql_payload}",), "FAIL")
    _keyword(query, "BuiltIn", "Set Test Variable", ("${KEYWORD NAME}", "AD-HOC QUERY"))
    load = _keyword(query, _RESOURCE, "load valid query test-data-set", ("${valid_test_data_set}",), "FAIL")
    loader = _keyword(
        load, "JSONLibrary", "Load JSON From File", ("${VALID QUERY DATA SETS}/${valid_test_data_set}",), "FAIL",
    )
    _assign(loader, "${file}")
    if mutation != "no-error-log":
        _message(loader, "ERROR", f"JSON file: {path} not found")
    _message(loader, "FAIL", "IOError" if mutation == "other-error" else "OSError")
    skipped = "PASS" if mutation == "sent-b101" else "NOT RUN"
    _keyword(load, "BuiltIn", "Set Test Variable", ("${test_data}", "${file}"), skipped)
    _keyword(load, "BuiltIn", "Set Test Variable", ("${payload}", "${file}"), skipped)
    _keyword(query, _RESOURCE, "POST /query/aql (REST)", ("JSON",), skipped)
    _keyword(iteration, _RESOURCE, "check response: is positive", status="NOT RUN")
    _keyword(iteration, _RESOURCE, _EMPTY_CHECK, ("${aql_payload}",), "NOT RUN")


_B100_MUTATIONS = [
    "other-fixture", "other-path", "wrong-directory", "no-error-log", "other-error", "sent-b101", "nonempty-rows",
    "different-q", "unparseable", "http-500", "missing-iteration", "extra-iteration", "extra-failure",
]


def _report(tests, *exceptions):
    return assemble_report(report_input(suites=[("I_QUERY_SERVICE", "Query", tests)]), list(exceptions))


def _registry(exception_id):
    [exception] = [e for e in load_named_exceptions(_REGISTRY) if e.id == exception_id]
    return exception


def _only(report):
    """The last test's result; a suite may hold passing predecessors that the proof reads."""
    *_, result = report["suites"][0]["tests"]
    return result


def _assert_private_not_published(report):
    assert _PRIVATE not in serialise_json(report)
    assert _PRIVATE not in render_markdown(report)


@pytest.mark.parametrize("mutation", [None, *_B100_MUTATIONS])
def test_given_empty_db_b100_when_one_listed_fixture_is_missing_then_only_that_failure_is_waived(tmp_path, mutation):
    tests = _b100(tmp_path, mutation)
    report = _report(tests, _registry("NS-012"))
    result = _only(report)
    assert result["outcome"] == ("named-exception" if mutation is None else "fail")
    assert result["exceptionId"] == ("NS-012" if mutation is None else None)
    _assert_private_not_published(report)


def test_given_registry_when_ns012_loaded_then_it_names_exactly_the_empty_db_b100_test():
    exception = _registry("NS-012")
    assert exception.tests == (f"{_EMPTY_FILE}::{_B100_TEST}",)
    assert exception.category == "upstream-defect" and exception.approved
    assert _B101 in exception.reason and "aql_queries_valid" in exception.reason


# ---- NS-013: D-311 (empty DB) expects a quoted AQL parameter -------------------------------------------------

def _d311_operands():
    columns = deepcopy(_D311_COLUMNS)
    meta = {"_type": "RESULT_SET"}
    actual = {"meta": meta, "q": _D311_ACTUAL_Q, "columns": columns, "rows": []}
    expected = {"meta": {"_type": "RESULTSET"}, "q": _D311_EXPECTED_Q, "columns": deepcopy(columns), "rows": []}
    return actual, expected


def _d311(tmp_path, mutation=None):
    actual, expected = _d311_operands()
    fixture = _D311
    if mutation == "actual-quoted":
        actual["q"] = _D311_EXPECTED_Q
    elif mutation == "expected-unquoted":
        expected["q"] = _D311_ACTUAL_Q
    elif mutation == "actual-other-q":
        actual["q"] = _D311_ACTUAL_Q.replace("c/archetype_node_id", "c/name/value")
    elif mutation == "expected-other-q":
        expected["q"] = _D311_EXPECTED_Q + " "
    elif mutation == "extra-column":
        actual["columns"].append({"name": "#3", "path": "/other"})
    elif mutation == "reordered-columns":
        actual["columns"].reverse()
        expected["columns"].reverse()
    elif mutation == "other-column-path":
        actual["columns"][0]["path"] = "/ehr_status"
        expected["columns"][0]["path"] = "/ehr_status"
    elif mutation == "actual-rows":
        actual["rows"] = [[_PRIVATE, _PRIVATE, _PRIVATE]]
    elif mutation == "expected-rows":
        expected["rows"] = [[_PRIVATE, _PRIVATE, _PRIVATE]]
    elif mutation == "reverse":
        actual, expected = expected, actual
    elif mutation == "envelope-field":
        actual["surprise"] = _PRIVATE
    elif mutation == "other-fixture":
        fixture = _D311.replace("D/311_", "D/312_")
    elif mutation == "actual-status":
        actual["status"] = _PRIVATE

    def build(test):
        iteration = _empty_iteration(test, fixture, actual, expected, differs=True)
        if mutation == "unparseable":
            iteration.find(".//kw[@name='Output']/msg").text = '{"rows": [' + _PRIVATE
        elif mutation == "ambiguous-json":
            iteration.find(".//kw[@name='Output']/msg").text = '{"rows": [], ' + json.dumps(actual)[1:]
        elif mutation == "missing-evidence":
            post = iteration.find(".//kw[@name='POST /query/aql (REST)']")
            post.remove(post.find("kw[@name='Output']"))
        elif mutation == "not-positive":
            iteration.find("kw[@name='check response: is positive']/status").set("status", "FAIL")
        elif mutation == "loaded-flow":
            iteration.set("name", _LOADED_EXECUTE)
        elif mutation == "extra-failure":
            _extra_failure(test)

    return _write(tmp_path, _EMPTY_FILE, _D311_TEST, "DIFF DETECTED!", build)


_D311_MUTATIONS = [
    "actual-quoted", "expected-unquoted", "actual-other-q", "expected-other-q", "extra-column", "reordered-columns",
    "other-column-path", "actual-rows", "expected-rows", "reverse", "envelope-field", "other-fixture", "actual-status",
    "unparseable", "ambiguous-json", "missing-evidence", "not-positive", "loaded-flow", "extra-failure",
]


@pytest.mark.parametrize("mutation", [None, *_D311_MUTATIONS])
def test_given_empty_db_d311_when_only_the_parameter_quoting_differs_then_only_that_diff_is_waived(tmp_path, mutation):
    tests = _d311(tmp_path, mutation)
    report = _report(tests, _registry("NS-013"))
    result = _only(report)
    assert result["outcome"] == ("named-exception" if mutation is None else "fail")
    assert result["exceptionId"] == ("NS-013" if mutation is None else None)
    _assert_private_not_published(report)


def test_given_registry_when_ns013_loaded_then_it_cites_the_parameter_rule_and_both_fixtures():
    exception = _registry("NS-013")
    assert exception.tests == (f"{_EMPTY_FILE}::{_D311_TEST}",)
    assert exception.category == "upstream-defect" and exception.approved
    assert "AQL.html#_parameters" in exception.reference or "AQL.html#_parameters" in exception.reason
    for text in (_D311_ACTUAL_Q[-24:], "='$archetype_id'", "empty_db/D/311", "loaded_db/D/311", "aql_queries_valid/D/311"):
        assert text in exception.reason


# ---- NS-014: smoke B-102 expects the template's empty blueprint --------------------------------------------

_B100_SMOKE_TEST = "B-100 Execute Ad-Hoc Query - Get Compositions From All EHRs"
_B100_SMOKE_FIXTURES = (_B100, "B/100.tmp.json")
_COMPARE_ARGS = (
    "${response body}", "${expected result}", "report_repetition=${TRUE}",
    "ignore_string_case=${TRUE}", "ignore_order=${ignore_order}",
)


def _composition(name):
    return {
        "_type": "COMPOSITION", "name": {"_type": "DV_TEXT", "value": name},
        "archetype_node_id": "openEHR-EHR-COMPOSITION.minimal.v1", "uid": {"_type": "OBJECT_VERSION_ID", "value": _PRIVATE},
        "archetype_details": {"template_id": {"value": "minimal"}}, "language": {"code_string": "en"},
        "territory": {"code_string": "DE"}, "category": {"value": "event"},
        "context": {"start_time": {"value": "2020-01-01T00:00:00Z"}, "setting": {"value": "other care"}},
        "composer": {"name": "Dr. A"},
        "content": [{"_type": "EVALUATION", "data": {"items": [{"value": {"magnitude": 7}}]}}],
    }


def _b102_operands():
    actual = {
        "meta": {"_type": "RESULT_SET", "resultsize": 5}, "q": _B102_QUERY, "columns": [{"name": "#0"}],
        "rows": [[_composition(name)] for name in _B102_NAMES],
    }
    expected = {
        "meta": {"_type": "RESULTSET", "_executed_aql": _B102_QUERY}, "q": _B102_QUERY,
        "columns": [{"name": "#0", "path": "/"}], "rows": [],
    }
    return actual, expected


def _smoke_b100(suite, expected, mutation):
    """The passing predecessor in the smoke suite: its expected operand is the independent source of five rows."""
    status = "FAIL" if mutation == "b100-failed" else "PASS"
    node = ET.SubElement(suite, "test", name="B-100 Renamed" if mutation == "b100-renamed" else _B100_SMOKE_TEST)
    args = ("B/100_other.json", "B/100.tmp.json") if mutation == "b100-other-args" else _B100_SMOKE_FIXTURES
    iteration = _keyword(node, _RESOURCE, _LOADED_EXECUTE, args, status)
    check = _keyword(iteration, _RESOURCE, _LOADED_CHECK, ("${expected}", "${ignore_order}"), status)
    if mutation == "b100-unparseable":
        _output(check, "${expected result}", expected).find("msg").text = '{"rows": [' + _PRIVATE
    elif mutation != "b100-no-expected-log":
        _output(check, "${expected result}", expected)
    compare_args = _COMPARE_ARGS[:-1] if mutation == "b100-comparator-args" else _COMPARE_ARGS
    comparator = _keyword(check, "jsonlib", "Compare Jsons Ignoring Properties", compare_args)
    _assign(comparator, "&{diff}")
    _keyword(check, "BuiltIn", "Should Be Empty", ("${diff}", "msg=DIFF DETECTED!"), status)
    if mutation == "b100-extra-keyword":
        _keyword(node, "BuiltIn", "Log", ("done",))
    ET.SubElement(node, "status", status=status)
    if mutation == "b100-not-preceding":
        between = ET.SubElement(suite, "test", name="Another test")
        ET.SubElement(between, "status", status="PASS")


def _b102(tmp_path, mutation=None):
    actual, expected = _b102_operands()
    b100 = {
        "meta": {"_type": "RESULTSET"}, "q": _B100_QUERY, "columns": [{"name": "#0", "path": "/"}],
        "rows": [[_composition(name)] for name in _B102_NAMES],
    }
    args = (_B102, "B/102.tmp.json")
    if mutation == "b100-reordered":
        b100["rows"].reverse()
    elif mutation == "actual-nested":
        actual["rows"][2][0]["context"]["start_time"]["value"] = "2020-01-02T00:00:00Z"
    elif mutation == "actual-nested-in-list":
        actual["rows"][4][0]["content"][0]["data"]["items"][0]["value"]["magnitude"] = 8
    elif mutation == "actual-nested-type":
        actual["rows"][0][0]["composer"]["name"] = ["Dr. A"]
    elif mutation == "b100-nested":
        b100["rows"][1][0]["context"]["setting"]["value"] = "primary care"
    elif mutation == "b100-nested-key":
        b100["rows"][3][0]["context"]["extra"] = {}
    elif mutation == "b100-four-rows":
        b100["rows"].pop()
    elif mutation == "b100-six-rows":
        b100["rows"].append([_composition("K_Minimal")])
    elif mutation == "b100-duplicate-row":
        b100["rows"][4] = deepcopy(b100["rows"][0])
    elif mutation == "b100-query":
        b100["q"] = _B102_QUERY
    elif mutation == "b100-columns":
        b100["columns"] = [{"name": "#0"}]
    elif mutation == "b100-no-rows":
        b100["rows"] = []
    elif mutation == "four":
        actual["rows"].pop()
    elif mutation == "six":
        actual["rows"].append([_composition("K_Minimal")])
    elif mutation == "reordered":
        actual["rows"].reverse()
    elif mutation == "other-name":
        actual["rows"][2][0]["name"]["value"] = "F_Minimal"
    elif mutation == "name-type":
        actual["rows"][0][0]["name"]["_type"] = "DV_CODED_TEXT"
    elif mutation == "other-type":
        actual["rows"][0][0]["_type"] = "OBSERVATION"
    elif mutation == "other-node-id":
        actual["rows"][0][0]["archetype_node_id"] = "openEHR-EHR-COMPOSITION.other.v1"
    elif mutation == "extra-key":
        actual["rows"][0][0]["links"] = []
    elif mutation == "missing-key":
        del actual["rows"][0][0]["composer"]
    elif mutation == "key-type":
        actual["rows"][0][0]["content"] = {}
    elif mutation == "two-cells":
        actual["rows"][0].append(_composition("A_Minimal"))
    elif mutation == "scalar-cell":
        actual["rows"][0] = [_PRIVATE]
    elif mutation == "column-path":
        actual["columns"][0]["path"] = "/"
    elif mutation == "column-name":
        actual["columns"][0]["name"] = "#1"
    elif mutation == "extra-column":
        actual["columns"].append({"name": "#1"})
    elif mutation == "expected-column-path":
        expected["columns"][0]["path"] = "/uid"
    elif mutation == "expected-rows":
        expected["rows"] = [[_composition("A_Minimal")]]
    elif mutation == "actual-q":
        actual["q"] = _B100_QUERY
    elif mutation == "expected-q":
        expected["q"] = _B100_QUERY
    elif mutation == "reverse":
        actual, expected = expected, actual
    elif mutation == "envelope-field":
        actual["surprise"] = _PRIVATE
    elif mutation == "other-expected-file":
        args = (_B102, "B/100.tmp.json")
    elif mutation == "other-query-file":
        args = ("B/100_get_compositions_from_all_ehrs.json", "B/102.tmp.json")

    def build(test):
        iteration = _keyword(test, _RESOURCE, _LOADED_EXECUTE, args, "FAIL")
        query = _keyword(iteration, _RESOURCE, "execute ad-hoc query", ("${aql_payload}",))
        post, log, set_body = _post(query, actual)
        _is_positive(iteration)
        check = _keyword(iteration, _RESOURCE, _LOADED_CHECK, ("${expected}", "${ignore_order}"), "FAIL")
        _output(check, "${expected result}", expected)
        comparator = _keyword(
            check, "jsonlib", "Compare Jsons Ignoring Properties",
            ("${response body}", "${expected result}", "report_repetition=${TRUE}",
             "ignore_string_case=${TRUE}", "ignore_order=${ignore_order}"),
        )
        _assign(comparator, "&{diff}")
        assertion = _keyword(check, "BuiltIn", "Should Be Empty", ("${diff}", "msg=DIFF DETECTED!"), "FAIL")
        _message(assertion, "FAIL", "DIFF DETECTED!")
        if mutation == "unparseable":
            log.find("msg").text = '{"rows": [' + _PRIVATE
        elif mutation == "ambiguous-json":
            log.find("msg").text = '{"rows": [], ' + json.dumps(actual)[1:]
        elif mutation == "missing-evidence":
            post.remove(log)
        elif mutation == "extra-failure":
            _extra_failure(test)
        elif mutation == "ignored-property":
            comparator.find("arg").text = "${response body}"
            ET.SubElement(comparator, "arg").text = "path=${FALSE}"
        elif mutation == "empty-flow":
            iteration.set("name", _EMPTY_EXECUTE)

    return _write(
        tmp_path, _SMOKE_FILE, _B102_TEST, "DIFF DETECTED!", build,
        None if mutation == "b100-missing" else lambda suite: _smoke_b100(suite, b100, mutation),
    )


_B102_MUTATIONS = [
    "four", "six", "reordered", "other-name", "name-type", "other-type", "other-node-id", "extra-key", "missing-key",
    "key-type", "two-cells", "scalar-cell", "column-path", "column-name", "extra-column", "expected-column-path",
    "expected-rows", "actual-q", "expected-q", "reverse", "envelope-field", "other-expected-file", "other-query-file",
    "unparseable", "ambiguous-json", "missing-evidence", "extra-failure", "ignored-property", "empty-flow",
    "actual-nested", "actual-nested-in-list", "actual-nested-type", "b100-nested", "b100-nested-key",
    "b100-four-rows", "b100-six-rows", "b100-duplicate-row", "b100-query", "b100-columns", "b100-no-rows",
    "b100-failed", "b100-renamed", "b100-other-args", "b100-comparator-args", "b100-extra-keyword",
    "b100-no-expected-log", "b100-unparseable", "b100-not-preceding", "b100-missing",
]


@pytest.mark.parametrize("mutation", [None, "b100-reordered", *_B102_MUTATIONS])
def test_given_smoke_b102_when_the_empty_blueprint_meets_five_compositions_then_only_that_diff_is_waived(
    tmp_path, mutation,
):
    tests = _b102(tmp_path, mutation)
    report = _report(tests, _registry("NS-014"))
    result = _only(report)
    waived = mutation in (None, "b100-reordered")
    assert result["outcome"] == ("named-exception" if waived else "fail")
    assert result["exceptionId"] == ("NS-014" if waived else None)
    _assert_private_not_published(report)


def test_given_registry_when_ns014_loaded_then_it_names_exactly_the_smoke_b102_test():
    exception = _registry("NS-014")
    assert exception.tests == (f"{_SMOKE_FILE}::{_B102_TEST}",)
    assert exception.category == "upstream-defect" and exception.approved
    for text in (
        "ehr_index", "compo_index", "B/102.tmp.json", "A_Minimal", "I_Minimal", "path",
        "B-100", "expected operand", "equal",
    ):
        assert text in exception.reason


# ---- Evidence is bound to its own exception ----------------------------------------------------------------

@pytest.mark.parametrize(("builder", "owner"), [(_b100, "NS-012"), (_d311, "NS-013"), (_b102, "NS-014")])
@pytest.mark.parametrize("other", ["NS-010", "NS-011", "NS-012", "NS-013", "NS-014"])
def test_given_evidence_for_one_exception_when_listed_under_another_then_it_is_not_waived(
    tmp_path, builder, owner, other,
):
    tests = builder(tmp_path)
    exception = replace(_registry(other), tests=(tests[-1].id,), signatures=None)
    result = _only(_report(tests, exception))
    assert (result["outcome"] == "named-exception") == (other == owner)
