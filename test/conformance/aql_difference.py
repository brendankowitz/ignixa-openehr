"""Prove the reviewed AQL differences from the two JSON operands in Robot output.

Robot's assignment log can truncate the diff, and DeepDiff may ignore case, order,
metadata and some properties. Use the full REST Output messages instead; only
top-level query metadata (e.g. execution time) is outside the result comparison.
"""

import ast
import json
import re
from collections import Counter
from datetime import datetime

DIFF_MESSAGE = "DIFF DETECTED!"
DIFF_EXCEPTIONS = frozenset({
    "NS-011", "NSV-001", "NS-010", "NSV-002", "NCV-001", "NS-013", "NS-014",
    "NSV-007", "NSV-008", "NSV-009", "NSV-010", "NSV-011",
})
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

# NSV-007: the corrected loaded seed holds 22 whole compositions (the loaded B-100 expected operand lists them:
# two EHRs x ten minimal ones, A_Minimal to J_Minimal, plus the two `Test all types` ones); the blueprints of B/102
# and B/501 to B/503 omit the last two.
_MINIMAL_NODE = "openEHR-EHR-COMPOSITION.minimal.v1"
_ALL_TYPES_NODE = "openEHR-EHR-COMPOSITION.test_all_types.v1"
_ALL_TYPES_NAME = "Test all types"
_LOADED_NAMES = [f"{letter}_Minimal" for letter in "ABCDEFGHIJ"]
_WHOLE_ACTUAL = [{"name": "#0"}]
_WHOLE_EXPECTED = [{"name": "#0", "path": "/"}]
_B50_QUERY = "SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS "
_ALL_TYPES_CASES = {
    _B102_FIXTURES: (_B102_QUERY, 20),
    **{
        (f"B/{case}_get_compositions_by_contains_entry_of_type_from_all_ehrs.json", f"B/{case}.tmp.json"):
            (_B50_QUERY + entry_type, 4)
        for case, entry_type in ((501, "EVALUATION"), (502, "INSTRUCTION"), (503, "ACTION"))
    },
}

# NSV-008: the smoke tenant lists twelve whole compositions: two each of A, C, E, G and I_Minimal, then two
# `Test all types`, in name order.
_SMOKE_B102_NAMES = [name for name in _B102_NAMES for _ in range(2)] + [_ALL_TYPES_NAME] * 2

# NSV-009: B/803 submits the placeholder `$uid`; the passing B/802 operation of the same test inlines the UID.
_B802_FIXTURES = ("B/802_query.tmp.json", "B/802.tmp.json")
_B803_FIXTURES = ("B/803_query.tmp.json", "B/803.tmp.json")
_B802_QUERY = re.compile(
    r"SELECT c FROM COMPOSITION c WHERE c/uid/value='([0-9a-f-]{36}::[A-Za-z0-9._-]+::[0-9]+)'"
)
_B803_QUERY = "SELECT c FROM COMPOSITION c WHERE c/uid/value=$uid"

# NSV-010: C-100, C-101, C-102 and C-200 send the unfilled fixture literal and expect a note object, not a rowset.
_C_BASE = (
    "SELECT entry FROM EHR e [ehr_id/value='__MODIFY_EHR_ID_1__'] CONTAINS COMPOSITION c CONTAINS ENTRY entry"
)
_C_NOTE_1 = "FAILS ON EHRSCAPE"
_C_NOTE_2 = "THIS CASE NEEDS TO WAIT UNTIL DE OPENEHR SEC DEFINES WHAT TO DO WITH GENERIC ENTRY CLASS IN AQL"
_C_LIMIT_Q = _C_BASE + " LIMIT 5"
_C_ORDER_Q = _C_BASE + " ORDER BY entry/name/value ASC"
_UNFILLED_REQUESTS = {
    ("C/100_query.tmp.json", "C/100.tmp.json"): (_C_BASE, {"NOTE1": _C_NOTE_1, "NOTE2": _C_NOTE_2}),
    ("C/101_query.tmp.json", "C/101.tmp.json"): (
        _C_LIMIT_Q, {"q": _C_LIMIT_Q, "note1": _C_NOTE_1, "note2": _C_NOTE_2}),
    ("C/102_query.tmp.json", "C/102.tmp.json"): (_C_ORDER_Q, {"q": _C_ORDER_Q}),
    ("C/200_query.tmp.json", "C/200.tmp.json"): (
        _C_BASE.replace("COMPOSITION c CONTAINS", f"COMPOSITION c [{_MINIMAL_NODE}] CONTAINS"),
        {"note1": _C_NOTE_1, "note2": _C_NOTE_2},
    ),
}

