"""NSV-005 and NSV-006: corrected STANDARD B-104 and B-105 send LIMIT before ORDER BY and get an AQL syntax 400.

The evidence mirrors the keyword tree of stage 1227T195555: the loaded request, the logged HTTP exchange and the
failing status assertion must all agree, or nothing is waived.
"""

from dataclasses import replace
from pathlib import Path

import pytest
from robot.utils import format_assign_message

from named_exceptions import load_named_exceptions
from test_aql_difference_evidence import _keyword
from test_aql_empty_result_exceptions import (
    _LOADED_CHECK, _LOADED_EXECUTE, _PRIVATE, _RESOURCE, _assert_private_not_published, _assign, _message, _only,
    _report, _write,
)

_VARIANT_REGISTRY = Path(__file__).resolve().parent.parent / "conformance-supplementary-standard-variant-exceptions.json"
_STANDARD_REGISTRY = Path(__file__).resolve().parent.parent / "standard-exceptions.json"
_FILE = "I_QUERY_SERVICE/execute_ad_hoc_query/I_QUERY_SERVICE.execute_ad_hoc_query-loaded_db.robot"
_STATUS_MESSAGE = (
    "400 is not one of [200]\n\nFailed validating 'enum' in schema:\n    {'enum': [200], 'type': 'integer'}\n\n"
    "On instance:\n    400"
)
_DIAGNOSTIC = "The AQL query is not valid (line 1, column 37)."

# exception id -> (test name, fixture arguments, request text)
_CASES = {
    "NSV-005": (
        "B-104 Get Compositions (filtered: top 5, ordered by: start_time ASC)",
        ("B/104_get_compositions_top_5_ordered_by_starttime_asc.json", "B/104.tmp.json"),
        "SELECT c FROM COMPOSITION c LIMIT 5 ORDER BY c/context/start_time ASC",
    ),
    "NSV-006": (
        "B-105 Get Compositions (filtered: top 5, ordered by: start_time DESC)",
        ("B/105_get_compositions_top_5_ordered_by_starttime_desc.json", "B/105.tmp.json"),
        "SELECT c FROM COMPOSITION c LIMIT 5 ORDER BY c/context/start_time DESC",
    ),
}


def _variant(exception_id):
    [exception] = [e for e in load_named_exceptions(_VARIANT_REGISTRY) if e.id == exception_id]
    return exception


def _http_log(query, status_line, host_note):
    return (
        "send: b'POST /tenant/1621827395/openehr/v1/query/aql HTTP/1.1\\r\\nHost: 127.0.0.1:18102\\r\\n"
        f"User-Agent: RESTinstance/1.1.0\\r\\n{host_note}Content-Length: 78\\r\\n\\r\\n'\n"
        f"send: b'{{\"q\": \"{query}\"}}'\n"
        f"reply: 'HTTP/1.1 {status_line}\\r\\n'\n"
        "header: Content-Type: application/json; charset=utf-8\nheader: Cache-Control: no-store"
    )


def _resp(status, diagnostic):
    return (
        f"${{resp}} = {{'seconds': 0.003628, 'status': {status}, 'body': {{'message': 'The request is not valid.', "
        f"'code': {status}, 'errors': [{{'_type': 'DV_CODED_TEXT', 'value': '{diagnostic}', 'de..."
    )


def _reply(seconds):
    """The 400 reply RESTinstance assigns to `${resp}`, headers included."""
    return {
        "seconds": seconds,
        "status": 400,
        "body": {"message": "The request is not valid.", "code": 400, "errors": [{
            "_type": "DV_CODED_TEXT", "value": _DIAGNOSTIC,
            "defining_code": {"terminology_id": {"value": "local"}, "code_string": "400"},
        }]},
        "headers": {
            "Content-Type": "application/json; charset=utf-8", "Date": "Mon, 28 Dec 2026 17:55:40 GMT",
            "Cache-Control": "no-store", "Transfer-Encoding": "chunked",
        },
    }


