"""Conformance report: reads Robot output.xml files and the named exceptions, writes the JSON and Markdown reports.

Real passes stay passes (a named exception listing one is stale). A FAIL, SKIP, or vacuous PASS is covered only by an
approved exception whose signature matches, if one is required. Nothing is skipped silently.
"""

import json
import re
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

from aql_difference import DIFF_EXCEPTIONS, DIFF_MESSAGE
from aql_missing_fixture import MISSING_FIXTURE_EXCEPTION
from aql_syntax_error import SYNTAX_ERROR_EXCEPTIONS
from errors import ConformanceError
from named_exceptions import NamedException, check_tests_exist
from robot_results import KeywordEvidence, keyword_evidence, load_execution_result, not_run_steps, passed_through_pass_execution, relative_source

SCHEMA_VERSION = "1.0"
MAX_MESSAGE_LENGTH = 300
_UUID = r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
_VERSION_UID = re.compile(rf"{_UUID}::[^\s:]+::\d+")
_UUID_PATTERN = re.compile(_UUID)
_CREDENTIALS = re.compile(r"\b(Bearer|Basic) .*", re.IGNORECASE)
_AUTHORIZATION = re.compile(r"\bAuthorization:.*", re.IGNORECASE)
_TOKEN_ASSIGNMENT = re.compile(r"\b((?:access_|id_|refresh_)?token)=\S*", re.IGNORECASE)
_BODY_MARKERS = re.compile(r"[{<\[]")
_STATUS_LIST = re.compile(r"\[\d{3}(, \d{3})*\]")
_BODY_OMITTED = "<body omitted>"
_ELLIPSIS = "..."
WITHHELD_MESSAGE = "Failure message withheld (not a recognised safe shape); see the Robot log."
NO_KEYWORD_MESSAGE = "No keyword with name <withheld> found."
# Failure-message shapes that are safe to publish (anchored, fixed text only). Extend only with a shape that can carry
# no response body, identifier or token.
_SAFE_SHAPES = tuple(
    re.compile(pattern)
    for pattern in (
        r"\d{3} != \d{3}",
        r"\d{3} is not one of \[\d{3}(, \d{3})*\]",
        r"DIFF DETECTED!",
        r"Several failures occurred:",
        r"Parent suite setup failed:",
        r"Suite setup failed:",
        r"Suite teardown failed:",
        r"Placeholder - no impact on CI!",
        r"NOT APPLICABLE FOR ADL 1\.4",
    )
)
# Messages that carry a name (a property, variable, key or keyword) are published verbatim only when the whole message
# is on this closed list; a name can come from data, so no pattern decides it. Seeded only with the name-bearing
# messages of the full run .work/1213T144558 (the newer partial run 1213T145005 had none). Add an entry only after
# checking the name is fixed upstream test text.
_KNOWN_NAMED_MESSAGES = frozenset(
    {
        "Resolving variable '${body['uid']['value']}' failed: KeyError: 'uid'",
    }
)
# Any other name-bearing message is published as its shape with the names withheld.
_NAMED_SHAPES = (
    (re.compile(r"Expected property '.+' was not found\."), "Expected property <withheld> was not found."),
    (
        re.compile(r"Resolving variable '.+' failed: Variable '.+' not found\."),
        "Resolving variable <withheld> failed: Variable <withheld> not found.",
    ),
    (re.compile(r"Resolving variable '.+' failed: KeyError: .+"), "Resolving variable <withheld> failed: KeyError: <withheld>"),
    (re.compile(r"No keyword with name '.+' found\."), NO_KEYWORD_MESSAGE),
)


@dataclass(frozen=True)
class CollectedTest:
    id: str
    name: str
    file: str
    tags: list[str]
    status: str
    message: str
    vacuous: bool  # passed through `Pass Execution` in its body (see robot_results.passed_through_pass_execution)
    not_run: tuple[str, ...] = ()  # keywords recorded as NOT RUN, in execution order (robot_results.not_run_steps)
    suite_setup_failed: bool = False
    keywords: tuple[KeywordEvidence, ...] = ()