# NSV-011: the server keeps one row per match (AQL 1.1 section 3.13.4.2) where the fixture lists each EHR once.
# The EHR identities come from the passing A-100 (and for D the A-101) tests; the multiplicities are pinned to the
# reviewed seed: 10 minimal compositions per EHR, but only 2 entries of the sought type.
_A100_TEST = "A-100 Execute Ad-Hoc Query - Get EHRs"
_A100_FIXTURES = ("A/100_get_ehrs.json", "A/100.tmp.json")
_A100_QUERY = "SELECT e/ehr_id/value FROM EHR e"
_A100_COLUMNS = [{"name": "#0", "path": "/ehr_id/value"}]
_A101_TEST = "A-101 Execute Ad-Hoc Query - Get EHRs"
_A101_FIXTURES = ("A/101_get_ehrs.json", "A/101.tmp.json")
_A101_QUERY = "SELECT e/ehr_id/value, e/time_created/value, e/system_id/value FROM EHR e"
_A101_COLUMNS = [
    {"name": "#0", "path": "/ehr_id/value"}, {"name": "#1", "path": "/time_created/value"},
    {"name": "#2", "path": "/system_id/value"},
]
_UID_COLUMNS = [{"name": "uid", "path": "/ehr_id/value"}]
_A_Q = "SELECT e/ehr_id/value as uid FROM EHR e CONTAINS COMPOSITION c "
_D_Q = "select e/ehr_id, e/time_created, e/system_id from EHR e CONTAINS COMPOSITION c "
_NODE_ARG = {"archetype_id": _MINIMAL_NODE}
_A_SUFFIX = "_get_ehrs_by_contains_composition"
_A_ENTRY = "[openEHR-EHR-COMPOSITION.minimal.v1] CONTAINS "
_A_NODES = (
    "OBSERVATION obs [openEHR-EHR-OBSERVATION.minimal.v1]", "EVALUATION eval [openEHR-EHR-EVALUATION.minimal.v1]",
    "INSTRUCTION inst [openEHR-EHR-INSTRUCTION.minimal.v1]", "ACTION action [openEHR-EHR-ACTION.minimal_2.v1]",
)
_D_SUFFIX = "_select_data_values_from_all_ehrs_contains_composition_with_archetype.json"


def _args(case: str, name: str) -> tuple[str, str]:
    return (f"{case}{name}", f"{case.split('_')[0]}.tmp.json")


