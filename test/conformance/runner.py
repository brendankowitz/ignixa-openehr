"""Orchestration of one conformance run: stage, build, start the server, check, run Robot per suite, report."""

import argparse
import json
import os
import platform
import re
import shutil
import subprocess
from collections import Counter
from dataclasses import replace
from datetime import datetime, timezone
from hashlib import sha256
from pathlib import Path

from robot.version import get_version as robot_version

from adaptations import build_adaptations, count_prerun_removals
from conformance_config import RunnerConfig, apply_overrides, build_server_environment, load_config, parse_compat_overrides
from errors import ConformanceError
from evidence import check_not_run_evidence, load_not_run_evidence, not_run_evidence, write_not_run_evidence
from layout_shim import ShimPlan, apply_layout_shim, plan_layout_shim
from named_exceptions import NamedException, exception_tests_not_run, load_named_exceptions
from report import (
    CollectedTest,
    ReportInput,
    assemble_report,
    collect_tests,
    count_withheld,
    has_pending_exceptions,
    variant_entry,
    with_variants,
    write_reports,
)
from robot_runner import check_log_level, compare_test_ids, results_dir, run_suite
from run_metadata import build_run_metadata, load_run_metadata, report_input_from_metadata, suite_ids
from query_suite import QUERY_SUITE, prepare_query_suite
from runner_checks import check_tenant_zero_unreachable, check_tenants_empty
from server import ServerProcess, build_web_project, locate_web_dll
from staging import (
    assign_tenants,
    check_planned_path_lengths,
    check_staged_path_lengths,
    find_leaf_files,
    first_tenant_id,
    new_run_id,
    overlay_data,
    stage_robot_tree,
)
from tenant_evidence import check_tenant_isolation, merge_observations, observe_requests

CONFORMANCE_DIR = Path(__file__).resolve().parent
REPO_ROOT = CONFORMANCE_DIR.parent.parent
RUN_METADATA = "run.json"
EXIT_OK, EXIT_TEST_FAILURES = 0, 1
_TOP_MESSAGES = 5
_CANONICAL_CONFIG = {"CORE": "conformance.json", "STANDARD": "standard.json"}


def _canonical_inputs(profile: str) -> dict:
    filename = _CANONICAL_CONFIG.get(profile)
    if filename is None:
        raise ConformanceError(f"No committed canonical configuration for profile {profile!r}.")
    return json.loads(_git("show", f"HEAD:test/conformance/{filename}"))


def _matches_canonical(
    canonical: dict, vendor_root: object, overlays: object, compatibility: object, named_exceptions: object,
) -> bool:
    """Official evidence needs the committed inputs and the committed exceptions registry (it classifies failures)."""
    return (
        vendor_root == canonical["vendorRoot"]
        and overlays == canonical["overlays"]
        and compatibility == canonical["compatibility"]
        and named_exceptions == canonical["namedExceptions"]
    )


def _normalize_line_endings(contents: bytes) -> bytes:
    return contents.replace(b"\r\n", b"\n")


def _registry_digest(contents: bytes) -> str:
    return sha256(_normalize_line_endings(contents)).hexdigest()


def _input_snapshot(relative_path: str, label: str, *, official: bool) -> bytes:
    path = REPO_ROOT / relative_path
    try:
        contents = path.read_bytes()
    except OSError as error:
        raise ConformanceError(f"Cannot read {label} {path}: {error}") from error
    if official:
        try:
            committed = _git_output("cat-file", "blob", f"HEAD:{relative_path}")
        except ConformanceError as error:
            raise ConformanceError(f"{label} {relative_path} is not committed at HEAD.") from error
        if _normalize_line_endings(contents) != _normalize_line_endings(committed):
            raise ConformanceError(f"{label} differs from HEAD: {relative_path}; commit it before official reporting.")
    return contents


