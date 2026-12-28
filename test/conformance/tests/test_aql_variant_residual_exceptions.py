"""NSV-007 to NSV-011: Robot keyword structure replayed from the archived corrected-STANDARD variant run.

Each positive rebuilds the structure Robot recorded for one failing test, with synthetic rows. Each mutation changes
one fact the exception's proof depends on and must leave the failure unexplained. Operand values (the private
sentinel and the UID below) never reach a published report.
"""

import json
from copy import deepcopy
from dataclasses import replace
from pathlib import Path
from types import SimpleNamespace
from xml.etree import ElementTree as ET

import pytest

from aql_difference import DIFF_EXCEPTIONS
from named_exceptions import load_named_exceptions
from report import assemble_report, render_markdown, serialise_json
from report_helpers import report_input
from test_aql_difference_evidence import _keyword, _output
from test_aql_empty_result_exceptions import (
    _COMPARE_ARGS, _EMPTY_EXECUTE, _LOADED_CHECK, _LOADED_EXECUTE, _PRIVATE, _RESOURCE, _SMOKE_FILE, _assign,
    _composition, _extra_failure, _is_positive, _message, _post, _write,
)

_CONFORMANCE = Path(__file__).resolve().parent.parent
_VARIANT_REGISTRY = _CONFORMANCE / "conformance-supplementary-standard-variant-exceptions.json"
_OFFICIAL_REGISTRY = _CONFORMANCE / "standard-exceptions.json"
_LOADED_FILE = "I_QUERY_SERVICE/execute_ad_hoc_query/I_QUERY_SERVICE.execute_ad_hoc_query-loaded_db.robot"

_MINIMAL = "openEHR-EHR-COMPOSITION.minimal.v1"
_ALL_TYPES = "openEHR-EHR-COMPOSITION.test_all_types.v1"
_NAMES = [f"{letter}_Minimal" for letter in "ABCDEFGHIJ"]
_SMOKE_NAMES = [f"{letter}_Minimal" for letter in "ACEGI"]
_WHOLE_ACTUAL = [{"name": "#0"}]
_WHOLE_EXPECTED = [{"name": "#0", "path": "/"}]
_B100_QUERY = "SELECT c FROM COMPOSITION c"
_B100_ARGS = ("B/100_get_compositions_from_all_ehrs.json", "B/100.tmp.json")
_B100_LOADED = "B-100 Execute Ad-Hoc Query - Get Compositions From All EHRs"
_B102_ARGS = ("B/102_get_compositions_orderby_name.json", "B/102.tmp.json")
_B102_QUERY = "SELECT c FROM COMPOSITION c ORDER BY c/name/value ASC"
_B102_TEST = "B-102 Execute Ad-Hoc Query - Get Compositions (ordered by: name)"

_A100_TEST = "A-100 Execute Ad-Hoc Query - Get EHRs"
_A101_TEST = "A-101 Execute Ad-Hoc Query - Get EHRs"
_A100_COLUMNS = [{"name": "#0", "path": "/ehr_id/value"}]
_A101_COLUMNS = [
    {"name": "#0", "path": "/ehr_id/value"}, {"name": "#1", "path": "/time_created/value"},
    {"name": "#2", "path": "/system_id/value"},
]
_UID_COLUMNS = [{"name": "uid", "path": "/ehr_id/value"}]
_D_COLUMNS = [
    {"name": "#0", "path": "/ehr_id"}, {"name": "#1", "path": "/time_created"}, {"name": "#2", "path": "/system_id"},
]
_EHRS = [f"{_PRIVATE}-ehr-1", f"{_PRIVATE}-ehr-2"]
_TIMES = ["2026-12-27T19:56:21.965+00:00", "2026-12-27T19:56:47.117+00:00"]
_SYSTEM = "ignixa-openehr-cnf"
_UID = "1767dd54-a59c-400c-8f1e-bde0d052134a::ignixa-openehr-cnf::1"


def _variant(exception_id, test_id=None):
    [entry] = [e for e in load_named_exceptions(_VARIANT_REGISTRY) if e.id == exception_id]
    if test_id is None:
        return entry
    return replace(entry, tests=(test_id,), signatures={test_id: entry.signatures[test_id]})


def _report(tests, *exceptions):
    return assemble_report(report_input(suites=[("I_QUERY_SERVICE", "Query", tests)]), list(exceptions))


def _only(report):
    *_, result = report["suites"][0]["tests"]
    return result


def _assert_private_not_published(report):
    for text in (serialise_json(report), render_markdown(report)):
        assert _PRIVATE not in text and _UID not in text


# ---- Scenario model: the failing test's operations plus the passing tests the proof binds to ------------------

def _envelope(q, columns, rows, *, expected):
    return {
        "meta": {"_type": "RESULTSET" if expected else "RESULT_SET"}, "q": q, "columns": deepcopy(columns),
        "rows": deepcopy(rows),
    }


def _op(args, actual, expected, *, fail=True, request=None, wire=None):
    """One recorded execution. `request` is the JSON body the POST sent (default: just the query, as first built);
    `wire` names a defect in how the request was logged (see `_log_request`)."""
    request = {"q": actual["q"]} if request is None else request
    return SimpleNamespace(
        args=args, actual=actual, expected=expected, fail=fail, request=deepcopy(request), wire=wire,
    )


def _sib(name, args, q, columns, rows, mode=None):
    return SimpleNamespace(name=name, args=args, q=q, columns=columns, rows=rows, mode=mode)


class _Scenario:
    def __init__(self, file, test, ops, sibs=(), between=False, **extra):
        self.file, self.test, self.ops, self.sibs, self.between = file, test, list(ops), list(sibs), between
        self.__dict__.update(extra)

    @property
    def target(self):
        return [op for op in self.ops if op.fail][-1]

    @property
    def actual(self):
        return self.target.actual

    @property
    def expected(self):
        return self.target.expected

    @property
    def id(self):
        return f"{self.file}::{self.test}"


def _log_request(rest, request, wire):
    """The INFO message RESTinstance logs under REST.POST: request line and headers, the body, then the reply.

    `wire` selects a defect: no message, the message twice, a wrong Content-Length, a non-JSON or non-object body,
    a body without its own `send:` line, or the wrong log level.
    """
    if wire == "missing":
        return
    body = {"text": b"{not json", "array": b"[]"}.get(wire) or json.dumps(request).encode()
    length = len(body) + (1 if wire == "length" else 0)
    head = f"POST /tenant/query/aql HTTP/1.1\r\nHost: server\r\nContent-Length: {length}\r\n\r\n".encode()
    lines = [f"send: {head!r}"] if wire == "headers-only" else [f"send: {head!r}", f"send: {body!r}"]
    text = "\n".join([*lines, "reply: 'HTTP/1.1 200 OK\\r\\n'"])
    for _ in range(2 if wire == "duplicate" else 1):
        _message(rest, "WARN" if wire == "warn" else "INFO", text)


def _operation(test, args, actual, expected, *, fail=True, request=None, wire=None):
    """The Robot tree of one `execute ad-hoc query and check result (loaded DB)` call."""
    status = "FAIL" if fail else "PASS"
    iteration = _keyword(test, _RESOURCE, _LOADED_EXECUTE, args, status)
    query = _keyword(iteration, _RESOURCE, "execute ad-hoc query", ("${aql_payload}",))
    post, log, _ = _post(query, actual)
    _log_request(post.find("kw[@name='POST']"), {"q": actual["q"]} if request is None else request, wire)
    _is_positive(iteration)
    check = _keyword(iteration, _RESOURCE, _LOADED_CHECK, ("${expected}", "${ignore_order}"), status)
    expected_log = _output(check, "${expected result}", expected)
    comparator = _keyword(check, "jsonlib", "Compare Jsons Ignoring Properties", _COMPARE_ARGS)
    _assign(comparator, "&{diff}")
    assertion = _keyword(check, "BuiltIn", "Should Be Empty", ("${diff}", "msg=DIFF DETECTED!"), status)
    if fail:
        _message(assertion, "FAIL", "DIFF DETECTED!")
    return SimpleNamespace(
        iteration=iteration, post=post, log=log, check=check, expected_log=expected_log, comparator=comparator,
    )


