"""run.json: everything the report needs about a run, persisted when the run happens.

`--report-only` rebuilds the report from this file and the Robot results, never from the current configuration, so a
report regenerated later (for example after editing named-exceptions.json) still describes the run that produced it.
"""

import json
from collections import Counter
from pathlib import Path

from errors import ConformanceError
from report import CollectedTest, ReportInput
from robot_runner import check_log_level
from runner_checks import TENANT_ZERO_CHECK_ID
from tenant_evidence import TENANT_ISOLATION_CHECK_ID

SCHEMA_VERSION = "1.1"  # 1.1: each suite records its exact test inventory
_SECTIONS = ("generatedAt", "cnf", "server", "runner", "tenants", "suites", "runnerChecks")
_PREDATES_SCHEMA = f"run metadata predates schema {SCHEMA_VERSION}; re-run the suite."
# Every run records exactly one result for each of these checks; a report without them is not evidence.
REQUIRED_RUNNER_CHECKS = (TENANT_ZERO_CHECK_ID, TENANT_ISOLATION_CHECK_ID)
_CHECK_STATUSES = ("PASS", "FAIL")


def build_run_metadata(
    inp: ReportInput, first_tenant_id: int, tenant_count: int, robot_log_level: str, inventories: dict[str, list[str]]
) -> dict:
    """The persisted form of a run's ReportInput (test results are not included: they live in output.xml), plus the
    Robot log level the results were recorded at and each suite's verified test inventory (sorted test ids), which
    --report-only compares output.xml with. Both are run metadata only; the public report is unchanged."""
    return {
        "schemaVersion": SCHEMA_VERSION,
        "generatedAt": inp.generated_at,
        "robotLogLevel": robot_log_level,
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
        "tenants": {"firstId": first_tenant_id, "count": tenant_count},
        "suites": [
            {"id": suite_id, "title": title, "tests": sorted(inventories[suite_id])} for suite_id, title, _ in inp.suites
        ],
        "runnerChecks": inp.runner_checks,
    }


def load_run_metadata(path: Path) -> dict:
    """Read run.json and refuse incomplete evidence: an older schema or no log level, no or duplicate suites, or
    runner checks that are missing, repeated, unknown or malformed."""
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as error:
        raise ConformanceError(f"Cannot read {path} (is it a completed run directory?): {error}") from error
    try:
        meta = json.loads(text)
    except json.JSONDecodeError as error:
        raise ConformanceError(f"{path} is not valid JSON: {error}") from error
    if not isinstance(meta, dict) or meta.get("schemaVersion") != SCHEMA_VERSION or "robotLogLevel" not in meta:
        raise ConformanceError(f"{path}: {_PREDATES_SCHEMA}")
    for section in _SECTIONS:
        if section not in meta:
            raise ConformanceError(f"{path}: section {section!r} is missing.")
    level = meta["robotLogLevel"]
    check_log_level(level if isinstance(level, str) else repr(level))
    _check_suites(path, meta["suites"])
    _check_runner_checks(path, meta["runnerChecks"])
    return meta


def _check_suites(path: Path, suites: object) -> None:
    if not isinstance(suites, list) or not suites:
        raise ConformanceError(f"{path}: 'suites' must list at least one suite that ran.")
    for suite in suites:
        if not (isinstance(suite, dict) and all(isinstance(suite.get(k), str) and suite[k] for k in ("id", "title"))):
            raise ConformanceError(f"{path}: every entry of 'suites' needs a non-empty id and title.")
    repeated = sorted(suite_id for suite_id, count in Counter(s["id"] for s in suites).items() if count > 1)
    if repeated:
        raise ConformanceError(f"{path}: suite {repeated[0]!r} is listed more than once.")
    for suite in suites:
        tests = suite.get("tests")
        if not (isinstance(tests, list) and tests and all(isinstance(t, str) and t for t in tests)):
            raise ConformanceError(f"{path}: suite {suite['id']!r} has no valid test inventory (a non-empty list of test ids).")
        if len(set(tests)) != len(tests):
            raise ConformanceError(f"{path}: the test inventory of suite {suite['id']!r} repeats a test id.")


def _check_runner_checks(path: Path, checks: object) -> None:
    if not isinstance(checks, list) or not all(isinstance(check, dict) for check in checks):
        raise ConformanceError(f"{path}: 'runnerChecks' must be a list of check results.")
    counts = Counter(check.get("id") for check in checks)
    for check_id in REQUIRED_RUNNER_CHECKS:
        if counts[check_id] != 1:
            raise ConformanceError(f"{path}: runner check {check_id!r} has {counts[check_id]} results, expected exactly 1.")
    unknown = sorted(str(check_id) for check_id in counts if check_id not in REQUIRED_RUNNER_CHECKS)
    if unknown:
        raise ConformanceError(f"{path}: unknown runner check {unknown[0]!r}.")
    for check in checks:
        if check.get("status") not in _CHECK_STATUSES:
            raise ConformanceError(f"{path}: runner check {check['id']!r} has status {check.get('status')!r}, expected PASS or FAIL.")
        if not isinstance(check.get("detail"), str):
            raise ConformanceError(f"{path}: runner check {check['id']!r} needs a text detail.")


def suite_ids(meta: dict) -> list[str]:
    return [suite["id"] for suite in meta["suites"]]


def report_input_from_metadata(meta: dict, suites: list[tuple[str, str, list[CollectedTest]]]) -> ReportInput:
    cnf, server, runner = meta["cnf"], meta["server"], meta["runner"]
    return ReportInput(
        generated_at=meta["generatedAt"],
        cnf_repository=cnf["repository"],
        cnf_commit=cnf["commit"],
        vendor_path=cnf["vendorPath"],
        profile=cnf["profile"],
        server_commit=server["commit"],
        storage=server["storage"],
        tenancy_mode=server["tenancyMode"],
        base_url_template=server["baseUrlTemplate"],
        authentication=server["authentication"],
        aql_enabled=server["aqlEnabled"],
        compatibility=server["compatibility"],
        python=runner["python"],
        robot_framework=runner["robotFramework"],
        adaptations=runner["adaptations"],
        runner_checks=meta["runnerChecks"],
        suites=suites,
    )