def _check_stage(config: RunnerConfig, metadata: dict, registry_digest: str) -> None:
    profile = metadata["cnf"]["profile"]
    if profile != config.profile:
        raise ConformanceError(f"Stage profile {profile!r} does not match reporting profile {config.profile!r}.")
    if config.supplementary:
        return
    commit = metadata["server"].get("commit")
    if isinstance(commit, str) and commit.endswith("-dirty"):
        raise ConformanceError("Official evidence cannot use a dirty server build; re-run from a clean checkout.")
    if metadata.get("supplementary"):
        raise ConformanceError("A supplementary stage requires a supplementary reporting configuration.")
    if "overlays" not in metadata["cnf"]:
        raise ConformanceError("Stage lacks overlay provenance; re-run the suite for official evidence.")
    canonical = _canonical_inputs(profile)
    if metadata["cnf"].get("commit") != canonical["cnfCommit"]:
        raise ConformanceError("Stage CNF commit differs from the committed profile.")
    if not _matches_canonical(
        canonical, metadata["cnf"].get("vendorPath"),
        metadata["cnf"]["overlays"], metadata["server"].get("compatibility"), config.named_exceptions,
    ):
        raise ConformanceError("Stage inputs differ from the committed profile; use a supplementary reporting configuration.")
    if not isinstance(commit, str) or not re.fullmatch(r"(?:[0-9a-f]{40}|[0-9a-f]{64})", commit):
        raise ConformanceError("Stage server commit must be a complete Git commit ID.")
    try:
        resolved = _git("rev-parse", "--verify", f"{commit}^{{commit}}")
    except ConformanceError as error:
        raise ConformanceError(
            f"Stage server commit {commit} is unavailable; fetch the branch or pull request head that contains it."
        ) from error
    if resolved != commit:
        raise ConformanceError("Stage server commit must identify a commit object directly.")
    if "registrySha256" in metadata:
        stage_digest = metadata["registrySha256"]
        if not isinstance(stage_digest, str) or not re.fullmatch(r"[0-9a-f]{64}", stage_digest):
            raise ConformanceError("Stage named exceptions registry digest is invalid.")
    else:
        stage_digest = _registry_digest(_git_output("cat-file", "blob", f"{commit}:{config.named_exceptions}"))
    if stage_digest != registry_digest:
        _announce("The committed named exceptions registry differs from the one recorded for the stage; reclassifying with HEAD.")


def execute(args: argparse.Namespace) -> int:
    """Run (or, with --report-only, re-report) and return the process exit code; ConformanceError means exit 2.

    With --variant (only with --report-only), each variant run directory is validated like the primary one and
    classified with the same named exceptions, all before any report is written; a failing outcome or runner check
    in a variant also makes the exit code 1.
    """
    check_log_level(args.loglevel)
    if args.variant and not args.report_only:
        raise ConformanceError("--variant is valid only together with --report-only <primary run directory>.")
    if args.write_evidence and (not args.report_only or args.variant):
        raise ConformanceError("--write-evidence is valid only together with --report-only <run directory>, without --variant.")
    config = _effective_config(args)
    if config.supplementary and (args.variant or args.write_evidence):
        raise ConformanceError("Supplementary runs cannot be used with --variant or --write-evidence.")
    if config.supplementary and any(
        not Path(path).name.startswith("conformance-supplementary-")
        for path in (config.report_json, config.report_markdown)
    ):
        raise ConformanceError("Supplementary output filenames must start with conformance-supplementary-.")
    registry = _input_snapshot(config.named_exceptions, "Named exceptions registry", official=not config.supplementary)
    registry_digest = _registry_digest(registry)
    exceptions = load_named_exceptions(REPO_ROOT / config.named_exceptions, registry)
    if args.write_evidence:
        return _write_evidence(config, Path(args.report_only).resolve(), args.write_evidence, exceptions, registry_digest)
    if args.report_only:
        stage = Path(args.report_only).resolve()
    else:
        stage = _run(config, set(_select_suites(config, args.suite)), args, registry_digest)
    metadata = load_run_metadata(stage / RUN_METADATA)
    primary = _build_report(config, metadata, stage, exceptions, registry_digest)
    variants = [variant_entry(primary, _variant_report(config, Path(path), exceptions, registry_digest)) for path in args.variant]
    report = with_variants(primary, variants)
    write_reports(report, REPO_ROOT / config.report_json, REPO_ROOT / config.report_markdown)
    _print_summary(report, stage, REPO_ROOT / config.report_json, exceptions, set(suite_ids(metadata)))
    if not args.report_only and not args.keep_work:
        shutil.rmtree(stage / "robot")
    failed = any(_failed(result) for result in (report, *variants)) or has_pending_exceptions(report)
    return EXIT_TEST_FAILURES if failed else EXIT_OK


def _variant_report(config: RunnerConfig, path: Path, exceptions: list[NamedException], registry_digest: str) -> dict:
    stage = path.resolve()
    return _build_report(config, load_run_metadata(stage / RUN_METADATA), stage, exceptions, registry_digest)


def _failed(result: dict) -> bool:
    """A report or variant entry fails when a test has outcome `fail` or a runner check did not pass."""
    return result["summary"]["failed"] > 0 or any(check["status"] != "PASS" for check in result["runnerChecks"])