def _sibling(suite, sib):
    """A passing predecessor: its expected operand is the independent source, the server's the actual one."""
    failed = sib.mode == "failed"
    node = ET.SubElement(suite, "test", name="Renamed" if sib.mode == "renamed" else sib.name)
    args = (sib.args[0], "X/000.tmp.json") if sib.mode == "other-args" else sib.args
    actual_columns = _WHOLE_ACTUAL if sib.columns == _WHOLE_EXPECTED else sib.columns
    operation = _operation(
        node, args, _envelope(sib.q, actual_columns, sib.rows, expected=False),
        _envelope(sib.q, sib.columns, sib.rows, expected=True), fail=failed,
    )
    if sib.mode == "no-expected-log":
        operation.check.remove(operation.expected_log)
    elif sib.mode == "unparseable":
        operation.expected_log.find("msg").text = '{"rows": [' + _PRIVATE
    elif sib.mode == "comparator-args":
        operation.comparator.remove(operation.comparator.findall("arg")[-1])
    elif sib.mode == "extra-keyword":
        _keyword(node, "BuiltIn", "Log", ("done",))
    elif sib.mode == "extra-operation":
        _operation(node, args, _envelope(sib.q, actual_columns, sib.rows, expected=False),
                   _envelope(sib.q, sib.columns, sib.rows, expected=True), fail=False)
    elif sib.mode == "setup":
        setup = _keyword(node, "BuiltIn", "Log", ("setup",))
        setup.set("type", "setup")
        node.remove(setup)
        node.insert(0, setup)
    ET.SubElement(node, "status", status="FAIL" if failed else "PASS")


_XML = {
    "unparseable": lambda test, op, actual: setattr(op.log.find("msg"), "text", '{"rows": [' + _PRIVATE),
    "ambiguous-json": lambda test, op, actual: setattr(
        op.log.find("msg"), "text", '{"rows": [], ' + json.dumps(actual)[1:]),
    "missing-evidence": lambda test, op, actual: op.post.remove(op.log),
    "extra-failure": lambda test, op, actual: _extra_failure(test),
    "ignored-property": lambda test, op, actual: (
        setattr(op.comparator.find("arg"), "text", "${response body}"),
        setattr(ET.SubElement(op.comparator, "arg"), "text", "path=${FALSE}")),
    "empty-flow": lambda test, op, actual: op.iteration.set("name", _EMPTY_EXECUTE),
    "not-positive": lambda test, op, actual: op.iteration.find(
        "kw[@name='check response: is positive']/status").set("status", "FAIL"),
    "unbound-diff": lambda test, op, actual: op.comparator.remove(op.comparator.find("var")),
    "post-integer-other": lambda test, op, actual: op.post.find("kw[@name='Integer']").findall("arg")[1].__setattr__(
        "text", "201"),
    "post-integer-failed": lambda test, op, actual: op.post.find("kw[@name='Integer']/status").set("status", "FAIL"),
    "positive-integer-failed": lambda test, op, actual: op.iteration.find(
        "kw[@name='check response: is positive']/kw[@name='Integer']/status").set("status", "FAIL"),
    "positive-integer-other": lambda test, op, actual: op.iteration.find(
        "kw[@name='check response: is positive']/kw[@name='Integer']").findall("arg")[1].__setattr__("text", "201"),
    "positive-integer-missing": lambda test, op, actual: op.iteration.find(
        "kw[@name='check response: is positive']").remove(
        op.iteration.find("kw[@name='check response: is positive']/kw[@name='Integer']")),
}
_GENERIC = [
    "unparseable", "ambiguous-json", "missing-evidence", "extra-failure", "ignored-property", "empty-flow",
    "not-positive", "unbound-diff",
]


def _tests(tmp_path, sc, xml=None):
    def before(suite):
        for sib in sc.sibs:
            if sib.mode != "missing":
                _sibling(suite, sib)
        if sc.between:
            between = ET.SubElement(suite, "test", name="Another test")
            ET.SubElement(between, "status", status="PASS")

    def build(test):
        built = [
            _operation(test, o.args, o.actual, o.expected, fail=o.fail, request=o.request, wire=o.wire)
            for o in sc.ops
        ]
        if xml == "op-dropped":
            test.remove(built[-1].iteration)
        elif xml is not None:
            _XML[xml](test, [b for b, o in zip(built, sc.ops) if o.fail][-1], sc.actual)

    return _write(tmp_path, sc.file, sc.test, "DIFF DETECTED!", build, before)


def _verdict(tmp_path, sc, exception_id, mutation, *, waived, xml_names=()):
    tests = _tests(tmp_path, sc, mutation if mutation in (*xml_names, *_XML, "op-dropped") else None)
    report = _report(tests, _variant(exception_id, tests[-1].id))
    result = _only(report)
    assert result["outcome"] == ("named-exception" if waived else "fail"), mutation
    assert result["exceptionId"] == (exception_id if waived else None), mutation
    _assert_private_not_published(report)


def _apply(sc, mutation, mutations):
    if mutation in mutations:
        mutations[mutation](sc)


# ---- What the POST actually sent: pinned apart from the query the server echoes back -----------------------------

_OTHER_UID = "11111111-2222-4333-8444-555555555555::ignixa-openehr-cnf::1"


def _wire_mutations():
    """Defects in the logged request. Each takes the operation whose request it changes."""
    mutations = {
        "wire-q-differs": lambda op: op.request.update(q=op.request["q"] + " "),
        "wire-q-empty": lambda op: op.request.update(q=""),
        "wire-extra-field": lambda op: op.request.update(surprise=1),
        "wire-parameters-differ": lambda op: op.request.update(query_parameters={"other": "x"}),
        "wire-parameters-empty": lambda op: op.request.update(query_parameters={}),
        "wire-parameters-null": lambda op: op.request.update(query_parameters=None),
        "wire-parameter-value": lambda op: op.request.update(
            query_parameters={next(iter(op.request.get("query_parameters") or {"p": 0})): _OTHER_UID}),
        "wire-parameter-extra": lambda op: op.request.update(
            query_parameters={**(op.request.get("query_parameters") or {}), "extra": "x"}),
        "wire-parameters-toggled": lambda op: (
            op.request.pop("query_parameters") if "query_parameters" in op.request
            else op.request.update(query_parameters={"archetype_id": _MINIMAL})),
        "wire-q-gone": lambda op: op.request.pop("q"),
    }
    for mode in ("missing", "duplicate", "length", "text", "array", "headers-only", "warn"):
        mutations[f"wire-{mode}"] = lambda op, mode=mode: setattr(op, "wire", mode)
    return mutations


def _on_op(sc, mutation, index=-1):
    _wire_mutations()[mutation](sc.ops[index])


# ---- Rows ---------------------------------------------------------------------------------------------------

def _comp(name, node_id, uid):
    composition = _composition(name)
    composition["archetype_node_id"] = node_id
    composition["uid"] = {"_type": "OBJECT_VERSION_ID", "value": uid}
    return composition


def _seed(names=_NAMES):
    """Per EHR one composition for each name, plus one `Test all types`: the tenant's whole-composition listing."""
    minimal = [[_comp(name, _MINIMAL, f"{_PRIVATE}-{ehr}-{name}")] for ehr in (1, 2) for name in names]
    return minimal + [[_comp("Test all types", _ALL_TYPES, f"{_PRIVATE}-{ehr}-all")] for ehr in (1, 2)]


def _is_all_types(row):
    return row[0]["archetype_node_id"] == _ALL_TYPES


def _by_name(rows):
    return sorted(rows, key=lambda row: row[0]["name"]["value"])


def _nested(row):
    row[0]["context"]["setting"]["value"] = "primary care"


