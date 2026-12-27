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
DIFF_EXCEPTIONS = frozenset({"NS-011", "NSV-001", "NS-010", "NSV-002", "NCV-001"})
_RESOURCE = "aql_query_keywords."
_CHECK = _RESOURCE + "check response (LOADED DB): returns correct content"
_EXECUTE = _RESOURCE + "execute ad-hoc query and check result (loaded DB)"
_COMPARE_ARGS = (
    "${response body}", "${expected result}", "report_repetition=${TRUE}",
    "ignore_string_case=${TRUE}", "ignore_order=${ignore_order}",
)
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
    if (
        assertion.name != "BuiltIn.Should Be Empty"
        or assertion.args != ("${diff}", f"msg={DIFF_MESSAGE}")
        or getattr(check, "name", None) != _CHECK
        or getattr(operation, "name", None) != _EXECUTE
    ):
        return None
    comparator = _only_keyword(check, "jsonlib.Compare Jsons Ignoring Properties")
    query = _only_keyword(operation, _RESOURCE + "execute ad-hoc query")
    post = _only_keyword(query, _RESOURCE + "POST /query/aql (REST)")
    actual_log = _only_keyword(post, "REST.Output", ("response body",))
    expected_log = _only_keyword(check, "REST.Output", ("${expected result}",))
    if (
        comparator is None or comparator.args != _COMPARE_ARGS or comparator.assign != ("&{diff}",)
        or expected_log is None or actual_log is None or actual_log.assign != ("${resp_body}",)
    ):
        return None
    # The expected operand must precede the comparator, which assigns the diff
    # immediately before the assertion. Do not borrow logs from another query.
    if (
        list(check.body)[-3:] != [expected_log, comparator, assertion]
        or list(post.body)[-2:] != [
            actual_log, _only_keyword(post, "BuiltIn.Set Test Variable", ("${response body}", "${resp_body}")),
        ]
        or [child for child in operation.body if child.type == "KEYWORD"][-3:] != [
            query, _only_keyword(operation, _RESOURCE + "check response: is positive"), check,
        ]
    ):
        return None
    actual, expected = _read_operand(actual_log), _read_operand(expected_log)
    if actual is None or expected is None:
        return None
    if actual["columns"] != expected["columns"] or actual["q"] != expected["q"] or len(operation.args) < 2:
        return None
    return _match_rows(*operation.args[:2], len(actual["columns"]), actual["rows"], expected["rows"])


def _only_keyword(parent, name: str, args: tuple[str, ...] | None = None):
    matches = [
        child for child in getattr(parent, "body", ())
        if child.type == "KEYWORD" and child.name == name and (args is None or child.args == args)
    ]
    return matches[0] if len(matches) == 1 and matches[0].status == "PASS" else None


def _unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("Duplicate JSON key")
    return result


def _non_json_constant(_):
    raise ValueError("Non-JSON constant")


def _read_operand(output) -> dict | None:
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
    ):
        return None
    columns, rows = result["columns"], result["rows"]
    if (
        not isinstance(columns, list) or not columns
        or any(not isinstance(c, dict) or c.keys() != {"name", "path"}
               or any(not isinstance(v, str) or not v for v in c.values()) for c in columns)
        or not isinstance(rows, list) or not rows
        or any(not isinstance(row, list) or len(row) != len(columns) for row in rows)
    ):
        return None
    return result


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
