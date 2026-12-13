"""run.json: everything the report needs about a run, persisted when the run happens.

`--report-only` rebuilds the report from this file and the Robot results, never from the current configuration, so a
report regenerated later (for example after editing named-exceptions.json) still describes the run that produced it.
"""

import json
from pathlib import Path

from errors import ConformanceError
from report import CollectedTest, ReportInput

SCHEMA_VERSION = "1.0"
_SECTIONS = ("generatedAt", "cnf", "server", "runner", "tenants", "suites", "runnerChecks")


def build_run_metadata(inp: ReportInput, first_tenant_id: int, tenant_count: int) -> dict:
    """The persisted form of a run's ReportInput (test results are not included: they live in output.xml)."""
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
        "tenants": {"firstId": first_tenant_id, "count": tenant_count},
        "suites": [{"id": suite_id, "title": title} for suite_id, title, _ in inp.suites],
        "runnerChecks": inp.runner_checks,
    }


def load_run_metadata(path: Path) -> dict:
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as error:
        raise ConformanceError(f"Cannot read {path} (is it a completed run directory?): {error}") from error
    try:
        meta = json.loads(text)
    except json.JSONDecodeError as error:
        raise ConformanceError(f"{path} is not valid JSON: {error}") from error
    if not isinstance(meta, dict) or meta.get("schemaVersion") != SCHEMA_VERSION:
        raise ConformanceError(f"{path}: run metadata predates schema 1; re-run the suite.")
    for section in _SECTIONS:
        if section not in meta:
            raise ConformanceError(f"{path}: section {section!r} is missing.")
    return meta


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