def _envelope_mutations():
    """Facts every failing operand pair shares: the queries, the columns, the envelope and its direction."""
    return {
        "actual-q": lambda sc: sc.actual.update(q=sc.actual["q"] + " "),
        "expected-q": lambda sc: sc.expected.update(q=sc.expected["q"] + " "),
        "actual-column-path": lambda sc: sc.actual["columns"][0].update(path="/other"),
        "expected-column-path": lambda sc: sc.expected["columns"][0].update(path="/other"),
        "extra-column": lambda sc: sc.actual["columns"].append({"name": "#9"}),
        "envelope-field": lambda sc: sc.actual.update(surprise=_PRIVATE),
        "reverse": lambda sc: (
            setattr(sc.target, "actual", sc.target.expected), setattr(sc.target, "expected", sc.target.actual)),
    }


# ---- NSV-007: the expected blueprint omits the two `Test all types` compositions ---------------------------------

_B_TYPES = {1: "EVALUATION", 2: "INSTRUCTION", 3: "ACTION"}
_B_TESTS = {1: "B-500 Execute Ad-Hoc Query - Get Composition(s)", 2: "B-502 Execute Ad-Hoc Query - Get Composition(s)",
            3: "B-503 Execute Ad-Hoc Query - Get Composition(s)"}


def _all_types(case):
    """case 0: loaded B-102 (all 22 compositions, ordered). case n: loaded B/50n, four of the 20 minimal compositions."""
    seed = _seed()
    minimal = [row for row in seed if not _is_all_types(row)]
    extra = [row for row in seed if _is_all_types(row)]
    if case == 0:
        q, columns, args = _B102_QUERY, _WHOLE_EXPECTED, _B102_ARGS
        expected_rows, actual_rows, test = _by_name(minimal), _by_name(seed), _B102_TEST
    else:
        q = f"SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS {_B_TYPES[case]}"
        args = (f"B/50{case}_get_compositions_by_contains_entry_of_type_from_all_ehrs.json", f"B/50{case}.tmp.json")
        expected_rows = [minimal[1], minimal[2], minimal[11], minimal[12]]
        actual_rows, test = expected_rows + extra, _B_TESTS[case]
    ops = [_op(args, _envelope(q, _WHOLE_ACTUAL, actual_rows, expected=False),
               _envelope(q, _WHOLE_EXPECTED, expected_rows, expected=True))]
    if case == 1:  # B-500 first passes with OBSERVATION: four compositions and the two others on both sides
        observed = "SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION"
        rows = [minimal[3], minimal[4], minimal[13], minimal[14], *extra]
        ops.insert(0, _op(
            ("B/500_get_compositions_by_contains_entry_of_type_from_all_ehrs.json", "B/500.tmp.json"),
            _envelope(observed, _WHOLE_ACTUAL, rows, expected=False),
            _envelope(observed, _WHOLE_EXPECTED, rows, expected=True), fail=False,
        ))
    return _Scenario(
        _LOADED_FILE, test, ops, [_sib(_B100_LOADED, _B100_ARGS, _B100_QUERY, _WHOLE_EXPECTED, seed)], between=True,
        case=case,
    )


def _all_types_mutations(case):
    a = lambda sc: sc.actual["rows"]  # noqa: E731
    e = lambda sc: sc.expected["rows"]  # noqa: E731
    b = lambda sc: sc.sibs[0].rows  # noqa: E731
    unknown = lambda: [_comp("A_Minimal", _MINIMAL, f"{_PRIVATE}-unknown")]  # noqa: E731

    mutations = {
        "actual-without-all-types": lambda sc: [a(sc).pop() for _ in range(2)],
        "actual-one-all-types": lambda sc: a(sc).pop(),
        "actual-three-all-types": lambda sc: a(sc).append(deepcopy(a(sc)[-1])),
        "actual-extra-minimal": lambda sc: a(sc).append(deepcopy(e(sc)[0])),
        "actual-missing-minimal": lambda sc: a(sc).pop(0),
        "actual-duplicate-all-types": lambda sc: a(sc).__setitem__(-1, deepcopy(a(sc)[-2])),
        "actual-all-types-nested": lambda sc: _nested(a(sc)[-1]),
        "actual-all-types-nested-list": lambda sc: a(sc)[-1][0]["content"][0]["data"]["items"][0]["value"].update(
            magnitude=9),
        "actual-all-types-key-type": lambda sc: a(sc)[-1][0]["composer"].update(name=["Dr. A"]),
        "actual-all-types-extra-key": lambda sc: a(sc)[-1][0].update(links=[]),
        "actual-minimal-nested": lambda sc: _nested(a(sc)[0]),
        "expected-nested": lambda sc: _nested(e(sc)[0]),
        "expected-missing": lambda sc: e(sc).pop(),
        "expected-extra": lambda sc: e(sc).append(deepcopy(e(sc)[0])),
        "expected-all-types": lambda sc: e(sc).append(deepcopy(a(sc)[-1])),
        "expected-unknown-row": lambda sc: e(sc).__setitem__(0, unknown()),
        "expected-and-actual-unknown-row": lambda sc: (e(sc).__setitem__(0, unknown()), a(sc).__setitem__(0, unknown())),
        "expected-duplicate-row": lambda sc: e(sc).__setitem__(1, deepcopy(e(sc)[0])),
        "b100-all-types-nested": lambda sc: _nested(b(sc)[-1]),
        "b100-all-types-nested-list": lambda sc: b(sc)[-1][0]["content"][0]["data"]["items"][0]["value"].update(
            magnitude=9),
        "b100-all-types-extra-key": lambda sc: b(sc)[-1][0].update(links=[]),
        "b100-minimal-nested": lambda sc: _nested(b(sc)[1]),
        "b100-three-all-types": lambda sc: b(sc).append(deepcopy(b(sc)[-1])),
        "b100-one-all-types": lambda sc: b(sc).pop(),
        "b100-other-node": lambda sc: b(sc)[-1][0].update(archetype_node_id="openEHR-EHR-COMPOSITION.other.v1"),
        "b100-short": lambda sc: b(sc).pop(0),
        "b100-query": lambda sc: setattr(sc.sibs[0], "q", _B102_QUERY),
        "b100-columns": lambda sc: setattr(sc.sibs[0], "columns", deepcopy(_WHOLE_ACTUAL)),
        "b100-no-rows": lambda sc: setattr(sc.sibs[0], "rows", []),
    }
    for mode in ("failed", "renamed", "other-args", "no-expected-log", "unparseable", "comparator-args",
                 "extra-keyword", "extra-operation", "setup", "missing"):
        mutations[f"b100-{mode}"] = lambda sc, mode=mode: setattr(sc.sibs[0], "mode", mode)
    if case == 0:
        mutations |= {
            "unordered": lambda sc: a(sc).insert(1, a(sc).pop(5)),
            "reverse-order": lambda sc: a(sc).reverse(),
            "all-types-first": lambda sc: a(sc).insert(0, a(sc).pop()),
            "descending-names": lambda sc: a(sc).sort(key=lambda row: row[0]["name"]["value"], reverse=True),
            "expected-ten-missing": lambda sc: e(sc).pop(0),
        }
    return mutations


_ALL_TYPES_POSITIVES = ["none", "b100-reordered", "b100-adjacent", "actual-shuffled"]


def _all_types_positive(case, name):
    sc = _all_types(case)
    if name == "b100-reordered":
        sc.sibs[0].rows.reverse()
    elif name == "b100-adjacent":
        sc.between = False
    elif name == "actual-shuffled" and case != 0:
        sc.actual["rows"].reverse()
    return sc


@pytest.mark.parametrize("case", [0, 1, 2, 3])
@pytest.mark.parametrize("name", _ALL_TYPES_POSITIVES)
def test_given_loaded_all_types_difference_when_exactly_recorded_then_it_is_waived(tmp_path, case, name):
    _verdict(tmp_path, _all_types_positive(case, name), "NSV-007", None, waived=True)