@dataclass(frozen=True)
class ReportInput:
    """Everything about a run that is not a test result."""

    generated_at: str
    cnf_repository: str
    cnf_commit: str
    vendor_path: str
    profile: str
    server_commit: str
    storage: str
    tenancy_mode: str
    base_url_template: str
    authentication: str
    aql_enabled: bool
    compatibility: dict[str, str]
    python: str
    robot_framework: str
    adaptations: list[dict]
    runner_checks: list[dict]
    suites: list[tuple[str, str, list[CollectedTest]]] = field(default_factory=list)


def sanitise_message(raw: str) -> str:
    """First failure line only, safe to publish: no body, token or identifier, at most 300 characters.

    Order matters: bodies are cut first (so nothing after the cut can leak), then tokens are redacted, then
    identifiers become placeholders (the placeholders contain `<` and must not be cut), then whitespace is collapsed
    and the line truncated.
    """
    line = next((candidate.strip() for candidate in raw.splitlines() if candidate.strip()), "")
    return _redact(_cut_body(line))


def publishable_message(raw: str) -> str:
    """The message to publish: the first line if it is fixed text (a recognised safe shape or a known name-bearing
    message), the shape with `<withheld>` names for any other name-bearing message, else a fixed text.

    No pattern ever publishes a name, so no response body, identifier or token can pass. A kept message still goes
    through token and identifier redaction. An empty message stays empty.
    """
    line = " ".join(next((candidate for candidate in raw.splitlines() if candidate.strip()), "").split())
    if not line:
        return ""
    if line in _KNOWN_NAMED_MESSAGES or any(shape.fullmatch(line) for shape in _SAFE_SHAPES):
        return _redact(line)
    for shape, withheld in _NAMED_SHAPES:
        if shape.fullmatch(line):
            return withheld
    return WITHHELD_MESSAGE


def count_withheld(report: dict) -> int:
    return sum(1 for suite in report["suites"] for test in suite["tests"] if test["message"] == WITHHELD_MESSAGE)


def _redact(line: str) -> str:
    line = _AUTHORIZATION.sub("Authorization: <redacted>", line)
    line = _CREDENTIALS.sub(r"\1 <redacted>", line)
    line = _TOKEN_ASSIGNMENT.sub(r"\1=<redacted>", line)
    line = _VERSION_UID.sub("<version-uid>", line)
    line = _UUID_PATTERN.sub("<uuid>", line)
    line = " ".join(line.split())
    if len(line) > MAX_MESSAGE_LENGTH:
        line = line[: MAX_MESSAGE_LENGTH - len(_ELLIPSIS)] + _ELLIPSIS
    return line


def _cut_body(line: str) -> str:
    """Cut at the first `{`, `<` or `[`, except a short status list such as `[200, 204]`."""
    for marker in _BODY_MARKERS.finditer(line):
        if marker.group() == "[" and _STATUS_LIST.match(line, marker.start()):
            continue
        return f"{line[: marker.start()].rstrip()} {_BODY_OMITTED}"
    return line


def classify_outcome(robot_status: str, listed: bool, vacuous: bool = False) -> tuple[str, bool]:
    """Return (outcome, stale). `listed` says whether a named exception lists the test.

    A vacuous pass is reported like a skip: it needs a named exception or it counts as a failure, and a listed one
    is never stale (it did not truly pass).
    """
    if robot_status == "PASS":
        if vacuous:
            return ("skip" if listed else "fail"), False
        return "pass", listed
    if robot_status == "FAIL":
        return ("named-exception" if listed else "fail"), False
    if robot_status == "SKIP":
        return ("skip" if listed else "fail"), False
    raise ConformanceError(f"Unexpected Robot test status {robot_status!r}; the run must execute every test.")


def collect_tests(output_xml: Path, robot_root: Path, vendor_robot_path: str) -> list[CollectedTest]:
    """Read one Robot output.xml: tests in execution order, ids relative to the staged robot tree."""
    if not output_xml.is_file():
        raise ConformanceError(f"Robot output not found: {output_xml}")
    result = load_execution_result(output_xml)
    root = robot_root.resolve()
    collected: list[CollectedTest] = []
    _collect(result.suite, root, vendor_robot_path, collected, {})
    return collected


