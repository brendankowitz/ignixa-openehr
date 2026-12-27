"""Prove the reviewed AQL differences from the two JSON operands in Robot output.

Robot's assignment log can truncate the diff, and DeepDiff may ignore case, order,
metadata and some properties. Use the full REST Output messages instead; only
top-level query metadata (e.g. execution time) is outside the result comparison.
"""

import json
import re
from collections import Counter
from datetime import datetime

DIFF_MESSAGE = "DIFF DETECTED!"
DIFF_EXCEPTIONS = frozenset({"NS-011", "NSV-001", "NS-010", "NSV-002", "NCV-001", "NS-013", "NS-014"})
_RESOURCE = "aql_query_keywords."
_CHECK = _RESOURCE + "check response (LOADED DB): returns correct content"
_EXECUTE = _RESOURCE + "execute ad-hoc query and check result (loaded DB)"
_COMPARE_ARGS = (
    "${response body}", "${expected result}", "report_repetition=${TRUE}",
    "ignore_string_case=${TRUE}", "ignore_order=${ignore_order}",
)
_EMPTY_CHECK = _RESOURCE + "check response (EMPTY DB): returns correct content for"
_EMPTY_EXECUTE = _RESOURCE + "execute ad-hoc query and check result (empty DB)"
_EMPTY_COMPARE_ARGS = ("${response body}", "${expected result}")
# check keyword name -> (enclosing keyword, comparator arguments). The empty-DB keywords use the comparator
# defaults and take the payload variable as their only argument.
_FLOWS = {
    _CHECK: (_EXECUTE, _COMPARE_ARGS),
    _EMPTY_CHECK: (_EMPTY_EXECUTE, _EMPTY_COMPARE_ARGS),
}

# NS-013: empty-DB D-311 sends `=$archetype_id` (AQL 1.1 Parameters) but expects the quoted `='$archetype_id'`.
_D311_FIXTURE = "D/311_select_data_values_from_all_ehrs_contains_composition_with_archetype.json"
_D311_ACTUAL_Q = (
    "select e/ehr_id, e/time_created, e/system_id from EHR e CONTAINS COMPOSITION c "
    "WHERE c/archetype_node_id=$archetype_id"
)
_D311_EXPECTED_Q = _D311_ACTUAL_Q.replace("=$archetype_id", "='$archetype_id'")
_D311_COLUMNS = [
    {"name": "#0", "path": "/ehr_id"}, {"name": "#1", "path": "/time_created"}, {"name": "#2", "path": "/system_id"},
]

# NS-014: smoke B-102 keeps the template's empty blueprint (`ehr_index == 2 and compo_index == 18` never occurs when
# the smoke run loads one EHR), while the server returns the tenant's five compositions.
_B102_FIXTURES = ("B/102_get_compositions_orderby_name.json", "B/102.tmp.json")
_B102_QUERY = "SELECT c FROM COMPOSITION c ORDER BY c/name/value ASC"
# The passing smoke test just before B-102 whose expected operand holds the same five compositions.
_B100_TEST = "B-100 Execute Ad-Hoc Query - Get Compositions From All EHRs"
_B100_FIXTURES = ("B/100_get_compositions_from_all_ehrs.json", "B/100.tmp.json")
_B100_QUERY = "SELECT c FROM COMPOSITION c"
_B102_NAMES = ["A_Minimal", "C_Minimal", "E_Minimal", "G_Minimal", "I_Minimal"]
_B102_COMPOSITION_KEYS = {
    "_type", "name", "archetype_node_id", "uid", "archetype_details", "language", "territory", "category",
    "context", "composer", "content",
}
_B102_OBJECT_KEYS = ("uid", "archetype_details", "language", "territory", "category", "context", "composer")
_DATE_TIME = re.compile(
    r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2},[0-9]+(?:Z|[+-][0-9]{2}:[0-9]{2})?"
)
# Counts are pinned to the reviewed seeds: equal sets alone would conceal a lost
# duplicate, or an entire EHR omitted on both sides by a broken seed.
_DUPLICATES = {
    "A/300": (1, {(1, 5): "NS-011", (2, 6): "NS-011", (2, 11): "NSV-001"}),
    **{f"D/{number}": (3, {(2, 10): "NSV-001"}) for number in range(300, 311, 2)},
}