def _effective_config(args: argparse.Namespace) -> RunnerConfig:
    config = apply_overrides(
        load_config(Path(args.config)),
        port=args.port, storage=args.storage, compatibility=parse_compat_overrides(args.compat),
        aql_enabled=True if args.enable_aql else None,
    )
    if not config.supplementary and not _matches_canonical(
        _canonical_inputs(config.profile), config.vendor_root, list(config.overlays), config.compatibility,
        config.named_exceptions,
    ):
        config = replace(config, supplementary=True)
    return config


def _select_suites(config: RunnerConfig, requested: list[str] | None) -> list[str]:
    known = [suite.id for suite in config.suites]
    if not requested:
        return known
    unknown = [suite_id for suite_id in requested if suite_id not in known]
    if unknown:
        raise ConformanceError(f"Unknown suite(s) {unknown}; configured suites: {sorted(known)}.")
    return [suite_id for suite_id in known if suite_id in requested]


def _run(config: RunnerConfig, suites_in_run: set[str], args: argparse.Namespace, registry_digest: str) -> Path:
    now = datetime.now(timezone.utc)
    stage = CONFORMANCE_DIR / ".work" / new_run_id(now)
    if stage.exists():
        raise ConformanceError(f"Run directory {stage} already exists; wait a second and retry.")
    robot_root, shim_plan = _stage(config, stage, shim_enabled=not args.no_layout_shim)

    leaves = find_leaf_files(robot_root, [suite.id for suite in config.suites])
    first_id = first_tenant_id(config.storage, len(leaves))
    tenants = assign_tenants(leaves, first_id)
    server_url = f"http://127.0.0.1:{config.port}"
    base_urls = {
        file: server_url + config.base_path_template.replace("{tenantId}", str(tenant)) for file, tenant in tenants.items()
    }
    (stage / "tenants.json").write_text(json.dumps(base_urls, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    _announce(f"Staged {stage} ({len(tenants)} leaf suite files, tenants {first_id}..{first_id + len(tenants) - 1})")

    project = REPO_ROOT / config.web_project
    if not args.no_build:
        _announce(f"Building {project.name} ({args.configuration})")
        build_web_project(project, args.configuration)
    dll = locate_web_dll(project, args.configuration)
    settings = build_server_environment(
        config, sorted(tenants.values()), _sqlserver_connection(config, args.sqlserver_env)
    )

    checks: list[dict] = []
    with ServerProcess(dll, settings, config.port, stage / "server.log") as server:
        server.wait_until_ready(config.base_path_template.replace("{tenantId}", str(first_id)) + "/", config.ready_timeout_seconds)
        _announce(f"Server ready on {server_url}")
        if config.storage == "SqlServer":
            check_tenants_empty(server_url, config.base_path_template, sorted(tenants.values()))
            _announce(f"Tenant range {first_id}..{first_id + len(tenants) - 1} is empty")
        checks.append(check_tenant_zero_unreachable(server_url, config.base_path_template, first_id))
        environment = _robot_environment(config, stage, robot_root)
        inventories: dict[str, list[str]] = {}
        for suite in config.suites:
            if suite.id in suites_in_run:
                _announce(f"Running {suite.id}")
                inventories[suite.id] = run_suite(CONFORMANCE_DIR, stage, suite.id, args.loglevel, environment)
    _announce("Server stopped")

    expected = {file: tenant for file, tenant in tenants.items() if file.split("/", 1)[0] in suites_in_run}
    observation = merge_observations(
        [
            observe_requests(results_dir(stage, suite_id) / "output.xml", robot_root, server_url, config.base_path_template)
            for suite_id in sorted(suites_in_run)
        ]
    )
    checks.append(check_tenant_isolation(expected, observation))
    inp = _run_input(config, shim_plan, checks, suites_in_run, len(tenants), first_id, _read_lines(stage / "prerun.log"))
    metadata = build_run_metadata(inp, first_id, len(tenants), args.loglevel, inventories, overlays=config.overlays)
    metadata["registrySha256"] = registry_digest
    if config.supplementary:
        metadata["supplementary"] = True
    (stage / RUN_METADATA).write_text(
        json.dumps(metadata, indent=2) + "\n",
        encoding="utf-8",
    )
    return stage


def _run_input(
    config: RunnerConfig,
    shim_plan: ShimPlan | None,
    checks: list[dict],
    suites_in_run: set[str],
    tenant_count: int,
    first_id: int,
    prerun_log: list[str],
) -> ReportInput:
    """Everything the report needs about this run, captured now (run.json), not at report time."""
    adaptations = build_adaptations(
        config.cnf_repository, config.cnf_commit, shim_plan, tenant_count, first_id, count_prerun_removals(prerun_log)
    )
    if QUERY_SUITE in suites_in_run:
        adaptations.append({
            "id": "RA-5",
            "description": "AQL suite seeds its leaf tenants over HTTP using staged upstream data and blueprints; "
            "EHRbase dump and restore are disabled and its dump-only cleanup case is explicitly skipped.",
        })
    return ReportInput(
        generated_at=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        cnf_repository=config.cnf_repository,
        cnf_commit=config.cnf_commit,
        vendor_path=config.vendor_root,
        profile=config.profile,
        server_commit=_server_commit(),
        storage=config.storage,
        tenancy_mode="MultiTenant",
        base_url_template=config.base_path_template,
        authentication="LocalDemo",
        aql_enabled=config.aql_enabled,
        compatibility=dict(config.compatibility),
        python=platform.python_version(),
        robot_framework=robot_version(),
        adaptations=adaptations,
        runner_checks=checks,
        suites=[(suite.id, suite.title, []) for suite in config.suites if suite.id in suites_in_run],
    )


def _stage(config: RunnerConfig, stage: Path, shim_enabled: bool) -> tuple[Path, ShimPlan | None]:
    vendor_robot = REPO_ROOT / config.vendor_root / "robot"
    overlay_roots = [REPO_ROOT / overlay for overlay in config.overlays]
    # Preflight on the planned paths: fail before copying a single file.
    check_planned_path_lengths(stage, vendor_robot, overlay_roots)
    stage.parent.mkdir(parents=True, exist_ok=True)
    stage.mkdir()
    robot_root = stage_robot_tree(vendor_robot, stage)
    _announce(f"Overlaid {overlay_data(overlay_roots, robot_root / '_resources' / 'test_data_sets')} test data files")
    if any(suite.id == QUERY_SUITE for suite in config.suites):
        prepare_query_suite(robot_root)
    plan = None
    if shim_enabled:
        plan = plan_layout_shim(robot_root, [suite.id for suite in config.suites], config.layout_shim_allowed_suites)
        apply_layout_shim(robot_root, plan)
        for unresolved in plan.unresolved:
            _announce(f"warning: import not shimmed: {unresolved.file}: {unresolved.resource} ({unresolved.reason})")
    _announce(f"Longest staged path: {check_staged_path_lengths(stage)} characters")
    return robot_root, plan


def _robot_environment(config: RunnerConfig, stage: Path, robot_root: Path) -> dict[str, str]:
    return {
        "IGNIXA_CNF_STAGE": str(stage),
        "IGNIXA_CNF_SYSTEM_ID": config.system_id,
        "IGNIXA_CNF_TENANT_MAP": str(stage / "tenants.json"),
        "IGNIXA_CNF_ROBOT_ROOT": str(robot_root),
        "IGNIXA_CNF_PRERUN_LOG": str(stage / "prerun.log"),
    }


def _sqlserver_connection(config: RunnerConfig, variable_name: str) -> str | None:
    if config.storage != "SqlServer":
        return None
    value = os.environ.get(variable_name)
    if not value:
        raise ConformanceError(f"Storage SqlServer needs a connection string in the environment variable {variable_name}.")
    return value


def _build_report(config: RunnerConfig, metadata: dict, stage: Path, exceptions: list[NamedException], registry_digest: str) -> dict:
    """Build the report from run.json and Robot results after validating eligibility against the committed profile.

    Each recorded test inventory must match output.xml exactly, even after robot/ is deleted. For each named exception
    claimed by a result, any registered NOT RUN evidence must also match before the report can be written.
    """
    _check_stage(config, metadata, registry_digest)
    suites = _collect_suites(metadata, stage)
    report = assemble_report(
        report_input_from_metadata(metadata, suites),
        exceptions,
        configured_suites={suite.id for suite in config.suites},
        suites_in_run=set(suite_ids(metadata)),
    )
    tests = {test.id: test for _, _, suite_tests in suites for test in suite_tests}

    def read_evidence(path: Path) -> dict[str, list[str]]:
        relative_path = path.relative_to(REPO_ROOT).as_posix()
        contents = _input_snapshot(relative_path, "Named-exception evidence", official=not config.supplementary)
        return load_not_run_evidence(path, contents)

    check_not_run_evidence(exceptions, tests, set(suite_ids(metadata)), REPO_ROOT, read_evidence)
    if config.supplementary:
        report["supplementary"] = True
    return report


def _collect_suites(metadata: dict, stage: Path) -> list[tuple[str, str, list[CollectedTest]]]:
    vendor_robot = f"{metadata['cnf']['vendorPath']}/robot"
    suites: list[tuple[str, str, list[CollectedTest]]] = []
    for suite in metadata["suites"]:
        output = results_dir(stage, suite["id"]) / "output.xml"
        tests = collect_tests(output, stage / "robot", vendor_robot)
        if not tests:
            raise ConformanceError(f"{output} has no test results for suite {suite['id']}; the run is incomplete.")
        compare_test_ids(suite["id"], suite["tests"], [test.id for test in tests], "the inventory recorded in run.json")
        suites.append((suite["id"], suite["title"], tests))
    return suites


def _write_evidence(
    config: RunnerConfig, stage: Path, exception_id: str, exceptions: list[NamedException], registry_digest: str,
) -> int:
    """--write-evidence: regenerate one exception's NOT RUN evidence file from a validated run; no report."""
    exception = next((e for e in exceptions if e.id == exception_id), None)
    if exception is None:
        raise ConformanceError(f"--write-evidence: no named exception {exception_id}.")
    if exception.evidence is None:
        raise ConformanceError(f"--write-evidence: named exception {exception_id} has no 'evidence' path.")
    metadata = load_run_metadata(stage / RUN_METADATA)
    _check_stage(config, metadata, registry_digest)
    suites = _collect_suites(metadata, stage)
    document = not_run_evidence(exception, {test.id: test for _, _, tests in suites for test in tests})
    write_not_run_evidence(REPO_ROOT / exception.evidence, document)
    _announce(f"Wrote {exception.evidence}: {len(document)} tests, {sum(len(s) for s in document.values())} steps not run")
    return EXIT_OK


def _server_commit() -> str:
    head = _git("rev-parse", "HEAD")
    return head + ("-dirty" if _git("status", "--porcelain", "--untracked-files=no") else "")


def _git(*arguments: str) -> str:
    return _git_output(*arguments).decode("utf-8").strip()


def _git_output(*arguments: str) -> bytes:
    completed = subprocess.run(
        ["git", "-c", "core.longpaths=true", *arguments], cwd=REPO_ROOT, capture_output=True, check=False
    )
    if completed.returncode != 0:
        raise ConformanceError(f"git {' '.join(arguments)} failed: {completed.stderr.decode(errors='replace').strip()}")
    return completed.stdout


def _read_lines(path: Path) -> list[str]:
    return path.read_text(encoding="utf-8").splitlines() if path.is_file() else []


def _announce(message: str) -> None:
    print(message, flush=True)


def _print_summary(
    report: dict, stage: Path, json_path: Path, exceptions: list[NamedException], suites_in_run: set[str]
) -> None:
    _announce("")
    for suite in report["suites"]:
        _announce(f"{suite['id']}: {_counts(suite['summary'])}")
        failing = Counter(test["message"] for test in suite["tests"] if test["outcome"] == "fail")
        for message, count in failing.most_common(_TOP_MESSAGES):
            _announce(f"    {count} x {message}")
    _announce(f"TOTAL: {_counts(report['summary'])}")
    _announce(f"Failure messages withheld (not a recognised safe shape): {count_withheld(report)}")
    for check in report["runnerChecks"]:
        _announce(f"runner check {check['id']}: {check['status']}")
    skipped = exception_tests_not_run(exceptions, suites_in_run)
    if skipped:
        _announce(f"note: {len(skipped)} named-exception test id(s) belong to suites that did not run and were not checked")
    for exception in report["namedExceptions"]:
        if exception.get("pending"):
            _announce(
                f"warning: {exception['id']} is proposed, not approved: it classifies none of its tests and the run fails"
            )
        for test in exception.get("staleTests", []):
            _announce(f"warning: {exception['id']} lists a test that now passes (stale): {test}")
    for variant in report.get("variants", []):
        checks = ", ".join(f"{check['id']} {check['status']}" for check in variant["runnerChecks"])
        comparison = (
            "outcomes identical to the primary run"
            if variant["identicalOutcomes"]
            else f"{len(variant['differingTests'])} test outcome(s) differ from the primary run"
        )
        _announce(f"variant {variant['label']}: {_counts(variant['summary'])}; {checks}; {comparison}")
    _announce(f"Report: {json_path}")
    _announce(f"Logs: {stage / 'results'}")


def _counts(summary: dict) -> str:
    return (
        f"{summary['total']} tests, {summary['passed']} pass, {summary['namedExceptions']} named exception, "
        f"{summary['skipped']} skip, {summary['failed']} fail"
    )