def assemble_report(
    inp: ReportInput,
    exceptions: list[NamedException],
    configured_suites: set[str] | None = None,
    suites_in_run: set[str] | None = None,
) -> dict:
    """Build the report document. Raises ConformanceError for duplicate ids or exceptions naming unknown tests.

    Defaults describe a full run: every suite in `inp` is configured and ran.
    """
    all_tests = [test for _, _, tests in inp.suites for test in tests]
    ids = [test.id for test in all_tests]
    duplicates = sorted({test_id for test_id in ids if ids.count(test_id) > 1})
    if duplicates:
        raise ConformanceError(f"Duplicate test id: {duplicates[0]!r}.")
    ran = {suite_id for suite_id, _, _ in inp.suites}
    check_tests_exist(exceptions, set(ids), configured_suites or ran, suites_in_run or ran)

    # Only an approved exception classifies tests; a proposed one is pending and its tests keep their own outcome.
    owner = {test_id: exception for exception in exceptions if exception.approved for test_id in exception.tests}
    stale: dict[str, list[str]] = {}
    suites = [_suite_entry(sid, title, tests, owner, stale) for sid, title, tests in inp.suites]
    return {
        "schemaVersion": SCHEMA_VERSION,
        "generatedAt": inp.generated_at,
        "cnf": {
            "repository": inp.cnf_repository,
            "commit": inp.cnf_commit,
            "vendorPath": inp.vendor_path,
            "profile": inp.profile,
        },
        "server": {
            "commit": inp.server_commit,
            "storage": inp.storage,
            "tenancyMode": inp.tenancy_mode,
            "baseUrlTemplate": inp.base_url_template,
            "authentication": inp.authentication,
            "aqlEnabled": inp.aql_enabled,
            "compatibility": dict(inp.compatibility),
        },
        "runner": {"python": inp.python, "robotFramework": inp.robot_framework, "adaptations": inp.adaptations},
        "summary": _summarise([test for suite in suites for test in suite["tests"]]),
        "suites": suites,
        "namedExceptions": [_exception_entry(e, stale.get(e.id, [])) for e in exceptions],
        "runnerChecks": inp.runner_checks,
    }


def serialise_json(report: dict) -> str:
    return json.dumps(report, indent=2, ensure_ascii=False) + "\n"


def variant_entry(primary: dict, variant: dict) -> dict:
    """The `variants` entry for `variant`, a report of the same server build and CNF suite under another configuration
    (storage, AQL), compared with `primary` per test id. A test present in only one run differs, with null on the
    other side.

    Raises ConformanceError, as outcomes would not be comparable, when either server build is dirty (a `-dirty`
    commit cannot identify what ran), when the server commits differ, or when the CNF repository, commit or profile
    differ.
    """
    commits = (primary["server"]["commit"], variant["server"]["commit"])
    if any(commit.endswith(_DIRTY_SUFFIX) for commit in commits):
        raise ConformanceError(
            f"variant comparison requires clean server builds (primary {commits[0]}, variant {commits[1]})."
        )
    if commits[0] != commits[1]:
        raise ConformanceError(
            f"Variant server commit {commits[1]} differs from the primary run's {commits[0]}; "
            "a variant must test the same server commit."
        )
    differing_cnf = [key for key in _CNF_IDENTITY if primary["cnf"][key] != variant["cnf"][key]]
    if differing_cnf:
        raise ConformanceError(
            f"Variant CNF {', '.join(differing_cnf)} differs from the primary run's; a variant must run the same CNF "
            "suite (repository, commit and profile)."
        )
    primary_outcomes, variant_outcomes = _outcomes(primary), _outcomes(variant)
    differing = [
        {"id": test_id, "primary": primary_outcomes.get(test_id), "variant": variant_outcomes.get(test_id)}
        for test_id in sorted(primary_outcomes.keys() | variant_outcomes.keys())
        if primary_outcomes.get(test_id) != variant_outcomes.get(test_id)
    ]
    return {
        "label": f"{variant['server']['storage']}, AQL {'on' if variant['server']['aqlEnabled'] else 'off'}",
        "server": variant["server"],
        "cnf": variant["cnf"],
        "summary": variant["summary"],
        "runnerChecks": variant["runnerChecks"],
        "identicalOutcomes": not differing,
        "differingTests": differing,
    }