@pytest.mark.parametrize(("case", "name"), [
    (case, name)
    for case in (0, 1, 2, 3)
    for name in sorted({*_all_types_mutations(case), *_envelope_mutations(), *_GENERIC, "op-dropped"})
    if not (name == "op-dropped" and case != 1)
])
def test_given_loaded_all_types_difference_when_one_fact_changes_then_it_is_not_waived(tmp_path, case, name):
    sc = _all_types(case)
    _apply(sc, name, {**_all_types_mutations(case), **_envelope_mutations()})
    _verdict(tmp_path, sc, "NSV-007", name, waived=False)


@pytest.mark.parametrize("duplicate", ["second-as-first", "first-as-second"])
def test_given_b500_when_one_operation_is_replaced_by_a_copy_of_the_other_then_it_is_not_waived(tmp_path, duplicate):
    sc = _all_types(1)
    if duplicate == "second-as-first":
        sc.ops[0] = deepcopy(sc.ops[1])
        sc.ops[0].fail = False
    else:
        sc.ops[1] = deepcopy(sc.ops[0])
        sc.ops[1].fail = True
    _verdict(tmp_path, sc, "NSV-007", None, waived=False)


def test_given_actual_all_types_when_the_extra_rows_differ_from_expected_then_names_alone_never_prove_them(tmp_path):
    sc = _all_types(2)
    renamed = deepcopy(sc.actual["rows"][-1])
    renamed[0]["name"]["value"] = "Other"
    sc.actual["rows"][-1], sc.sibs[0].rows[-1] = renamed, renamed
    _verdict(tmp_path, sc, "NSV-007", None, waived=False)


# ---- NSV-008: smoke B-102 expects the empty blueprint, the server lists the twelve compositions -----------------

def _smoke_b102():
    seed = _seed(_SMOKE_NAMES)
    ops = [_op(_B102_ARGS, _envelope(_B102_QUERY, _WHOLE_ACTUAL, _by_name(seed), expected=False),
               _envelope(_B102_QUERY, _WHOLE_EXPECTED, [], expected=True))]
    smoke_b100 = "B-100 Execute Ad-Hoc Query - Get Compositions From All EHRs"
    return _Scenario(
        _SMOKE_FILE, _B102_TEST, ops, [_sib(smoke_b100, _B100_ARGS, _B100_QUERY, _WHOLE_EXPECTED, seed)],
    )


def _smoke_mutations():
    a = lambda sc: sc.actual["rows"]  # noqa: E731
    b = lambda sc: sc.sibs[0].rows  # noqa: E731
    mutations = {
        "eleven": lambda sc: a(sc).pop(),
        "thirteen": lambda sc: a(sc).append(deepcopy(a(sc)[-1])),
        "ten": lambda sc: [a(sc).pop() for _ in range(2)],
        "reordered": lambda sc: a(sc).insert(0, a(sc).pop(4)),
        "all-types-first": lambda sc: a(sc).insert(0, a(sc).pop()),
        "reversed": lambda sc: a(sc).reverse(),
        "other-name": lambda sc: a(sc)[3][0]["name"].update(value="F_Minimal"),
        "name-type": lambda sc: a(sc)[0][0]["name"].update(_type="DV_CODED_TEXT"),
        "other-node": lambda sc: a(sc)[0][0].update(archetype_node_id="openEHR-EHR-COMPOSITION.other.v1"),
        "all-types-node": lambda sc: a(sc)[-1][0].update(archetype_node_id=_MINIMAL),
        "two-cells": lambda sc: a(sc)[0].append(deepcopy(a(sc)[0][0])),
        "scalar-cell": lambda sc: a(sc).__setitem__(0, [_PRIVATE]),
        "actual-nested": lambda sc: _nested(a(sc)[3]),
        "actual-nested-in-list": lambda sc: a(sc)[5][0]["content"][0]["data"]["items"][0]["value"].update(magnitude=8),
        "actual-nested-type": lambda sc: a(sc)[0][0]["composer"].update(name=["Dr. A"]),
        "actual-extra-key": lambda sc: a(sc)[0][0].update(links=[]),
        "actual-missing-key": lambda sc: a(sc)[0][0].pop("composer"),
        "actual-all-types-nested": lambda sc: _nested(a(sc)[-1]),
        "expected-rows": lambda sc: sc.expected.update(rows=[deepcopy(a(sc)[0])]),
        "actual-columns-expected-form": lambda sc: sc.actual.update(columns=deepcopy(_WHOLE_EXPECTED)),
        "expected-columns-actual-form": lambda sc: sc.expected.update(columns=deepcopy(_WHOLE_ACTUAL)),
        "other-query": lambda sc: (sc.actual.update(q=_B100_QUERY), sc.expected.update(q=_B100_QUERY)),
        "b100-nested": lambda sc: _nested(b(sc)[3]),
        "b100-nested-in-list": lambda sc: b(sc)[7][0]["content"][0]["data"]["items"][0]["value"].update(magnitude=8),
        "b100-nested-key": lambda sc: b(sc)[1][0]["context"].update(extra={}),
        "b100-eleven": lambda sc: b(sc).pop(),
        "b100-thirteen": lambda sc: b(sc).append(deepcopy(b(sc)[0])),
        "b100-duplicate-row": lambda sc: b(sc).__setitem__(1, deepcopy(b(sc)[0])),
        "b100-five-rows": lambda sc: setattr(sc.sibs[0], "rows", b(sc)[:5]),
        "b100-query": lambda sc: setattr(sc.sibs[0], "q", _B102_QUERY),
        "b100-columns": lambda sc: setattr(sc.sibs[0], "columns", deepcopy(_WHOLE_ACTUAL)),
        "b100-no-rows": lambda sc: setattr(sc.sibs[0], "rows", []),
        "b100-not-adjacent": lambda sc: setattr(sc, "between", True),
    }
    for mode in ("failed", "renamed", "other-args", "no-expected-log", "unparseable", "comparator-args",
                 "extra-keyword", "extra-operation", "setup", "missing"):
        mutations[f"b100-{mode}"] = lambda sc, mode=mode: setattr(sc.sibs[0], "mode", mode)
    return mutations


@pytest.mark.parametrize("name", ["none", "b100-reordered"])
def test_given_smoke_b102_when_the_empty_blueprint_meets_twelve_compositions_then_it_is_waived(tmp_path, name):
    sc = _smoke_b102()
    if name == "b100-reordered":
        sc.sibs[0].rows.reverse()
    _verdict(tmp_path, sc, "NSV-008", None, waived=True)


@pytest.mark.parametrize("name", sorted({*_smoke_mutations(), *_envelope_mutations(), *_GENERIC}))
def test_given_smoke_b102_when_one_fact_changes_then_it_is_not_waived(tmp_path, name):
    sc = _smoke_b102()
    _apply(sc, name, {**_smoke_mutations(), **_envelope_mutations()})
    _verdict(tmp_path, sc, "NSV-008", name, waived=False)


# ---- NSV-009: B-802's second operation submits `$uid`, the expected request has the inlined UID ----------------

_B802_TEST = "B-802 Execute Ad-Hoc Query - Get Compositions By UID"
_B802_LITERAL = f"SELECT c FROM COMPOSITION c WHERE c/uid/value='{_UID}'"
_B802_PLACEHOLDER = "SELECT c FROM COMPOSITION c WHERE c/uid/value=$uid"


def _uid_row(uid=_UID):
    composition = _comp("A_Minimal", _MINIMAL, uid)
    composition["composer"] = {"name": _PRIVATE}
    return [composition]


def _b802():
    rows = [_uid_row()]
    first = _op(
        ("B/802_query.tmp.json", "B/802.tmp.json"), _envelope(_B802_LITERAL, _WHOLE_ACTUAL, rows, expected=False),
        _envelope(_B802_LITERAL, _WHOLE_EXPECTED, rows, expected=True), fail=False,
    )
    expected = _envelope(_B802_LITERAL, _WHOLE_EXPECTED, rows, expected=True)
    expected["meta"]["_executed_aql"] = _B802_LITERAL
    second = _op(
        ("B/803_query.tmp.json", "B/803.tmp.json"), _envelope(_B802_PLACEHOLDER, _WHOLE_ACTUAL, rows, expected=False),
        expected, request={"q": _B802_PLACEHOLDER, "query_parameters": {"uid": _UID}},
    )
    return _Scenario(_LOADED_FILE, _B802_TEST, [first, second])


