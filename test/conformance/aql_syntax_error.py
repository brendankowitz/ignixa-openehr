"""Prove NSV-005 and NSV-006 from the keyword tree Robot recorded: LIMIT before ORDER BY is answered with a 400.

The corrected STANDARD loaded-DB B-104 and B-105 send `LIMIT 5 ORDER BY c/context/start_time ASC|DESC`. AQL 1.1
section 3.13.1 puts ORDER BY before LIMIT, so the server rejects the query at line 1, column 37 before running it.
The proof requires the request file, the sent body and the logged 400 reply to agree on exactly that query and
diagnostic, the status assertion to be the only failure, and every later step to be NOT RUN. Only the exception ID
is returned; neither the request nor the reply leave this module.
"""

import re

from robot.result import TestCase

from aql_difference import keyword_shape, only_keyword

_RESOURCE = "aql_query_keywords."
_EXECUTE = _RESOURCE + "execute ad-hoc query and check result (loaded DB)"
SYNTAX_ERROR_FAIL_MESSAGE = (
    "400 is not one of [200]\n\nFailed validating 'enum' in schema:\n    {'enum': [200], 'type': 'integer'}\n\n"
    "On instance:\n    400"
)
_QUERY_PREFIX = "SELECT c FROM COMPOSITION c LIMIT 5 ORDER BY c/context/start_time "
# (execute-keyword arguments) -> (test name, request text, exception ID)
_CASES = {
    ("B/104_get_compositions_top_5_ordered_by_starttime_asc.json", "B/104.tmp.json"): (
        "B-104 Get Compositions (filtered: top 5, ordered by: start_time ASC)", _QUERY_PREFIX + "ASC", "NSV-005",
    ),
    ("B/105_get_compositions_top_5_ordered_by_starttime_desc.json", "B/105.tmp.json"): (
        "B-105 Get Compositions (filtered: top 5, ordered by: start_time DESC)", _QUERY_PREFIX + "DESC", "NSV-006",
    ),
}
SYNTAX_ERROR_EXCEPTIONS = frozenset(exception for _, _, exception in _CASES.values())
_REQUEST_LINE = re.compile(r"send: b'POST /tenant/[^/\s]+/openehr/v1/query/aql HTTP/1\.1\\r\\n")
_REPLY_LINE = "reply: 'HTTP/1.1 400 Bad Request\\r\\n'"
# Only the logged `${resp}` through the diagnostic's position is read, so stages recorded at Robot's default assigned-
# value length, which cut the reply shortly after it, are proven too. A reply cut before the position proves nothing.
_RESPONSE = re.compile(
    r"\$\{resp\} = \{'seconds': [0-9.e-]+, 'status': 400, 'body': \{'message': 'The request is not valid\.', "
    r"'code': 400, 'errors': \[\{'_type': 'DV_CODED_TEXT', "
    r"'value': 'The AQL query is not valid \(line 1, column 37\)\.', 'de"
)


def verified_syntax_error(leaf) -> str | None:
    """Return NSV-005 or NSV-006 only if `leaf` is the status assertion of that test's syntax 400."""
    if (
        leaf.name != "REST.Integer" or leaf.args != ("response status", "200") or leaf.status != "FAIL"
        or [m.message for m in leaf.messages if m.level == "FAIL"] != [SYNTAX_ERROR_FAIL_MESSAGE]
    ):
        return None
    post = leaf.parent
    run = getattr(post, "parent", None)
    execute = getattr(run, "parent", None)
    test = getattr(execute, "parent", None)
    case = _CASES.get(getattr(execute, "args", None))
    if (
        case is None or not isinstance(test, TestCase) or test.name != case[0] or test.status != "FAIL"
        or test.setup or test.teardown or list(test.body) != [execute] or execute.name != _EXECUTE
        or getattr(run, "name", None) != _RESOURCE + "execute ad-hoc query"
        or getattr(post, "name", None) != _RESOURCE + "POST /query/aql (REST)"
        or not _unexecuted_after_failure(execute, run, post, leaf)
    ):
        return None
    load = only_keyword(run, _RESOURCE + "load valid query test-data-set")
    loader = only_keyword(load, "JSONLibrary.Load JSON From File", ("${VALID QUERY DATA SETS}/${valid_test_data_set}",))
    sent = only_keyword(post, "REST.POST", ("/query/aql", "${payload}", "headers=${headers}"))
    if loader is None or sent is None:
        return None
    request = case[1]
    loaded = [m.message for m in loader.messages if m.level == "INFO"]
    logged = [m.message for m in sent.messages if m.level == "INFO"]
    return case[2] if (
        loaded == [f"${{file}} = {{'q': '{request}'}}"] and _exchange_is(logged, request)
    ) else None


def _unexecuted_after_failure(execute, run, post, leaf) -> bool:
    return (
        keyword_shape(execute, (run.name, "FAIL"), (_RESOURCE + "check response: is positive", "NOT RUN"),
                      (_RESOURCE + "check response (LOADED DB): returns correct content", "NOT RUN"))
        and keyword_shape(run, ("BuiltIn.Set Test Variable", "PASS"),
                          (_RESOURCE + "load valid query test-data-set", "PASS"), (post.name, "FAIL"))
        and keyword_shape(post, ("generic_keywords.prepare new request session", "PASS"), ("REST.POST", "PASS"),
                          (leaf.name, "FAIL"), ("BuiltIn.Set Test Variable", "NOT RUN"),
                          ("BuiltIn.Log To Console", "NOT RUN"), ("REST.Output", "NOT RUN"),
                          ("BuiltIn.Set Test Variable", "NOT RUN"))
    )


def _exchange_is(logged: list[str], request: str) -> bool:
    """One send/reply log whose request line, sent body and 400 reply match, and one `${resp}` log of that 400."""
    responses = [m for m in logged if m.startswith("${resp} = ")]
    exchanges = [m for m in logged if m.startswith("send: b'POST ")]
    if len(responses) != 1 or len(exchanges) != 1 or len(logged) != 2 or _RESPONSE.match(responses[0]) is None:
        return False
    lines = exchanges[0].split("\n")
    return (
        _REQUEST_LINE.match(lines[0]) is not None
        and lines.count(f"send: b'{{\"q\": \"{request}\"}}'") == 1
        and lines.count(_REPLY_LINE) == 1
    )