def with_variants(report: dict, variants: list[dict]) -> dict:
    """The report with an additive top-level `variants` array; unchanged when there are none."""
    return {**report, "variants": variants} if variants else report


_DIRTY_SUFFIX = "-dirty"
_CNF_IDENTITY = ("repository", "commit", "profile")


def _outcomes(report: dict) -> dict[str, str]:
    return {test["id"]: test["outcome"] for suite in report["suites"] for test in suite["tests"]}


def render_markdown(report: dict) -> str:
    supplementary = report.get("supplementary", False)
    lines = [
        "# Supplementary CNF diagnostic report" if supplementary else "# openEHR CNF conformance report",
        "",
        ("Generated by `test/conformance/run_cnf.py` from the corresponding JSON report; " if supplementary else
         "Generated by `test/conformance/run_cnf.py` from `docs/conformance-report.json`; ")
        + "this file is generated and must not be edited by hand.",
        "",
        *(_supplementary_lines(report) if supplementary else []),
        *_metadata_lines(report),
        *_summary_lines(report),
        *_runner_check_lines(report["runnerChecks"]),
        *_variant_lines(report.get("variants", [])),
        *_adaptation_lines(report["runner"]["adaptations"]),
        *_named_exception_lines(report["namedExceptions"]),
    ]
    for suite in report["suites"]:
        lines += _suite_lines(suite)
    return "\n".join(lines).rstrip("\n") + "\n"


def _supplementary_lines(report: dict) -> list[str]:
    rows = []
    for suite in report["suites"]:
        counts = Counter(test["robotStatus"] for test in suite["tests"])
        rows.append([f"`{suite['id']}`", counts["PASS"], counts["FAIL"], counts["SKIP"]])
    return [
        "These diagnostic results are not part of the official pass count.",
        "",
        "## Raw Robot outcomes",
        "",
        *_table(["Suite", "Pass", "Fail", "Skip"], rows),
    ]


def write_reports(report: dict, json_path: Path, markdown_path: Path) -> None:
    for path, text in ((json_path, serialise_json(report)), (markdown_path, render_markdown(report))):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")


def _collect(
    suite, root: Path, vendor_robot_path: str, collected: list[CollectedTest],
    setup_failures: dict[str, tuple[KeywordEvidence, ...]],
) -> None:
    for test in suite.tests:
        relative = relative_source(test.parent, root)
        suite_setup_failed, keywords = keyword_evidence(test, setup_failures)
        collected.append(
            CollectedTest(
                id=f"{relative}::{test.name}",
                name=test.name,
                file=f"{vendor_robot_path}/{relative}",
                tags=[str(tag) for tag in test.tags],
                status=test.status,
                message=_failure_message(test.message),
                vacuous=test.status == "PASS" and passed_through_pass_execution(test),
                not_run=tuple(not_run_steps(test)),
                suite_setup_failed=suite_setup_failed,
                keywords=keywords,
            )
        )
    for child in suite.suites:
        _collect(child, root, vendor_robot_path, collected, setup_failures)


def _failure_message(message: str) -> str:
    """The first non-blank line of a Robot failure message (the parent's rule: first line only)."""
    return next((line.strip() for line in message.splitlines() if line.strip()), "")


def _suite_entry(
    suite_id: str, title: str, tests: list[CollectedTest], owner: dict[str, NamedException], stale: dict[str, list[str]]
) -> dict:
    entries = []
    for test in tests:
        exception = owner.get(test.id)
        real_pass = test.status == "PASS" and not test.vacuous
        if exception is not None and not real_pass and not matches_signature(test, exception):
            exception = None
        outcome, is_stale = classify_outcome(test.status, exception is not None, test.vacuous)
        if is_stale and exception is not None:
            stale.setdefault(exception.id, []).append(test.id)
        entries.append(
            {
                "id": test.id,
                "name": test.name,
                "file": test.file,
                "tags": test.tags,
                "robotStatus": test.status,
                "outcome": outcome,
                "exceptionId": exception.id if exception is not None else None,
                "message": "" if test.status == "PASS" and not test.vacuous else publishable_message(test.message),
            }
        )
    return {"id": suite_id, "title": title, "summary": _summarise(entries), "tests": entries}