def _b802_mutations():
    other = "11111111-2222-4333-8444-555555555555::ignixa-openehr-cnf::1"
    return {
        "actual-literal": lambda sc: sc.actual.update(q=_B802_LITERAL),
        "actual-other-placeholder": lambda sc: sc.actual.update(q=_B802_PLACEHOLDER.replace("$uid", "$id")),
        "actual-extra-text": lambda sc: sc.actual.update(q=_B802_PLACEHOLDER + " LIMIT 1"),
        "actual-other-literal": lambda sc: sc.actual.update(q=_B802_LITERAL.replace(_UID, other)),
        "expected-other-uid": lambda sc: sc.expected.update(q=_B802_LITERAL.replace(_UID, other)),
        "expected-unquoted": lambda sc: sc.expected.update(q=_B802_LITERAL.replace(f"'{_UID}'", _UID)),
        "expected-placeholder": lambda sc: sc.expected.update(q=_B802_PLACEHOLDER),
        "expected-not-a-uid": lambda sc: sc.expected.update(q=_B802_LITERAL.replace(_UID, "x' OR '1'='1")),
        "row-uid-differs": lambda sc: (
            sc.actual.update(rows=[_uid_row(other)]), sc.expected.update(rows=[_uid_row(other)])),
        "actual-row-nested": lambda sc: _nested(sc.actual["rows"][0]),
        "expected-row-nested": lambda sc: _nested(sc.expected["rows"][0]),
        "actual-row-name": lambda sc: sc.actual["rows"][0][0]["name"].update(value="B_Minimal"),
        "two-rows": lambda sc: (
            sc.actual["rows"].append(deepcopy(sc.actual["rows"][0])),
            sc.expected["rows"].append(deepcopy(sc.expected["rows"][0]))),
        "no-rows": lambda sc: (sc.actual.update(rows=[]), sc.expected.update(rows=[])),
        "first-failed": lambda sc: setattr(sc.ops[0], "fail", True),
        "first-missing": lambda sc: sc.ops.pop(0),
        "first-other-args": lambda sc: setattr(sc.ops[0], "args", ("B/802_query.tmp.json", "B/801.tmp.json")),
        "first-other-q": lambda sc: (
            sc.ops[0].actual.update(q=_B802_LITERAL + " "), sc.ops[0].expected.update(q=_B802_LITERAL + " ")),
        "first-other-row": lambda sc: (_nested(sc.ops[0].actual["rows"][0]), _nested(sc.ops[0].expected["rows"][0])),
        "first-other-uid": lambda sc: (
            sc.ops[0].actual.update(q=_B802_LITERAL.replace(_UID, other)),
            sc.ops[0].expected.update(q=_B802_LITERAL.replace(_UID, other))),
        "first-columns": lambda sc: sc.ops[0].expected.update(columns=deepcopy(_WHOLE_ACTUAL)),
        "ops-swapped": lambda sc: sc.ops.reverse(),
        "third-operation": lambda sc: sc.ops.append(deepcopy(sc.ops[-1])),
    }


@pytest.mark.parametrize("name", ["none"])
def test_given_b802_when_only_the_submitted_parameter_differs_then_it_is_waived(tmp_path, name):
    _verdict(tmp_path, _b802(), "NSV-009", None, waived=True)


@pytest.mark.parametrize("name", sorted({*_b802_mutations(), *_envelope_mutations(), *_GENERIC}))
def test_given_b802_when_one_fact_changes_then_it_is_not_waived(tmp_path, name):
    sc = _b802()
    _apply(sc, name, {**_envelope_mutations(), **_b802_mutations()})
    _verdict(tmp_path, sc, "NSV-009", name, waived=False)


_B802_WIRE = {
    **_wire_mutations(),
    "wire-uid-other": lambda op: op.request["query_parameters"].update(uid=_OTHER_UID),
    "wire-uid-not-text": lambda op: op.request["query_parameters"].update(uid=[_UID]),
    "wire-param-name": lambda op: op.request.update(query_parameters={"id": _UID}),
    "wire-inlined": lambda op: op.request.update(q=_B802_LITERAL) or op.request.pop("query_parameters"),
}


@pytest.mark.parametrize("name", sorted(_B802_WIRE))
def test_given_b803_when_the_sent_request_is_not_the_placeholder_with_the_b802_uid_then_it_is_not_waived(tmp_path, name):
    sc = _b802()
    _B802_WIRE[name](sc.ops[-1])
    _verdict(tmp_path, sc, "NSV-009", name, waived=False)


def test_given_b803_when_the_first_operation_uid_differs_from_the_sent_uid_then_it_is_not_waived(tmp_path):
    sc = _b802()
    for side in (sc.ops[0].actual, sc.ops[0].expected):
        side["q"] = _B802_LITERAL.replace(_UID, _OTHER_UID)
    _verdict(tmp_path, sc, "NSV-009", None, waived=False)


@pytest.mark.parametrize("duplicate", ["first-as-second", "second-as-first"])
def test_given_b802_when_one_operation_is_replaced_by_a_copy_of_the_other_then_it_is_not_waived(tmp_path, duplicate):
    sc = _b802()
    if duplicate == "first-as-second":
        sc.ops[1] = deepcopy(sc.ops[0])
        sc.ops[1].fail = True
    else:
        sc.ops[0] = deepcopy(sc.ops[1])
        sc.ops[0].fail = False
    _verdict(tmp_path, sc, "NSV-009", None, waived=False)


# ---- NSV-010: C-tests request the unfilled fixture placeholder; the expected "result" is a note ---------------

_C_EHR = "__MODIFY_EHR_ID_1__"
_C_BASE = f"SELECT entry FROM EHR e [ehr_id/value='{_C_EHR}'] CONTAINS COMPOSITION c CONTAINS ENTRY entry"
_C_200_Q = (
    f"SELECT entry FROM EHR e [ehr_id/value='{_C_EHR}'] CONTAINS COMPOSITION c [{_MINIMAL}] CONTAINS ENTRY entry"
)
_NOTE1 = "FAILS ON EHRSCAPE"
_NOTE2 = "THIS CASE NEEDS TO WAIT UNTIL DE OPENEHR SEC DEFINES WHAT TO DO WITH GENERIC ENTRY CLASS IN AQL"
_C = {
    "C-100 Execute Ad-Hoc Query - Get Entries from EHR": ("C/100", _C_BASE, {"NOTE1": _NOTE1, "NOTE2": _NOTE2}),
    "C-101 Execute Ad-Hoc Query - Get Entries (filtered: top 5)": (
        "C/101", _C_BASE + " LIMIT 5", {"q": _C_BASE + " LIMIT 5", "note1": _NOTE1, "note2": _NOTE2}),
    "C-102 Execute Ad-Hoc Query - Get Entries (ordered by: name)": (
        "C/102", _C_BASE + " ORDER BY entry/name/value ASC",
        {"q": _C_BASE + " ORDER BY entry/name/value ASC"}),
    "C-200 Execute Ad-Hoc Query - Get Entries from EHR": ("C/200", _C_200_Q, {"note1": _NOTE1, "note2": _NOTE2}),
}


def _c_test(test):
    case, q, note = _C[test]
    actual = {"meta": {"_type": "RESULT_SET"}, "q": q, "columns": deepcopy(_WHOLE_ACTUAL), "rows": []}
    return _Scenario(_LOADED_FILE, test, [_op((f"{case}_query.tmp.json", f"{case}.tmp.json"), actual, deepcopy(note))])