def verified_difference(assertion) -> str | None:
    """Return only the exception ID proved by this assertion, never operand values."""
    check = assertion.parent
    operation = getattr(check, "parent", None)
    flow = _FLOWS.get(getattr(check, "name", None))
    if (
        assertion.name != "BuiltIn.Should Be Empty"
        or assertion.args != ("${diff}", f"msg={DIFF_MESSAGE}")
        or flow is None
        or getattr(operation, "name", None) != flow[0]
    ):
        return None
    comparator = only_keyword(check, "jsonlib.Compare Jsons Ignoring Properties")
    query = only_keyword(operation, _RESOURCE + "execute ad-hoc query")
    post = only_keyword(query, _RESOURCE + "POST /query/aql (REST)")
    actual_log = only_keyword(post, "REST.Output", ("response body",))
    expected_log = only_keyword(check, "REST.Output", ("${expected result}",))
    if (
        comparator is None or comparator.args != flow[1] or comparator.assign != ("&{diff}",)
        or expected_log is None or actual_log is None or actual_log.assign != ("${resp_body}",)
    ):
        return None
    # The expected operand must precede the comparator, which assigns the diff
    # immediately before the assertion. Do not borrow logs from another query.
    if (
        list(check.body)[-3:] != [expected_log, comparator, assertion]
        or list(post.body)[-2:] != [
            actual_log, only_keyword(post, "BuiltIn.Set Test Variable", ("${response body}", "${resp_body}")),
        ]
        or [child for child in operation.body if child.type == "KEYWORD"][-3:] != [
            query, only_keyword(operation, _RESOURCE + "check response: is positive"), check,
        ]
    ):
        return None
    actual, expected = read_result(actual_log), read_result(expected_log)
    if actual is None or expected is None:
        return None
    if flow[0] == _EMPTY_EXECUTE:
        return _match_unquoted_parameter(operation.args, check.args, actual, expected)
    if operation.args == _B102_FIXTURES:
        return _match_blueprint(operation, actual, expected)
    if not _is_operand(actual) or not _is_operand(expected):
        return None
    if actual["columns"] != expected["columns"] or actual["q"] != expected["q"] or len(operation.args) < 2:
        return None
    return _match_rows(*operation.args[:2], len(actual["columns"]), actual["rows"], expected["rows"])


def only_keyword(parent, name: str, args: tuple[str, ...] | None = None):
    matches = [
        child for child in getattr(parent, "body", ())
        if child.type == "KEYWORD" and child.name == name and (args is None or child.args == args)
    ]
    return matches[0] if len(matches) == 1 and matches[0].status == "PASS" else None


def keyword_shape(item, *expected: tuple[str, str]) -> bool:
    """`item`'s children are exactly the keywords `expected` (name, status), in order, and nothing else."""
    children = list(item.body)
    return (
        all(child.type == "KEYWORD" for child in children)
        and [(child.name, child.status) for child in children] == list(expected)
    )


def _unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("Duplicate JSON key")
    return result


def _non_json_constant(_):
    raise ValueError("Non-JSON constant")