# One entry per test: its operations in order, each (fixtures, sent query, sent query_parameters or None). All fail.
_MULTIPLICITY_TESTS = (
    (("ehr", 10), [
        (_args(f"A/40{n}", f"{_A_SUFFIX}_with_archetype.json"), _A_Q + q, None) for n, q in enumerate((
            "[openEHR-EHR-COMPOSITION.minimal.v1]",
            f"WHERE c/archetype_node_id='{_MINIMAL_NODE}'",
            f"WHERE c/archetype_node_id matches {{'{_MINIMAL_NODE}'}}",
        ))
    ]),
    (("ehr", 2), [
        (_args(f"A/50{n}", f"{_A_SUFFIX}_contains_entry_of_type.json"), _A_Q + _A_ENTRY + node.split()[0], None)
        for n, node in enumerate(_A_NODES)
    ]),
    (("ehr", 2), [
        (_args(f"A/60{n}", f"{_A_SUFFIX}_contains_entry_with_archetype.json"), _A_Q + _A_ENTRY + node, None)
        for n, node in enumerate(_A_NODES)
    ]),
    *(
        (("tuple", 10), [(_args(f"D/{n}", _D_SUFFIX), _D_Q + q, params)])
        for n, q, params in (
            (301, "[openEHR-EHR-COMPOSITION.minimal.v1]", None),
            (303, f"WHERE c/archetype_node_id='{_MINIMAL_NODE}'", None),
            (307, "[$archetype_id]", _NODE_ARG),
            (309, "WHERE c/archetype_node_id=$archetype_id", _NODE_ARG),
            (311, "WHERE c/archetype_node_id=$archetype_id", _NODE_ARG),
        )
    ),
)
# fixtures -> (kind, copies, query, query_parameters, the exact operations of its test)
_MULTIPLICITY = {
    args: (*shape, q, params, tuple((a, "FAIL") for a, _, _ in operations))
    for shape, operations in _MULTIPLICITY_TESTS for args, q, params in operations
}
# Loaded B-102, B-500 (OBSERVATION passes before EVALUATION fails), B-502 and B-503: the operations of each test.
_B500_FIXTURES = ("B/500_get_compositions_by_contains_entry_of_type_from_all_ehrs.json", "B/500.tmp.json")
_B501_FIXTURES, _B502_FIXTURES, _B503_FIXTURES = (
    (f"B/{case}_get_compositions_by_contains_entry_of_type_from_all_ehrs.json", f"B/{case}.tmp.json")
    for case in (501, 502, 503)
)
_ALL_TYPES_TESTS = {
    _B102_FIXTURES: ((_B102_FIXTURES, "FAIL"),),
    _B501_FIXTURES: ((_B500_FIXTURES, "PASS"), (_B501_FIXTURES, "FAIL")),
    _B502_FIXTURES: ((_B502_FIXTURES, "FAIL"),),
    _B503_FIXTURES: ((_B503_FIXTURES, "FAIL"),),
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
    if flow[0] == _EMPTY_EXECUTE:
        actual, expected = read_result(actual_log), read_result(expected_log)
        if actual is None or expected is None:
            return None
        return _match_unquoted_parameter(operation.args, check.args, actual, expected)
    if operation.args in _UNFILLED_REQUESTS:
        return _match_unfilled_request(operation, post, actual_log, expected_log)
    actual, expected = read_result(actual_log), read_result(expected_log)
    if actual is None or expected is None:
        return None
    if operation.args == _B102_FIXTURES:
        return _match_b102(operation, actual, expected)
    if operation.args == _B803_FIXTURES:
        return _match_uid_placeholder(operation, post, actual, expected)
    if operation.args in _ALL_TYPES_CASES:
        return _match_all_types(operation, actual, expected)
    if not _is_operand(actual) or not _is_operand(expected):
        return None
    if actual["columns"] != expected["columns"] or actual["q"] != expected["q"]:
        return None
    if operation.args in _MULTIPLICITY:
        return _match_multiplicity(operation, post, actual, expected)
    if len(operation.args) != 2:
        return None
    return _match_rows(*operation.args, len(actual["columns"]), actual["rows"], expected["rows"])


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


def _logged_json(output):
    """The one JSON value a REST Output keyword logged, or None if it logged anything else."""
    logs = [message.message for message in output.messages if message.level == "INFO"]
    # REST also logs its assigned variable (truncated), not a second operand.
    logs = [log for log in logs if not log.startswith("${resp_body} = ")]
    if len(logs) != 1:
        return None
    try:
        return json.loads(logs[0], object_pairs_hook=_unique_object, parse_constant=_non_json_constant)
    except (ValueError, RecursionError):
        return None


def read_result(output) -> dict | None:
    """The one JSON result envelope a REST Output keyword logged, or None if it is not exactly one.

    Only the envelope is checked here (`q`, `columns`, `rows` and optional `meta`); the caller owns what the
    columns and rows must look like.
    """
    result = _logged_json(output)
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


def _match_b102(operation, actual: dict, expected: dict) -> str | None:
    """B/102: an empty expected blueprint is NS-014 (five rows) or NSV-008 (twelve); a full one is NSV-007."""
    if expected["rows"]:
        return _match_all_types(operation, actual, expected)
    return {5: _match_blueprint, 12: _match_twelve}.get(len(actual["rows"]), lambda *_: None)(
        operation, actual, expected,
    )


def _match_blueprint(operation, actual: dict, expected: dict) -> str | None:
    """NS-014: the expected empty blueprint meets the tenant's five whole compositions.

    The comparator already ignores `meta` and `columns[*].path`, so the column spelling is the only other
    difference tolerated, and exactly as recorded. The five rows must also equal, in every nested field, the
    expected operand of the smoke B-100 test that passed immediately before in the same suite; only row order
    is ignored, as that comparison ignores it for the independent source.
    """
    if (
        actual["q"] != _B102_QUERY or expected["q"] != _B102_QUERY
        or actual["columns"] != _WHOLE_ACTUAL or expected["columns"] != _WHOLE_EXPECTED
        or expected["rows"] != [] or len(actual["rows"]) != len(_B102_NAMES)
    ):
        return None
    for row, name in zip(actual["rows"], _B102_NAMES):
        if not isinstance(row, list) or len(row) != 1 or not _is_minimal_composition(row[0], name):
            return None
    source = _b100_rows(operation, adjacent=True)
    return "NS-014" if source is not None and _canonical_rows(source) == _canonical_rows(actual["rows"]) else None


def _match_twelve(operation, actual: dict, expected: dict) -> str | None:
    """NSV-008: as NS-014, but the smoke tenant holds twelve compositions, the last two `Test all types`.

    The twelve rows must equal in every nested field the expected operand of the smoke B-100 test that passed
    immediately before in the same suite (row order aside, as that comparison ignores it).
    """
    if (
        actual["q"] != _B102_QUERY or expected["q"] != _B102_QUERY
        or actual["columns"] != _WHOLE_ACTUAL or expected["columns"] != _WHOLE_EXPECTED
        or expected["rows"] != [] or [_row_name(row) for row in actual["rows"]] != _SMOKE_B102_NAMES
    ):
        return None
    if not all(_is_minimal_composition(row[0], name) for row, name in zip(actual["rows"], _SMOKE_B102_NAMES[:-2])):
        return None
    if not all(_is_all_types_composition(row[0]) for row in actual["rows"][-2:]):
        return None
    source = _b100_rows(operation, adjacent=True)
    return "NSV-008" if source is not None and _canonical_rows(source) == _canonical_rows(actual["rows"]) else None


def _row_name(row) -> str | None:
    """The composition name of a one-cell whole-composition row, or None if it is not one."""
    if not isinstance(row, list) or len(row) != 1 or not isinstance(row[0], dict):
        return None
    name = row[0].get("name")
    return name["value"] if isinstance(name, dict) and isinstance(name.get("value"), str) else None


def _is_all_types_composition(cell) -> bool:
    return (
        isinstance(cell, dict) and cell.get("_type") == "COMPOSITION"
        and cell.get("archetype_node_id") == _ALL_TYPES_NODE
        and cell.get("name") == {"_type": "DV_TEXT", "value": _ALL_TYPES_NAME}
    )


def _match_all_types(operation, actual: dict, expected: dict) -> str | None:
    """NSV-007: the server also returns the two `Test all types` compositions the expected blueprint omits.

    The 22 seed compositions are the expected operand of the loaded B-100 test (a passing, independent source):
    exactly ten minimal ones per EHR and two `Test all types`. The expected rows must be rows of the minimal ones
    (all of them for B/102) and the actual rows exactly those plus the two `Test all types`, equal in every nested
    field; B/102 must also come back in name order. Only row order is otherwise ignored.
    """
    query, count = _ALL_TYPES_CASES[operation.args]
    if (
        not _runs_exactly(operation, _ALL_TYPES_TESTS[operation.args])
        or actual["q"] != query or expected["q"] != query
        or actual["columns"] != _WHOLE_ACTUAL or expected["columns"] != _WHOLE_EXPECTED
        or len(expected["rows"]) != count
    ):
        return None
    seed = _b100_rows(operation, adjacent=False)
    partition = None if seed is None else _partition_seed(seed)
    if partition is None:
        return None
    minimal, all_types = map(_canonical_rows, partition)
    wanted = _canonical_rows(expected["rows"])
    if (
        wanted - minimal or _canonical_rows(actual["rows"]) != wanted + all_types
        or (operation.args == _B102_FIXTURES and wanted != minimal)
    ):
        return None
    if operation.args == _B102_FIXTURES and [_row_name(row) for row in actual["rows"]] != [
        name for name in _LOADED_NAMES for _ in range(2)
    ] + [_ALL_TYPES_NAME] * 2:
        return None
    return "NSV-007"


def _partition_seed(rows: list) -> tuple[list, list] | None:
    """Split the loaded B-100 rows into the twenty minimal and the two `Test all types` compositions."""
    minimal = [row for row in rows if _row_name(row) not in (None, _ALL_TYPES_NAME)]
    all_types = [row for row in rows if _row_name(row) == _ALL_TYPES_NAME]
    if (
        len(minimal) + len(all_types) != len(rows) or len(all_types) != 2 or len(minimal) != 20
        or Counter(_row_name(row) for row in minimal) != Counter({name: 2 for name in _LOADED_NAMES})
        or not all(_is_minimal_composition(row[0], _row_name(row)) for row in minimal)
        or not all(_is_all_types_composition(row[0]) for row in all_types)
        or len(_canonical_rows(rows)) != len(rows)
    ):
        return None
    return minimal, all_types


def _match_uid_placeholder(operation, post, actual: dict, expected: dict) -> str | None:
    """NSV-009: B/803 submits `$uid` where its expected request has the UID inlined; the full row is the same.

    The test's first operation (B/802) passed with the inlined query, so its expected operand names the UID and
    holds the one composition, which the actual and expected rows of B/803 must equal in every nested field. The
    request B/803 sent carries that same UID as `query_parameters.uid`, so only the query's text differs.
    """
    if not _runs_exactly(operation, ((_B802_FIXTURES, "PASS"), (_B803_FIXTURES, "FAIL"))):
        return None
    first = _operation_expected(list(operation.parent.body)[0])
    match = None if first is None else _B802_QUERY.fullmatch(first["q"])
    if (
        match is None or first["columns"] != _WHOLE_EXPECTED
        or actual["q"] != _B803_QUERY or expected["q"] != first["q"]
        or actual["columns"] != _WHOLE_ACTUAL or expected["columns"] != _WHOLE_EXPECTED
        or len(first["rows"]) != 1
        or _canonical_rows(actual["rows"]) != _canonical_rows(first["rows"])
        or _canonical_rows(expected["rows"]) != _canonical_rows(first["rows"])
        or not _sent(post, _B803_QUERY, {"uid": match.group(1)})
    ):
        return None
    row = first["rows"][0]
    uid = row[0].get("uid") if isinstance(row, list) and len(row) == 1 and isinstance(row[0], dict) else None
    ok = isinstance(uid, dict) and uid.get("value") == match.group(1) and row[0].get("_type") == "COMPOSITION"
    return "NSV-009" if ok else None


def _match_unfilled_request(operation, post, actual_log, expected_log) -> str | None:
    """NSV-010: the request still holds the fixture literal `__MODIFY_EHR_ID_1__`, which matches nothing.

    The request sent and the query echoed are both exactly that literal query. The server answers 200 with no
    rows, while the expected file is only a note object, not a rowset; it must be exactly the recorded one, with
    no extra or missing field.
    """
    query, note = _UNFILLED_REQUESTS[operation.args]
    ok = ("response status", "200")
    positive = only_keyword(operation, _RESOURCE + "check response: is positive")
    if (
        not _runs_exactly(operation, ((operation.args, "FAIL"),)) or not _sent(post, query)
        or only_keyword(post, "REST.Integer", ok) is None or positive is None
        or only_keyword(positive, "REST.Integer", ok) is None
    ):
        return None
    actual, expected = _logged_json(actual_log), _logged_json(expected_log)
    if (
        not isinstance(actual, dict) or actual.keys() not in ({"q", "columns", "rows"}, {"q", "columns", "rows", "meta"})
        or ("meta" in actual and not isinstance(actual["meta"], dict))
        or actual["q"] != query or actual["columns"] != _WHOLE_ACTUAL or actual["rows"] != []
        or expected != note
    ):
        return None
    return "NSV-010"


def _match_multiplicity(operation, post, actual: dict, expected: dict) -> str | None:
    """NSV-011: each EHR identity occurs the recorded number of times in the actual rows and once in the expected.

    The test must hold exactly the recorded operations, each once, and this one must send and echo exactly its
    recorded query (and parameters). The identities, and for D their time created and system, are the expected
    rows of the passing A-100 and A-101 tests of the same suite. Row order is ignored; a different count,
    identity, column or query is not.
    """
    kind, copies, query, params, group = _MULTIPLICITY[operation.args]
    if (
        not _runs_exactly(operation, group) or actual["q"] != query or not _sent(post, query, params)
        or actual["columns"] != (_UID_COLUMNS if kind == "ehr" else _D311_COLUMNS)
    ):
        return None
    ehrs = _sibling_rows(operation, _A100_TEST, _A100_FIXTURES, _A100_QUERY, _A100_COLUMNS)
    if ehrs is None or len(ehrs) != 2 or any(len(row) != 1 or not isinstance(row[0], str) for row in ehrs):
        return None
    if kind == "ehr":
        unit = ehrs
    else:
        details = _sibling_rows(operation, _A101_TEST, _A101_FIXTURES, _A101_QUERY, _A101_COLUMNS)
        if (
            details is None or len(details) != 2 or any(len(row) != 3 or not all(isinstance(c, str) for c in row)
                                                        for row in details)
            or Counter(row[0] for row in details) != Counter(row[0] for row in ehrs)
        ):
            return None
        unit = [
            [{"_type": "HIER_OBJECT_ID", "value": ehr}, {"_type": "DV_DATE_TIME", "value": created},
             {"_type": "HIER_OBJECT_ID", "value": system}]
            for ehr, created, system in details
        ]
    if len({row[0] if kind == "ehr" else row[0]["value"] for row in unit}) != 2:
        return None
    once, many = _canonical_rows(unit), Counter({key: copies for key in _canonical_rows(unit)})
    if _canonical_rows(expected["rows"]) != once or _canonical_rows(actual["rows"]) != many:
        return None
    return "NSV-011"


def _runs_exactly(operation, expected: tuple) -> bool:
    """`operation`'s test holds exactly the `expected` executions (fixtures, status), in order, and nothing else.

    A grouped test then cannot hide an omitted operation behind a repeated one.
    """
    body = list(operation.parent.body)
    return (
        any(child is operation for child in body)
        and all(child.type == "KEYWORD" and child.name == _EXECUTE for child in body)
        and [(child.args, child.status) for child in body] == list(expected)
    )


def _sent(post, query: str, parameters: dict | None = None) -> bool:
    """The request the POST sent was exactly `query` (with `query_parameters` if given), as logged on the wire."""
    expected = {"q": query} if parameters is None else {"q": query, "query_parameters": parameters}
    return _sent_request(post) == expected


def _sent_request(post) -> dict | None:
    """The JSON body that `post`'s one REST.POST wrote to the wire, or None unless it logged exactly one.

    RESTinstance logs the request line and headers, then the body, as two Python bytes literals; the body must be
    as long as the Content-Length the headers declare.
    """
    rest = only_keyword(post, "REST.POST", ("/query/aql", "${payload}", "headers=${headers}"))
    sent = [] if rest is None else [
        m.message for m in rest.messages if m.level == "INFO" and m.message.startswith("send: ")
    ]
    lines = sent[0].split("\n") if len(sent) == 1 else []
    sends = [line[len("send: "):] for line in lines if line.startswith("send: ")]
    if len(sends) != 2:
        return None
    try:
        headers, body = (ast.literal_eval(literal) for literal in sends)
        if not isinstance(headers, bytes) or not isinstance(body, bytes):
            return None
        declared = re.search(rb"\r\nContent-Length: ([0-9]+)\r\n", headers)
        value = json.loads(body, object_pairs_hook=_unique_object, parse_constant=_non_json_constant)
    except (ValueError, SyntaxError, MemoryError, RecursionError):
        return None
    return value if isinstance(value, dict) and declared and int(declared.group(1)) == len(body) else None


def _canonical_rows(rows: list) -> Counter:
    # Serialising keeps JSON types distinct (`1`, `1.0`, `true`) and ignores key order, not content.
    return Counter(json.dumps(row, sort_keys=True) for row in rows)


def _b100_rows(operation, *, adjacent: bool) -> list | None:
    """The rows of the passing B-100 expected operand: the one immediately before this test, or the unique one."""
    result = _sibling_result(operation, _B100_TEST, _B100_FIXTURES, adjacent=adjacent)
    if result is None or result["q"] != _B100_QUERY or result["columns"] != _WHOLE_EXPECTED:
        return None
    return result["rows"]


def _sibling_rows(operation, name: str, fixtures, query: str, columns: list) -> list | None:
    """Rows of the expected operand of the unique passing test `name` of this suite, if its query and columns are."""
    result = _sibling_result(operation, name, fixtures, adjacent=False)
    return result["rows"] if result is not None and result["q"] == query and result["columns"] == columns else None


def _sibling_result(operation, name: str, fixtures, *, adjacent: bool) -> dict | None:
    """The expected operand of the passing, single-operation test `name`, unique in this suite.

    With `adjacent` it must also be the test that runs immediately before the one holding `operation`.
    """
    test = getattr(operation, "parent", None)
    tests = list(getattr(getattr(test, "parent", None), "tests", ()))
    named = [candidate for candidate in tests if candidate.name == name]
    if len(named) != 1:
        return None
    if adjacent:
        position = next((i for i, candidate in enumerate(tests) if candidate is test), 0)
        if position == 0 or tests[position - 1] is not named[0]:
            return None
    previous = named[0]
    body = list(previous.body)
    if (
        previous.status != "PASS" or previous.setup or previous.teardown
        or len(body) != 1 or body[0].name != _EXECUTE or body[0].args != fixtures or body[0].status != "PASS"
    ):
        return None
    return _operation_expected(body[0])


def _operation_expected(execute) -> dict | None:
    """The expected operand of a passing `execute ad-hoc query and check result (loaded DB)` call."""
    if execute.status != "PASS":
        return None
    check = only_keyword(execute, _CHECK)
    log = only_keyword(check, "REST.Output", ("${expected result}",))
    comparator = only_keyword(check, "jsonlib.Compare Jsons Ignoring Properties")
    if (
        check is None or log is None or comparator is None or comparator.args != _COMPARE_ARGS
        or only_keyword(check, "BuiltIn.Should Be Empty", ("${diff}", f"msg={DIFF_MESSAGE}")) is None
    ):
        return None
    return read_result(log)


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