def matches_signature(test: CollectedTest, exception: NamedException) -> bool:
    if (
        exception.id in DIFF_EXCEPTIONS
        or exception.id == MISSING_FIXTURE_EXCEPTION
        or exception.id in SYNTAX_ERROR_EXCEPTIONS
        or _failure_message(test.message) == DIFF_MESSAGE
        or any(line.strip() == DIFF_MESSAGE for keyword in test.keywords for line in keyword.message.splitlines())
    ):
        # A grouped Robot test may fail several assertions; the signature's count says how many, and each one
        # must carry its own proof of this exception.
        count = exception.signatures[test.id].count if exception.signatures else 1
        if (
            test.status != "FAIL" or test.suite_setup_failed or len(test.keywords) != count
            or any(keyword.proved_exception != exception.id for keyword in test.keywords)
        ):
            return False
    if exception.signatures is None:
        return True  # Single-test exceptions may omit a signature.
    signature = exception.signatures[test.id]
    if signature.status == "SKIP":
        return test.status == "SKIP" and not test.keywords and signature.message.fullmatch(test.message) is not None
    return (
        test.status == signature.status
        and test.suite_setup_failed == signature.suite_setup
        and len(test.keywords) == signature.count
        and all(
            keyword.keyword == signature.keyword
            and keyword.status == signature.status
            and (signature.context is None or signature.context in keyword.parents)
            and signature.message.fullmatch(_failure_message(keyword.message))
            for keyword in test.keywords
        )
    )


def _summarise(entries: list[dict]) -> dict:
    counts = Counter(entry["outcome"] for entry in entries)
    return {
        "total": len(entries),
        "passed": counts["pass"],
        "failed": counts["fail"],
        "namedExceptions": counts["named-exception"],
        "skipped": counts["skip"],
    }


def _exception_entry(exception: NamedException, stale_tests: list[str]) -> dict:
    entry = {
        "id": exception.id,
        "title": exception.title,
        "category": exception.category,
        "reason": exception.reason,
        "reference": exception.reference,
        "approval": exception.approval,
        "tests": list(exception.tests),
    }
    if stale_tests:
        entry["staleTests"] = stale_tests
    if exception.evidence:
        entry["evidence"] = exception.evidence
    if not exception.approved:
        entry["pending"] = True
    return entry


def has_pending_exceptions(report: dict) -> bool:
    """True when a named exception is proposed, not approved: the run is not accepted until it is decided."""
    return any(exception.get("pending") for exception in report["namedExceptions"])


def _cell(text: object) -> str:
    return str(text).replace("|", "\\|").replace("\r", " ").replace("\n", " ")


def _table(header: list[str], rows: list[list[object]]) -> list[str]:
    lines = ["| " + " | ".join(header) + " |", "| " + " | ".join("---" for _ in header) + " |"]
    lines += ["| " + " | ".join(_cell(value) for value in row) + " |" for row in rows]
    return [*lines, ""]


def _metadata_lines(report: dict) -> list[str]:
    server = report["server"]
    compatibility = server["compatibility"]
    compat_text = ", ".join(f"`{key}={value}`" for key, value in compatibility.items()) or "none"
    return [
        f"- CNF commit: `{report['cnf']['commit']}` ({report['cnf']['repository']}, profile {report['cnf']['profile']})",
        f"- Server commit: `{server['commit']}`",
        f"- Storage: {server['storage']}",
        f"- Tenancy: {server['tenancyMode']}, base URL template `{server['baseUrlTemplate']}`",
        f"- Authentication: {server['authentication']}",
        f"- AQL: {_aql_text(server)}",
        f"- Compatibility settings: {compat_text}",
        f"- Generated: {report['generatedAt']}",
        "",
    ]


def _aql_text(server: dict) -> str:
    return "enabled" if server["aqlEnabled"] else "disabled"