def _syntax_error(tmp_path, exception_id="NSV-005", mutation=None, resp_log=None):
    name, args, query = _CASES[exception_id]
    file_query, sent_query = query, query
    status, status_line, diagnostic = 400, "400 Bad Request", _DIAGNOSTIC
    fail_text = _STATUS_MESSAGE
    if mutation == "file-query":
        file_query = query.replace("LIMIT 5 ORDER BY", "ORDER BY")
    elif mutation == "sent-query":
        sent_query = query.replace("LIMIT 5", "LIMIT 6")
    elif mutation == "both-queries-other":
        file_query = sent_query = query.replace("c/context/start_time", "c/name/value")
    elif mutation == "both-queries-valid-order":
        file_query = sent_query = query.replace("LIMIT 5 ORDER BY c/context/start_time", "ORDER BY c/context/start_time").replace(" DESC", " DESC LIMIT 5").replace(" ASC", " ASC LIMIT 5")
    elif mutation == "query-case":
        file_query = sent_query = query.lower()
    elif mutation == "other-direction":
        file_query = sent_query = query.replace("ASC", "DESC") if "ASC" in query else query.replace("DESC", "ASC")
    elif mutation == "resp-status":
        status = 200
    elif mutation == "resp-status-422":
        status = 422
    elif mutation == "reply-status":
        status_line = "200 OK"
    elif mutation == "reply-status-422":
        status_line = "422 Unprocessable Entity"
    elif mutation == "fail-status":
        fail_text = fail_text.replace("400", "422")
    elif mutation == "fail-extra":
        fail_text += "\n" + _PRIVATE
    elif mutation == "diagnostic-column":
        diagnostic = diagnostic.replace("column 37", "column 38")
    elif mutation == "diagnostic-line":
        diagnostic = diagnostic.replace("line 1", "line 2")
    elif mutation == "diagnostic-text":
        diagnostic = "The AQL query could not be executed (line 1, column 37)."
    elif mutation == "diagnostic-missing-position":
        diagnostic = "The AQL query is not valid."
    elif mutation == "diagnostic-suffix":
        diagnostic = _DIAGNOSTIC[:-1] + " at 'LIMIT'."

    def build(test):
        execute = _keyword(test, _RESOURCE, _LOADED_EXECUTE, _swap(args, mutation), "FAIL")
        run = _keyword(execute, _RESOURCE, "execute ad-hoc query", ("${aql_payload}",), "FAIL")
        _keyword(run, "BuiltIn", "Set Test Variable", ("${KEYWORD NAME}", "AD-HOC QUERY"))
        load = _keyword(run, _RESOURCE, "load valid query test-data-set", ("${valid_test_data_set}",))
        loader = _keyword(
            load, "JSONLibrary", "Load JSON From File", ("${VALID QUERY DATA SETS}/${valid_test_data_set}",),
        )
        _assign(loader, "${file}")
        if mutation != "no-file-log":
            _message(loader, "INFO", f"${{file}} = {{'q': '{file_query}'}}")
        if mutation == "second-file-log":
            _message(loader, "INFO", f"${{file}} = {{'q': '{query}'}}")
        _keyword(load, "BuiltIn", "Set Test Variable", ("${test_data}", "${file}"))
        _keyword(load, "BuiltIn", "Set Test Variable", ("${payload}", "${file}"))
        post = _keyword(run, _RESOURCE, "POST /query/aql (REST)", ("JSON",), "FAIL")
        _keyword(post, "generic_keywords", "prepare new request session", ("${format}",))
        sent = _keyword(post, "REST", "POST", ("/query/aql", "${payload}", "headers=${headers}"))
        _assign(sent, "${resp}")
        if mutation != "no-http-log":
            _message(sent, "INFO", _http_log(sent_query, status_line, f"X-Note: {_PRIVATE}\\r\\n"))
        if mutation != "no-resp-log":
            _message(sent, "INFO", resp_log or _resp(status, diagnostic))
        if mutation == "second-resp-log":
            _message(sent, "INFO", _resp(400, _DIAGNOSTIC))
        assertion = _keyword(post, "REST", "Integer", _integer_args(mutation), "FAIL")
        _message(assertion, "FAIL", fail_text)
        _message(assertion, "DEBUG", "Traceback (most recent call last): " + _PRIVATE)
        not_run = "PASS" if mutation == "not-run-executed" else "NOT RUN"
        _keyword(post, "BuiltIn", "Set Test Variable", ("${response}", "${resp}"), not_run)
        _keyword(post, "BuiltIn", "Log To Console", ("ACTUAL",), not_run)
        _keyword(post, "REST", "Output", ("response body",), not_run)
        _keyword(post, "BuiltIn", "Set Test Variable", ("${response body}", "${resp_body}"), not_run)
        positive = _keyword(execute, _RESOURCE, "check response: is positive", (), "NOT RUN")
        if mutation == "positive-ran":
            positive.find("status").set("status", "PASS")
        _keyword(execute, _RESOURCE, _LOADED_CHECK, ("${expected}", "${ignore_order}"), "NOT RUN")
        if mutation == "extra-failure":
            failure = _keyword(test, "BuiltIn", "Fail", status="FAIL")
            _message(failure, "FAIL", _PRIVATE)
        elif mutation == "extra-keyword":
            _keyword(test, "BuiltIn", "Log", ("done",))

    test_name = "B-105 Renamed" if mutation == "renamed" else name
    return _write(tmp_path, _FILE, test_name, _STATUS_MESSAGE, build)