def _c_mutations(test):
    other_note = next(note for name, (_, _, note) in _C.items() if name != test and note != _C[test][2])
    mutations = {
        "actual-filled": lambda sc: sc.actual.update(q=sc.actual["q"].replace(_C_EHR, "0000-1111")),
        "actual-other-q": lambda sc: sc.actual.update(q=sc.actual["q"] + " "),
        "actual-other-placeholder": lambda sc: sc.actual.update(q=sc.actual["q"].replace(_C_EHR, "__MODIFY_EHR_ID_2__")),
        "actual-unquoted": lambda sc: sc.actual.update(q=sc.actual["q"].replace(f"'{_C_EHR}'", _C_EHR)),
        "rows-non-empty": lambda sc: sc.actual.update(rows=[[_comp("A_Minimal", _MINIMAL, _PRIVATE)]]),
        "rows-empty-row": lambda sc: sc.actual.update(rows=[[]]),
        "actual-columns": lambda sc: sc.actual.update(columns=deepcopy(_WHOLE_EXPECTED)),
        "actual-extra-field": lambda sc: sc.actual.update(surprise=_PRIVATE),
        "expected-note-changed": lambda sc: sc.expected.update({next(iter(sc.expected)): "OTHER"}),
        "expected-note-extra": lambda sc: sc.expected.update(note3="OTHER"),
        "expected-note-missing": lambda sc: sc.expected.pop(next(reversed(list(sc.expected)))),
        "expected-empty": lambda sc: sc.expected.clear(),
        "expected-other-case": lambda sc: setattr(sc.target, "expected", deepcopy(other_note)),
        "expected-is-envelope": lambda sc: setattr(
            sc.target, "expected", _envelope(sc.actual["q"], _WHOLE_EXPECTED, [], expected=True)),
        "expected-array": lambda sc: setattr(sc.target, "expected", [sc.expected]),
        "expected-string-note": lambda sc: setattr(sc.target, "expected", _PRIVATE),
        "other-fixture": lambda sc: setattr(sc.target, "args", ("C/199_query.tmp.json", "C/199.tmp.json")),
        "swapped-fixture": lambda sc: setattr(sc.target, "args", ("C/100_query.tmp.json", "C/102.tmp.json")),
        "extra-operation": lambda sc: sc.ops.append(deepcopy(sc.ops[0])),
        "post-integer-other": None, "positive-integer-other": None, "positive-integer-missing": None,
    }
    if "q" in _C[test][2]:
        mutations["expected-q-other"] = lambda sc: sc.expected.update(q=sc.expected["q"] + " ")
    return {name: fn for name, fn in mutations.items() if fn is not None}


@pytest.mark.parametrize("test", list(_C))
def test_given_c_test_when_the_fixture_placeholder_is_unfilled_then_it_is_waived(tmp_path, test):
    _verdict(tmp_path, _c_test(test), "NSV-010", None, waived=True)


_C_XML = ["post-integer-other", "positive-integer-other", "positive-integer-missing", "post-integer-failed",
          "positive-integer-failed"]


@pytest.mark.parametrize(("test", "name"), [
    (test, name) for test in _C for name in sorted({*_c_mutations(test), *_GENERIC, *_C_XML})
    if name not in ("reverse",)
])
def test_given_c_test_when_one_fact_changes_then_it_is_not_waived(tmp_path, test, name):
    sc = _c_test(test)
    _apply(sc, name, _c_mutations(test))
    _verdict(tmp_path, sc, "NSV-010", name, waived=False)


@pytest.mark.parametrize("test", list(_C))
@pytest.mark.parametrize("name", sorted(_wire_mutations()))
def test_given_c_test_when_the_sent_request_is_not_exactly_the_unfilled_query_then_it_is_not_waived(
    tmp_path, test, name,
):
    sc = _c_test(test)
    _on_op(sc, name)
    _verdict(tmp_path, sc, "NSV-010", name, waived=False)


@pytest.mark.parametrize("test", list(_C))
def test_given_c_test_when_the_request_and_echo_are_both_filled_then_it_is_not_waived(tmp_path, test):
    sc = _c_test(test)
    filled = sc.actual["q"].replace(_C_EHR, "0000-1111")
    sc.actual["q"] = sc.ops[0].request["q"] = filled
    _verdict(tmp_path, sc, "NSV-010", None, waived=False)


# ---- NSV-011: the server retains duplicates; the expected rowset lists each identity once ------------------------

_A_PREFIX = "SELECT e/ehr_id/value as uid FROM EHR e CONTAINS COMPOSITION c "
_D_PREFIX = "select e/ehr_id, e/time_created, e/system_id from EHR e CONTAINS COMPOSITION c "
_A_ENTRY = f"[{_MINIMAL}] CONTAINS "
_A_NODES = ("OBSERVATION obs [openEHR-EHR-OBSERVATION.minimal.v1]", "EVALUATION eval [openEHR-EHR-EVALUATION.minimal.v1]",
            "INSTRUCTION inst [openEHR-EHR-INSTRUCTION.minimal.v1]", "ACTION action [openEHR-EHR-ACTION.minimal_2.v1]")
_ARCHETYPE_PARAM = {"archetype_id": _MINIMAL}
# The query each failing fixture sent, with its query_parameters: written out per case as the log recorded them.
_MULTI_CASES = {
    "A/400": (_A_PREFIX + f"[{_MINIMAL}]", None),
    "A/401": (_A_PREFIX + f"WHERE c/archetype_node_id='{_MINIMAL}'", None),
    "A/402": (_A_PREFIX + f"WHERE c/archetype_node_id matches {{'{_MINIMAL}'}}", None),
    **{f"A/50{n}": (_A_PREFIX + _A_ENTRY + node.split()[0], None) for n, node in enumerate(_A_NODES)},
    **{f"A/60{n}": (_A_PREFIX + _A_ENTRY + node, None) for n, node in enumerate(_A_NODES)},
    "D/301": (_D_PREFIX + f"[{_MINIMAL}]", None),
    "D/303": (_D_PREFIX + f"WHERE c/archetype_node_id='{_MINIMAL}'", None),
    "D/307": (_D_PREFIX + "[$archetype_id]", _ARCHETYPE_PARAM),
    "D/309": (_D_PREFIX + "WHERE c/archetype_node_id=$archetype_id", _ARCHETYPE_PARAM),
    "D/311": (_D_PREFIX + "WHERE c/archetype_node_id=$archetype_id", _ARCHETYPE_PARAM),
}
_A400 = "A-400 Execute Ad-Hoc Query - Get EHRs Which Have Compositions"
_A500 = "A-500 Execute Ad-Hoc Query - Get EHRs Which Have Compositions"
_A600 = "A-600 Execute Ad-Hoc Query - Get EHRs Which Have Compositions"
_MULTI = {
    _A400: ("ehr", 10, [f"A/40{n}_get_ehrs_by_contains_composition_with_archetype.json" for n in (0, 1, 2)]),
    _A500: ("ehr", 2, [f"A/50{n}_get_ehrs_by_contains_composition_contains_entry_of_type.json" for n in range(4)]),
    _A600: ("ehr", 2, [f"A/60{n}_get_ehrs_by_contains_composition_contains_entry_with_archetype.json"
                       for n in range(4)]),
    **{
        f"D-{n} Execute Ad-HOc Query - Get Data": (
            "tuple", 10, [f"D/{n}_select_data_values_from_all_ehrs_contains_composition_with_archetype.json"])
        for n in (301, 303, 307, 309, 311)
    },
}


def _tuple(ehr, time):
    return [{"_type": "HIER_OBJECT_ID", "value": ehr}, {"_type": "DV_DATE_TIME", "value": time},
            {"_type": "HIER_OBJECT_ID", "value": _SYSTEM}]


def _multi_unit(kind):
    if kind == "ehr":
        return [[ehr] for ehr in _EHRS]
    return [_tuple(ehr, time) for ehr, time in zip(_EHRS, _TIMES)]