def read_result(output) -> dict | None:
    """The one JSON result envelope a REST Output keyword logged, or None if it is not exactly one.

    Only the envelope is checked here (`q`, `columns`, `rows` and optional `meta`); the caller owns what the
    columns and rows must look like.
    """
    logs = [message.message for message in output.messages if message.level == "INFO"]
    # REST also logs its assigned variable (truncated), not a second operand.
    logs = [log for log in logs if not log.startswith("${resp_body} = ")]
    if len(logs) != 1:
        return None
    try:
        result = json.loads(logs[0], object_pairs_hook=_unique_object, parse_constant=_non_json_constant)
    except (ValueError, RecursionError):
        return None
    if (
        not isinstance(result, dict)
        or result.keys() not in ({"q", "columns", "rows"}, {"q", "columns", "rows", "meta"})
        or ("meta" in result and not isinstance(result["meta"], dict))
        or not isinstance(result["q"], str) or not result["q"]
        or not isinstance(result["columns"], list) or not isinstance(result["rows"], list)
    ):
        return None
    return result


def _is_operand(result: dict) -> bool:
    columns, rows = result["columns"], result["rows"]
    return not (
        not columns
        or any(not isinstance(c, dict) or c.keys() != {"name", "path"}
               or any(not isinstance(v, str) or not v for v in c.values()) for c in columns)
        or not rows
        or any(not isinstance(row, list) or len(row) != len(columns) for row in rows)
    )


def _match_unquoted_parameter(operation_args, check_args, actual: dict, expected: dict) -> str | None:
    """NS-013: the two operands differ only in the quoting of the `archetype_id` parameter in `q`."""
    if (
        operation_args != (_D311_FIXTURE,) or check_args != ("${aql_payload}",)
        or actual["q"] != _D311_ACTUAL_Q or expected["q"] != _D311_EXPECTED_Q
        or actual["columns"] != _D311_COLUMNS or expected["columns"] != _D311_COLUMNS
        or actual["rows"] != [] or expected["rows"] != []
    ):
        return None
    return "NS-013"


def _match_blueprint(operation, actual: dict, expected: dict) -> str | None:
    """NS-014: the expected empty blueprint meets the tenant's five whole compositions.

    The comparator already ignores `meta` and `columns[*].path`, so the column spelling is the only other
    difference tolerated, and exactly as recorded. The five rows must also equal, in every nested field, the
    expected operand of the smoke B-100 test that passed immediately before in the same suite; only row order
    is ignored, as that comparison ignores it for the independent source.
    """
    if (
        actual["q"] != _B102_QUERY or expected["q"] != _B102_QUERY
        or actual["columns"] != [{"name": "#0"}] or expected["columns"] != [{"name": "#0", "path": "/"}]
        or expected["rows"] != [] or len(actual["rows"]) != len(_B102_NAMES)
    ):
        return None
    for row, name in zip(actual["rows"], _B102_NAMES):
        if not isinstance(row, list) or len(row) != 1 or not _is_minimal_composition(row[0], name):
            return None
    source = _preceding_b100_rows(operation)
    return "NS-014" if source is not None and _canonical_rows(source) == _canonical_rows(actual["rows"]) else None


def _canonical_rows(rows: list) -> Counter:
    # Serialising keeps JSON types distinct (`1`, `1.0`, `true`) and ignores key order, not content.
    return Counter(json.dumps(row, sort_keys=True) for row in rows)


def _preceding_b100_rows(operation) -> list | None:
    """The five rows of the passing smoke B-100 expected operand that immediately precedes this B-102 test."""
    test = getattr(operation, "parent", None)
    suite = getattr(test, "parent", None)
    siblings = list(getattr(suite, "tests", ()))
    index = next((i for i, sibling in enumerate(siblings) if sibling is test), 0)
    if index == 0:
        return None
    previous = siblings[index - 1]
    body = list(previous.body)
    if (
        previous.name != _B100_TEST or previous.status != "PASS" or previous.setup or previous.teardown
        or len(body) != 1 or body[0].name != _EXECUTE or body[0].args != _B100_FIXTURES or body[0].status != "PASS"
    ):
        return None
    check = only_keyword(body[0], _CHECK)
    log = only_keyword(check, "REST.Output", ("${expected result}",))
    comparator = only_keyword(check, "jsonlib.Compare Jsons Ignoring Properties")
    if (
        check is None or log is None or comparator is None or comparator.args != _COMPARE_ARGS
        or only_keyword(check, "BuiltIn.Should Be Empty", ("${diff}", f"msg={DIFF_MESSAGE}")) is None
    ):
        return None
    result = read_result(log)
    if (
        result is None or result["q"] != _B100_QUERY or result["columns"] != [{"name": "#0", "path": "/"}]
        or len(result["rows"]) != len(_B102_NAMES)
    ):
        return None
    return result["rows"]


