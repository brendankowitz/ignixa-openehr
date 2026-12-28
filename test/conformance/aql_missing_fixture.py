"""Prove NS-012 from the keyword tree Robot recorded: one template iteration names a request file upstream lacks.

The empty-DB B-100 template lists three fixtures. `B/101_get_compositions_top_5.json` is not part of the
vendored query data sets, so loading it raises OSError before any request is made. The proof requires that
exact load failure, that the other two iterations sent their requests and passed (HTTP 200, empty result for
the query they sent), and that nothing else failed. Operand values are never returned.
"""

import re

from robot.result import TestCase

from aql_difference import keyword_shape, only_keyword, read_result

MISSING_FIXTURE_EXCEPTION = "NS-012"
_RESOURCE = "aql_query_keywords."
_EXECUTE = _RESOURCE + "execute ad-hoc query and check result (empty DB)"
_CHECK = _RESOURCE + "check response (EMPTY DB): returns correct content for"
_LOAD = "JSONLibrary.Load JSON From File"
_LOAD_ARGS = ("${VALID QUERY DATA SETS}/${valid_test_data_set}",)
_MISSING = "B/101_get_compositions_top_5.json"
_FILE_NOT_FOUND = re.compile(
    r"JSON file: .+/_resources/test_data_sets/query/aql_queries_valid/B/101_get_compositions_top_5\.json not found"
)
# `${resp}` is logged at INFO by REST.POST; its status is the HTTP status of the response.
_SENT_RESPONSE = re.compile(r"\$\{resp\} = \{'seconds': [0-9.e-]+, 'status': 200, 'body': ")
# Iteration order and the query each sent request carries.
_ITERATIONS = (
    ("B/100_get_compositions_from_all_ehrs.json", "SELECT c FROM COMPOSITION c"),
    (_MISSING, None),
    ("B/102_get_compositions_orderby_name.json", "SELECT c FROM COMPOSITION c ORDER BY c/name/value ASC"),
)


def verified_missing_fixture(leaf) -> str | None:
    """Return NS-012 only if `leaf` is the load of the missing B/101 file in the recorded empty-DB B-100 shape."""
    if leaf.name != _LOAD or leaf.args != _LOAD_ARGS or leaf.status != "FAIL":
        return None
    if [m.message for m in leaf.messages if m.level == "FAIL"] != ["OSError"]:
        return None
    errors = [m.message for m in leaf.messages if m.level == "ERROR"]
    if len(errors) != 1 or _FILE_NOT_FOUND.fullmatch(errors[0]) is None:
        return None
    load = leaf.parent
    query = getattr(load, "parent", None)
    iteration = getattr(query, "parent", None)
    test = getattr(iteration, "parent", None)
    if (
        getattr(load, "name", None) != _RESOURCE + "load valid query test-data-set"
        or getattr(query, "name", None) != _RESOURCE + "execute ad-hoc query"
        or getattr(iteration, "name", None) != _EXECUTE or getattr(iteration, "args", None) != (_MISSING,)
        or not isinstance(test, TestCase) or not _missing_shape(test, iteration, query, load, leaf)
    ):
        return None
    return MISSING_FIXTURE_EXCEPTION if _sent_iterations_passed(test) else None


def _keywords(item) -> list:
    return [child for child in getattr(item, "body", ()) if child.type == "KEYWORD"]


def _missing_shape(test, iteration, query, load, leaf) -> bool:
    # NOT RUN POST and NOT RUN checks prove that the failing iteration sent no request.
    return (
        test.status == "FAIL" and iteration.status == "FAIL"
        and keyword_shape(iteration, (_RESOURCE + "execute ad-hoc query", "FAIL"),
                          (_RESOURCE + "check response: is positive", "NOT RUN"), (_CHECK, "NOT RUN"))
        and keyword_shape(query, ("BuiltIn.Set Test Variable", "PASS"), (load.name, "FAIL"),
                          (_RESOURCE + "POST /query/aql (REST)", "NOT RUN"))
        and keyword_shape(load, (leaf.name, "FAIL"), ("BuiltIn.Set Test Variable", "NOT RUN"),
                          ("BuiltIn.Set Test Variable", "NOT RUN"))
    )


def _sent_iterations_passed(test) -> bool:
    iterations = _keywords(test)
    if (
        len(iterations) != len(list(test.body)) or test.setup or test.teardown
        or [(i.name, i.args) for i in iterations] != [(_EXECUTE, (fixture,)) for fixture, _ in _ITERATIONS]
    ):
        return False
    # The failing iteration was proved by `_missing_shape`; the others must have sent their request.
    return all(
        query is None or _sent_iteration_passed(iteration, query)
        for iteration, (_, query) in zip(iterations, _ITERATIONS)
    )


def _sent_iteration_passed(iteration, query_text: str) -> bool:
    if iteration.status != "PASS" or any(child.status != "PASS" for child in _keywords(iteration)):
        return False
    query = only_keyword(iteration, _RESOURCE + "execute ad-hoc query")
    positive = only_keyword(iteration, _RESOURCE + "check response: is positive")
    check = only_keyword(iteration, _CHECK)
    post = only_keyword(query, _RESOURCE + "POST /query/aql (REST)")
    if None in (query, positive, check, post) or only_keyword(check, "BuiltIn.Should Be Empty") is None:
        return False
    sent = only_keyword(post, "REST.POST")
    log = only_keyword(post, "REST.Output", ("response body",))
    if (
        sent is None or log is None or only_keyword(post, "REST.Integer", ("response status", "200")) is None
        or only_keyword(positive, "REST.Integer", ("response status", "200")) is None
        or sum(_SENT_RESPONSE.match(m.message) is not None for m in sent.messages if m.level == "INFO") != 1
    ):
        return False
    result = read_result(log)
    return result is not None and result["q"] == query_text and result["rows"] == []