def _multi(test, copies=None):
    kind, multiplicity, fixtures = _MULTI[test]
    columns = _UID_COLUMNS if kind == "ehr" else _D_COLUMNS
    unit, ops = _multi_unit(kind), []
    for fixture in fixtures:
        case = fixture[:5]
        q, params = _MULTI_CASES[case]
        actual = _envelope(q, columns, [row for row in unit for _ in range(copies or multiplicity)], expected=False)
        request = {"q": q} if params is None else {"q": q, "query_parameters": params}
        ops.append(_op((fixture, f"{case}.tmp.json"), actual, _envelope(q, columns, unit, expected=True),
                       request=request))
    sibs = [_sib(_A100_TEST, ("A/100_get_ehrs.json", "A/100.tmp.json"), "SELECT e/ehr_id/value FROM EHR e",
                 _A100_COLUMNS, [[ehr] for ehr in _EHRS])]
    if kind == "tuple":
        sibs.append(_sib(
            _A101_TEST, ("A/101_get_ehrs.json", "A/101.tmp.json"),
            "SELECT e/ehr_id/value, e/time_created/value, e/system_id/value FROM EHR e", _A101_COLUMNS,
            [[ehr, time, _SYSTEM] for ehr, time in zip(_EHRS, _TIMES)],
        ))
    return _Scenario(_LOADED_FILE, test, ops, sibs, kind=kind, multiplicity=multiplicity)


def _multi_mutations(test):
    kind, multiplicity, _ = _MULTI[test]
    wrong = 2 if multiplicity == 10 else 10
    first = lambda sc: sc.ops[0]  # noqa: E731
    rows = lambda sc: sc.actual["rows"]  # noqa: E731

    def retarget(sc, new):
        for op in sc.ops:
            op.actual["rows"] = [row for row in op.expected["rows"] for _ in range(new)]

    def replace_id(sc, old, new):
        for op in sc.ops:
            for side in (op.actual, op.expected):
                for row in side["rows"]:
                    if row[0] == old:
                        row[0] = new
                    elif isinstance(row[0], dict) and row[0]["value"] == old:
                        row[0]["value"] = new

    def replace_id_last(sc, kind):
        for row in rows(sc)[-multiplicity:]:
            if kind == "ehr":
                row[0] = f"{_PRIVATE}-3"
            else:
                row[0]["value"] = f"{_PRIVATE}-3"

    mutations = {
        "actual-one-short": lambda sc: rows(sc).pop(),
        "actual-one-extra": lambda sc: rows(sc).append(deepcopy(rows(sc)[0])),
        "actual-both-one-short": lambda sc: (rows(sc).pop(), rows(sc).pop(0)),
        "actual-both-one-extra": lambda sc: (rows(sc).append(deepcopy(rows(sc)[0])),
                                             rows(sc).append(deepcopy(rows(sc)[-1]))),
        "actual-no-multiplicity": lambda sc: retarget(sc, 1),
        "actual-other-multiplicity": lambda sc: retarget(sc, wrong),
        "actual-third-ehr": lambda sc: rows(sc).extend(
            deepcopy(_multi_unit(kind)[0]) for _ in range(multiplicity)) or replace_id_last(sc, kind),
        "actual-missing-ehr": lambda sc: rows(sc).__delitem__(slice(multiplicity, None)),
        "ids-changed-on-both-sides": lambda sc: replace_id(sc, _EHRS[1], f"{_PRIVATE}-other"),
        "expected-two-copies": lambda sc: sc.expected["rows"].append(deepcopy(sc.expected["rows"][0])),
        "expected-missing-ehr": lambda sc: sc.expected["rows"].pop(),
        "expected-id-changed": lambda sc: sc.expected["rows"][0].__setitem__(
            0, f"{_PRIVATE}-other" if kind == "ehr" else {"_type": "HIER_OBJECT_ID", "value": f"{_PRIVATE}-other"}),
        "actual-id-changed": lambda sc: rows(sc)[0].__setitem__(
            0, f"{_PRIVATE}-other" if kind == "ehr" else {"_type": "HIER_OBJECT_ID", "value": f"{_PRIVATE}-other"}),
        "first-op-one-short": lambda sc: first(sc).actual["rows"].pop(),
        "a100-id-changed": lambda sc: sc.sibs[0].rows.__setitem__(0, [f"{_PRIVATE}-other"]),
        "a100-one-ehr": lambda sc: sc.sibs[0].rows.pop(),
        "a100-three-ehrs": lambda sc: sc.sibs[0].rows.append([f"{_PRIVATE}-3"]),
        "a100-duplicate-ehr": lambda sc: sc.sibs[0].rows.__setitem__(1, deepcopy(sc.sibs[0].rows[0])),
        "a100-query": lambda sc: setattr(sc.sibs[0], "q", "SELECT e FROM EHR e"),
        "a100-columns": lambda sc: setattr(sc.sibs[0], "columns", [{"name": "#0", "path": "/other"}]),
    }
    for mode in ("failed", "renamed", "other-args", "no-expected-log", "unparseable", "comparator-args",
                 "extra-keyword", "extra-operation", "setup", "missing"):
        mutations[f"a100-{mode}"] = lambda sc, mode=mode: setattr(sc.sibs[0], "mode", mode)
    if kind == "ehr":
        mutations |= {
            "typed-cells-on-both-sides": lambda sc: [
                side.update(rows=[[{"_type": "HIER_OBJECT_ID", "value": row[0]}] for row in side["rows"]])
                for op in sc.ops for side in (op.actual, op.expected)],
        }
    else:
        a101 = lambda sc: sc.sibs[1]  # noqa: E731

        def on_both(sc, mutate):
            for op in sc.ops:
                for side in (op.actual, op.expected):
                    for row in side["rows"]:
                        mutate(row)

        mutations |= {
            "plain-cells-on-both-sides": lambda sc: [
                side.update(rows=[[cell["value"] for cell in row] for row in side["rows"]])
                for op in sc.ops for side in (op.actual, op.expected)],
            "type-changed-on-both-sides": lambda sc: on_both(sc, lambda row: row[1].update(_type="DV_TEXT")),
            "system-changed-on-both-sides": lambda sc: on_both(sc, lambda row: row[2].update(value="other")),
            "tuple-times-swapped-on-both-sides": lambda sc: on_both(
                sc, lambda row: row[1].update(value=_TIMES[0] if row[1]["value"] == _TIMES[1] else _TIMES[1])),
            "extra-key-in-cell": lambda sc: rows(sc)[0][0].update(extra=1),
            "a101-id-changed": lambda sc: a101(sc).rows[0].__setitem__(0, f"{_PRIVATE}-other"),
            "a101-time-changed": lambda sc: a101(sc).rows[0].__setitem__(1, "2026-01-01T00:00:00.000+00:00"),
            "a101-system-changed": lambda sc: a101(sc).rows[0].__setitem__(2, "other"),
            "a101-one-row": lambda sc: a101(sc).rows.pop(),
            "a101-columns": lambda sc: setattr(a101(sc), "columns", deepcopy(_A100_COLUMNS * 3)),
        }
        for mode in ("failed", "renamed", "other-args", "no-expected-log", "unparseable", "missing"):
            mutations[f"a101-{mode}"] = lambda sc, mode=mode: setattr(a101(sc), "mode", mode)
    return mutations


_MULTI_XML = ["op-dropped"]


@pytest.mark.parametrize("test", list(_MULTI))
@pytest.mark.parametrize("name", ["none", "actual-shuffled", "siblings-reversed"])
def test_given_duplicated_identities_when_the_recorded_multiplicity_is_exact_then_it_is_waived(tmp_path, test, name):
    sc = _multi(test)
    if name == "actual-shuffled":
        for op in sc.ops:
            op.actual["rows"].reverse()
    elif name == "siblings-reversed":
        sc.sibs.reverse()
    _verdict(tmp_path, sc, "NSV-011", None, waived=True)


@pytest.mark.parametrize(("test", "name"), [
    (test, name) for test in _MULTI
    for name in sorted({*_multi_mutations(test), *_envelope_mutations(), *_GENERIC,
                        *(_MULTI_XML if len(_MULTI[test][2]) > 1 else ())})
])
def test_given_duplicated_identities_when_one_fact_changes_then_it_is_not_waived(tmp_path, test, name):
    sc = _multi(test)
    _apply(sc, name, {**_multi_mutations(test), **_envelope_mutations()})
    _verdict(tmp_path, sc, "NSV-011", name, waived=False)