def _is_minimal_composition(cell, name: str) -> bool:
    return (
        isinstance(cell, dict) and cell.keys() == _B102_COMPOSITION_KEYS
        and cell["_type"] == "COMPOSITION"
        and cell["name"] == {"_type": "DV_TEXT", "value": name}
        and cell["archetype_node_id"] == "openEHR-EHR-COMPOSITION.minimal.v1"
        and all(isinstance(cell[key], dict) for key in _B102_OBJECT_KEYS)
        and isinstance(cell["content"], list)
    )


def _match_rows(query_fixture: str, fixture: str, width: int, actual: list, expected: list) -> str | None:
    if fixture == "expected_uid_replaced.json":
        if query_fixture == "actual_uid_replaced.json" and width == 3 and len(actual) == len(expected) == 1 and all(
            _only_fraction_separator(a, e) for a, e in zip(actual[0], expected[0])
        ):
            return "NCV-001"
        return None
    for number in range(500, 504):
        if fixture == f"D/{number}.tmp.json" and query_fixture == f"D/{number}_query.tmp.json" and width == 5:
            return _name_difference(actual, expected, typed=bool(number % 2))
    case = fixture.removesuffix(".tmp.json")
    if fixture != case and case in _DUPLICATES and query_fixture.startswith(case + "_"):
        expected_width, rules = _DUPLICATES[case]
        if width == expected_width and all(isinstance(cell, str) for row in actual + expected for cell in row):
            a, e = Counter(map(tuple, actual)), Counter(map(tuple, expected))
            if a.keys() == e.keys() and set(e.values()) == {1} and len(set(a.values())) == 1:
                return rules.get((len(e), next(iter(a.values()))))
    return None


def _only_fraction_separator(actual, expected) -> bool:
    if not isinstance(actual, str) or not _DATE_TIME.fullmatch(actual) or actual.replace(",", ".", 1) != expected:
        return False
    try:
        datetime.fromisoformat(expected)
    except ValueError:
        return False
    return True


def _name_difference(actual: list, expected: list, *, typed: bool) -> str | None:
    if len(actual) != len(expected) or len(expected) not in (1, 2):
        return None

    def cell(name: str):
        return {"_type": "DV_TEXT", "value": name} if typed else name

    # D-500 through D-503 project all primitives or all RM objects, respectively.
    if typed:
        types = ("OBJECT_VERSION_ID", "DV_TEXT", "DV_DATE_TIME", "DV_DATE_TIME", "DV_TEXT")
        if any(not isinstance(value, dict) or value.keys() != {"_type", "value"}
               or value["_type"] != rm_type or not isinstance(value["value"], str)
               for row in actual + expected for value, rm_type in zip(row, types)):
            return None
    elif any(not isinstance(value, str) for row in actual + expected for value in row):
        return None
    if not all(row[1] == cell("Minimal") for row in actual):
        return None
    documented = [("G_Minimal", "first value"), ("H_Minimal", "second value")][:len(expected)]
    if not all(sum(row[1] == cell(name) and row[4] == cell(value) for row in expected) == 1
               for name, value in documented):
        return None

    # Preserve every other cell and its JSON type. Compare row multisets so
    # order is immaterial but missing, duplicate or unrelated rows are not.
    def without_name(rows):
        return Counter(json.dumps(row[:1] + row[2:], sort_keys=True) for row in rows)

    if without_name(actual) == without_name(expected):
        return "NS-010" if len(expected) == 1 else "NSV-002"
    return None