def _summary_lines(report: dict) -> list[str]:
    rows = [[s["title"] + f" (`{s['id']}`)", *_summary_columns(s["summary"])] for s in report["suites"]]
    rows.append(["**Total**", *_summary_columns(report["summary"])])
    return ["## Summary", "", *_table(["Suite", "Total", "Pass", "Named exception", "Skip", "Fail"], rows)]


def _summary_columns(summary: dict) -> list[int]:
    return [summary["total"], summary["passed"], summary["namedExceptions"], summary["skipped"], summary["failed"]]


def _runner_check_lines(checks: list[dict]) -> list[str]:
    rows = [[check["id"], check["status"], check["detail"]] for check in checks]
    return ["## Runner checks", "", *_table(["Check", "Status", "Detail"], rows)]


def _variant_lines(variants: list[dict]) -> list[str]:
    if not variants:
        return []
    lines = ["## Variant runs", "", "The same server commit, run again under another configuration.", ""]
    for variant in variants:
        server = variant["server"]
        compat = ", ".join(f"`{key}={value}`" for key, value in server["compatibility"].items()) or "none"
        checks = ", ".join(f"{check['id']} {check['status']}" for check in variant["runnerChecks"])
        lines += [
            f"### {variant['label']}",
            "",
            f"- Storage: {server['storage']}; AQL: {_aql_text(server)}; compatibility settings: {compat}",
            f"- Runner checks: {checks}",
            "",
            *_table(["Total", "Pass", "Named exception", "Skip", "Fail"], [_summary_columns(variant["summary"])]),
        ]
        if variant["identicalOutcomes"]:
            lines += ["Outcomes identical to the primary run.", ""]
        else:
            rows = [[f"`{test['id']}`", test["primary"] or "not run", test["variant"] or "not run"] for test in variant["differingTests"]]
            lines += [
                f"Outcomes differing from the primary run: {len(rows)}",
                "",
                *_table(["Test", "Primary", "Variant"], rows),
            ]
    return lines


def _adaptation_lines(adaptations: list[dict]) -> list[str]:
    lines = ["## Runner adaptations", ""]
    for adaptation in adaptations:
        lines.append(f"- **{adaptation['id']}**: {adaptation['description']}")
        if adaptation.get("evidence"):
            lines.append(f"  - Evidence: {adaptation['evidence']}")
        files = adaptation.get("files") or []
        if files:
            lines.append(f"  - Affected files ({len(files)}):")
            lines += [f"    - `{file}`" for file in files]
    return [*lines, ""]


def _named_exception_lines(exceptions: list[dict]) -> list[str]:
    lines = ["## Named exceptions", ""]
    if not exceptions:
        return [*lines, "None.", ""]
    for exception in exceptions:
        pending = bool(exception.get("pending"))
        lines += [
            f"### {exception['id']}: {exception['title']}" + (" (pending approval)" if pending else ""),
            "",
            f"- Category: {exception['category']}",
            f"- Approval: {exception['approval']}",
        ]
        if pending:
            lines.append(
                "- Pending: proposed, not approved. It classifies none of its tests (they keep their own outcome) "
                "and the run fails until it is approved or removed."
            )
        lines += [
            f"- Reason: {exception['reason']}",
            f"- Reference: {exception['reference']}",
        ]
        if exception.get("evidence"):
            lines.append(f"- Evidence: `{exception['evidence']}` (steps not run per test; checked against every run)")
        lines += [
            f"- Tests: {len(exception['tests'])}" if exception["tests"] else "- Tests: applies to the whole run",
        ]
        lines += [f"  - `{test}`" for test in exception["tests"]]
        stale = exception.get("staleTests") or []
        if stale:
            lines.append(f"- Stale (these tests now pass; remove them from the exception): {len(stale)}")
            lines += [f"  - `{test}`" for test in stale]
        lines.append("")
    return lines


def _suite_lines(suite: dict) -> list[str]:
    rows = []
    for test in suite["tests"]:
        file_name = test["file"].rsplit("/", 1)[-1]
        rows.append([file_name, test["name"], test["outcome"], test["exceptionId"] or "", test["message"]])
    return [
        f"## {suite['title']} (`{suite['id']}`)",
        "",
        *_table(["Test file", "Test name", "Outcome", "Exception", "Message"], rows),
    ]