@pytest.mark.parametrize("test", [_A400, _A500, _A600])
@pytest.mark.parametrize("copies", [9, 11])
def test_given_a_grouped_test_when_one_assertion_has_a_different_count_then_the_whole_test_is_not_waived(
    tmp_path, test, copies,
):
    sc = _multi(test)
    sc.ops[-1].actual["rows"] = [row for row in sc.ops[-1].expected["rows"] for _ in range(copies)]
    _verdict(tmp_path, sc, "NSV-011", None, waived=False)


def _op_indexes(test):
    return range(len(_MULTI[test][2]))


_MULTI_OPS = [(test, index) for test in _MULTI for index in _op_indexes(test)]


@pytest.mark.parametrize(("test", "index"), _MULTI_OPS)
@pytest.mark.parametrize("name", ["echoes", "echoes-and-request"])
def test_given_a_recorded_case_when_its_query_changes_identically_on_both_sides_then_it_is_not_waived(
    tmp_path, test, index, name,
):
    """Actual == expected is not the proof: the query itself is pinned to the one recorded for this case."""
    sc = _multi(test)
    op = sc.ops[index]
    op.actual["q"] = op.expected["q"] = op.actual["q"] + " "
    if name == "echoes-and-request":
        op.request["q"] = op.actual["q"]
    _verdict(tmp_path, sc, "NSV-011", None, waived=False)


@pytest.mark.parametrize(("test", "index"), _MULTI_OPS)
def test_given_a_recorded_case_when_the_fixture_is_another_case_then_it_is_not_waived(tmp_path, test, index):
    sc = _multi(test)
    fixture, tmp = sc.ops[index].args
    sc.ops[index].args = (fixture, tmp.replace(".tmp.json", "9.tmp.json"))
    _verdict(tmp_path, sc, "NSV-011", None, waived=False)


@pytest.mark.parametrize(("test", "index"), _MULTI_OPS)
@pytest.mark.parametrize("name", sorted(_wire_mutations()))
def test_given_a_recorded_case_when_the_sent_request_differs_then_it_is_not_waived(tmp_path, test, index, name):
    sc = _multi(test)
    _on_op(sc, name, index)
    _verdict(tmp_path, sc, "NSV-011", name, waived=False)


@pytest.mark.parametrize("test", [_A400, _A500, _A600])
@pytest.mark.parametrize("keep", ["first", "last"])
def test_given_a_grouped_test_when_an_operation_is_replaced_by_a_copy_of_another_then_it_is_not_waived(
    tmp_path, test, keep,
):
    """The failing count still equals the signature's, but an omitted operation cannot hide behind a duplicate."""
    sc = _multi(test)
    sc.ops[len(sc.ops) // 2] = deepcopy(sc.ops[0 if keep == "first" else -1])
    _verdict(tmp_path, sc, "NSV-011", None, waived=False)


# ---- Evidence is bound to its own exception ----------------------------------------------------------------

_FAMILIES = [
    ("NSV-007", lambda: _all_types(0)), ("NSV-007", lambda: _all_types(2)), ("NSV-008", _smoke_b102),
    ("NSV-009", _b802), ("NSV-010", lambda: _c_test(next(iter(_C)))), ("NSV-011", lambda: _multi(_A400)),
    ("NSV-011", lambda: _multi(f"D-311 Execute Ad-HOc Query - Get Data")),
]
_OTHERS = sorted(
    entry.id for entry in load_named_exceptions(_VARIANT_REGISTRY) if entry.id in DIFF_EXCEPTIONS
)


@pytest.mark.parametrize(("owner", "build"), _FAMILIES)
@pytest.mark.parametrize("other", _OTHERS)
def test_given_evidence_for_one_exception_when_listed_under_another_then_it_is_not_waived(
    tmp_path, owner, build, other,
):
    tests = _tests(tmp_path, build())
    exception = (
        _variant(other, tests[-1].id) if other == owner
        else replace(_variant(other), tests=(tests[-1].id,), signatures=None)
    )
    assert (_only(_report(tests, exception))["outcome"] == "named-exception") == (other == owner)


# ---- Registry ------------------------------------------------------------------------------------------------

_EXPECTED_TESTS = {
    "NS-012": ["I_QUERY_SERVICE/execute_ad_hoc_query/I_QUERY_SERVICE.execute_ad_hoc_query-empty_db.robot::"
               "B-100 Execute Ad-Hoc Query - Get Composition(s)"],
    "NS-013": ["I_QUERY_SERVICE/execute_ad_hoc_query/I_QUERY_SERVICE.execute_ad_hoc_query-empty_db.robot::"
               "D-311 Execute Ad-Hoc Query - Get Data"],
    "NSV-007": [f"{_LOADED_FILE}::{name}" for name in (_B102_TEST, *_B_TESTS.values())],
    "NSV-008": [f"{_SMOKE_FILE}::{_B102_TEST}"],
    "NSV-009": [f"{_LOADED_FILE}::{_B802_TEST}"],
    "NSV-010": [f"{_LOADED_FILE}::{name}" for name in _C],
    "NSV-011": [f"{_LOADED_FILE}::{name}" for name in _MULTI],
}


@pytest.mark.parametrize("exception_id", list(_EXPECTED_TESTS))
def test_given_variant_registry_when_loaded_then_each_new_entry_names_exactly_its_tests(exception_id):
    entry = _variant(exception_id)
    assert sorted(entry.tests) == sorted(_EXPECTED_TESTS[exception_id])
    assert entry.category == "upstream-defect" and entry.approved
    assert exception_id in DIFF_EXCEPTIONS or not exception_id.startswith("NSV")
    assert set(entry.signatures) == set(entry.tests)


@pytest.mark.parametrize("exception_id", ["NS-012", "NS-013"])
def test_given_variant_registry_when_it_copies_the_official_entries_then_they_are_verbatim(exception_id):
    def entry(path):
        [found] = [e for e in json.loads(path.read_text(encoding="utf-8"))["exceptions"] if e["id"] == exception_id]
        return found

    assert entry(_VARIANT_REGISTRY) == entry(_OFFICIAL_REGISTRY)


def test_given_variant_registry_when_grouped_tests_load_then_their_signatures_count_every_failed_assertion():
    counts = {test: signature.count for test, signature in _variant("NSV-011").signatures.items()}
    assert counts == {f"{_LOADED_FILE}::{name}": len(fixtures)
                      for name, (_, _, fixtures) in _MULTI.items()}
    assert counts[f"{_LOADED_FILE}::{_A400}"] == 3 and counts[f"{_LOADED_FILE}::{_A500}"] == 4
    for exception_id in ("NSV-007", "NSV-008", "NSV-009", "NSV-010"):
        assert {s.count for s in _variant(exception_id).signatures.values()} == {1}


@pytest.mark.parametrize(("exception_id", "texts"), [
    ("NSV-007", ["test_all_types", "Test all types", "B-100", "B/102", "B/501", "B/502", "B/503"]),
    ("NSV-008", ["ehr_index", "compo_index", "B-100", "12", "B/102.tmp.json"]),
    ("NSV-009", ["ResultSetMetadata", "_executed_aql", "$uid", "B/803", "ITS-REST"]),
    ("NSV-010", [_C_EHR, "not a valid expected", "C-100", "C-101", "C-102", "C-200"]),
    ("NSV-011", ["3.13.4.2", "multiplicity", "A-100", "A-101", "10", "A/400", "D/311"]),
])
def test_given_variant_registry_when_entries_load_then_they_cite_the_rule_and_evidence(exception_id, texts):
    entry = _variant(exception_id)
    assert all(text in entry.reason + entry.reference for text in texts)


def test_given_nsv001_when_loaded_then_it_defers_the_a_and_d_multiplicity_tests_to_nsv011():
    assert "NSV-011" in _variant("NSV-001").reason
    assert "do not add them" not in _variant("NSV-001").reason