def _swap(args, mutation):
    if mutation == "other-test-fixtures":
        return _CASES["NSV-006" if "104" in args[0] else "NSV-005"][1]
    if mutation == "other-expected-file":
        return (args[0], "B/100.tmp.json")
    return args


def _integer_args(mutation):
    return ("response status", "201") if mutation == "other-assertion" else ("response status", "200")


_MUTATIONS = [
    "file-query", "sent-query", "both-queries-other", "both-queries-valid-order", "query-case", "other-direction",
    "resp-status", "resp-status-422", "reply-status", "reply-status-422", "fail-status", "fail-extra",
    "diagnostic-column", "diagnostic-line", "diagnostic-text", "diagnostic-missing-position", "diagnostic-suffix",
    "no-file-log", "second-file-log", "no-http-log", "no-resp-log", "second-resp-log", "other-assertion",
    "not-run-executed", "positive-ran", "extra-failure", "extra-keyword", "other-test-fixtures",
    "other-expected-file",
]


@pytest.mark.parametrize("exception_id", ["NSV-005", "NSV-006"])
@pytest.mark.parametrize("mutation", [None, *_MUTATIONS])
def test_given_limit_before_order_by_when_the_syntax_400_is_exactly_recorded_then_only_that_test_is_waived(
    tmp_path, exception_id, mutation,
):
    tests = _syntax_error(tmp_path, exception_id, mutation)
    report = _report(tests, _variant(exception_id))
    result = _only(report)
    assert result["outcome"] == ("named-exception" if mutation is None else "fail")
    assert result["exceptionId"] == (exception_id if mutation is None else None)
    _assert_private_not_published(report)


@pytest.mark.parametrize(("seconds", "outcome"), [(0.003044, "named-exception"), (0.0033039999999999996, "fail")])
def test_given_a_reply_cut_at_robots_default_length_when_judged_then_it_is_waived_only_if_the_position_survived(
    tmp_path, seconds, outcome,
):
    log = format_assign_message("${resp}", _reply(seconds))
    assert log.endswith("...")

    report = _report(_syntax_error(tmp_path, resp_log=log), _variant("NSV-005"))

    assert _only(report)["outcome"] == outcome


def test_given_a_test_renamed_when_its_evidence_is_complete_then_it_is_not_waived(tmp_path):
    tests = _syntax_error(tmp_path, "NSV-005", "renamed")
    exception = replace(_variant("NSV-005"), tests=(tests[0].id,), signatures=None)
    assert _only(_report(tests, exception))["outcome"] == "fail"


@pytest.mark.parametrize(("owner", "other"), [("NSV-005", "NSV-006"), ("NSV-006", "NSV-005")])
def test_given_evidence_for_one_variant_when_listed_under_the_other_then_it_is_not_waived(tmp_path, owner, other):
    tests = _syntax_error(tmp_path, owner)
    exception = replace(_variant(other), tests=(tests[0].id,), signatures=None)
    assert _only(_report(tests, exception))["outcome"] == "fail"


@pytest.mark.parametrize("exception_id", ["NSV-005", "NSV-006"])
def test_given_variant_registry_when_loaded_then_each_entry_names_exactly_its_test(exception_id):
    exception = _variant(exception_id)
    name, args, query = _CASES[exception_id]
    assert exception.tests == (f"{_FILE}::{name}",)
    assert exception.category == "upstream-defect" and exception.approved
    assert args[0] in exception.reason and query in exception.reason
    for text in ("ORDER BY", "LIMIT", "400", "line 1, column 37", "3.13.1"):
        assert text in exception.reason
    assert "AQL.html" in exception.reference
    [signature] = exception.signatures.values()
    assert (signature.keyword, signature.status, signature.count, signature.context) == (
        "REST.Integer", "FAIL", 1, "POST /query/aql (REST)",
    )
    assert signature.message.fullmatch("400 is not one of [200]")


def test_given_the_two_registries_when_loaded_then_the_variant_ids_exist_only_in_the_variant_registry():
    standard = {e.id for e in load_named_exceptions(_STANDARD_REGISTRY)}
    assert not standard & {"NSV-005", "NSV-006"}
