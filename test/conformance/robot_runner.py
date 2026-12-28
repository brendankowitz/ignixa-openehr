"""Running Robot Framework for one top-level CORE suite directory, in its own process."""

import os
import subprocess
import sys
from collections import Counter
from collections.abc import Mapping
from pathlib import Path

from robot.api import TestSuiteBuilder

from errors import ConformanceError
from ignixa_prerun import StripSutControl
from ignixa_tenants import AssignTenants
from robot_results import load_execution_result, test_ids
from tenant_evidence import modifier_errors

# Robot return codes: 0..249 = number of failed tests, 250 = 250 or more; 251 = help or version;
# 252 = invalid test data or command line; 253 = stopped by the user; 255 = unexpected internal error.
_FIRST_RUNNER_ERROR_RC = 252
_PRERUN_MODIFIERS = ("ignixa_prerun.StripSutControl", "ignixa_tenants.AssignTenants")
_CONSOLE_WIDTH = "120"
# Robot logs only the first 200 characters of an assigned value by default. aql_syntax_error.py reads a diagnostic
# position from the logged `${resp}`, which that cut can drop when REST's sub-second `seconds` prints long (up to 22
# characters). 512 keeps that whole 400 reply, headers included: 458 characters with the longest timing.
_MAX_ASSIGN_LENGTH = "512"
# OS and locale settings only; Python is launched by absolute path. Do not inherit database credentials,
# proxy settings, Python import overrides or Robot options.
_INHERITED_VARIABLES = frozenset(
    {"PATH", "PATHEXT", "SYSTEMROOT", "SYSTEMDRIVE", "WINDIR", "COMSPEC", "TEMP", "TMP", "TMPDIR",
     "LANG", "LC_ALL", "LC_CTYPE"}
)
# NO_PROXY=* makes requests (and urllib) bypass every proxy, and because the environment then names a proxy setting,
# urllib does not fall back to the Windows registry proxy either. Both spellings, for platforms where case matters.
_NO_PROXY = {"NO_PROXY": "*", "no_proxy": "*"}
_LISTED_IDS = 5
# Robot's `--loglevel LEVEL[:DEFAULT]`; the first part decides what output.xml records.
_RECORDED_LEVELS = ("TRACE", "DEBUG", "INFO")
_VISIBLE_LEVELS = ("TRACE", "DEBUG", "INFO", "WARN", "ERROR", "NONE")


def check_log_level(loglevel: str) -> None:
    """Refuse a Robot log level above INFO: vacuous-pass detection (the INFO message of a triggered `Pass Execution
    If`) and tenant evidence (the request lines logged at INFO and DEBUG) read messages that WARN, ERROR or NONE
    drop from output.xml, so such a run could not be judged."""
    level, _, visible = loglevel.upper().partition(":")
    if level not in _RECORDED_LEVELS or (visible and visible not in _VISIBLE_LEVELS):
        raise ConformanceError(
            f"--loglevel {loglevel!r}: vacuous-pass detection and tenant evidence need INFO or lower "
            f"(one of {', '.join(_RECORDED_LEVELS)}, optionally LEVEL:DEFAULT)."
        )


def results_dir(stage: Path, suite_id: str) -> Path:
    return stage / "results" / suite_id


def robot_command(conformance_dir: Path, stage: Path, suite_id: str, loglevel: str) -> list[str]:
    """The Robot command line. cwd must be the stage so `${EXECDIR}/robot/_resources/...` resolves."""
    return [
        sys.executable, "-m", "robot",
        "--outputdir", str(results_dir(stage, suite_id)),
        "--loglevel", loglevel,
        "--consolewidth", _CONSOLE_WIDTH,
        "--maxassignlength", _MAX_ASSIGN_LENGTH,
        "--pythonpath", str(conformance_dir),
        "--variablefile", str(conformance_dir / "ignixa_variables.py"),
        *[argument for modifier in _PRERUN_MODIFIERS for argument in ("--prerunmodifier", modifier)],
        str(stage / "robot" / suite_id),
    ]


def robot_child_environment(environment: Mapping[str, str], inherited: Mapping[str, str] | None = None) -> dict[str, str]:
    """Allowlisted OS settings, runner-supplied variables, and an explicit proxy bypass."""
    source = os.environ if inherited is None else inherited
    kept = {key: value for key, value in source.items() if key.upper() in _INHERITED_VARIABLES}
    return {**kept, **environment, **_NO_PROXY}


def staged_test_ids(robot_root: Path, suite_id: str, tenant_map: Path) -> list[str]:
    """Every test the staged suite defines, sorted, as Robot sees it after the runner's pre-run modifiers.

    StripSutControl runs in its no-logging mode here: this second application must not add to the run's removal log.
    """
    suite = TestSuiteBuilder().build(str(robot_root / suite_id))
    suite.visit(StripSutControl(record=False))
    suite.visit(AssignTenants(robot_root, tenant_map))
    return sorted(test_ids(suite, robot_root))


def check_result_inventory(expected: list[str], output_xml: Path, robot_root: Path, suite_id: str) -> None:
    """The results must hold exactly the staged tests: nothing filtered out, nothing extra."""
    compare_test_ids(suite_id, expected, test_ids(load_execution_result(output_xml).suite, robot_root), "the staged tests")


def compare_test_ids(suite_id: str, expected: list[str], actual: list[str], expected_source: str) -> None:
    """Raise ConformanceError naming missing and unexpected test ids unless both lists hold the same ids."""
    missing = sorted((Counter(expected) - Counter(actual)).elements())
    unexpected = sorted((Counter(actual) - Counter(expected)).elements())
    if missing or unexpected:
        parts = [f"{label} {len(ids)}: {', '.join(ids[:_LISTED_IDS])}" for label, ids in (("missing", missing), ("unexpected", unexpected)) if ids]
        raise ConformanceError(f"Robot results for suite {suite_id} do not match {expected_source}; {'; '.join(parts)}.")


def run_suite(conformance_dir: Path, stage: Path, suite_id: str, loglevel: str, environment: dict[str, str]) -> list[str]:
    """Run one suite directory; console output goes to <results>/console.txt. Returns the suite's verified test
    inventory (sorted test ids), which the run records in run.json.

    Raises ConformanceError for Robot's own errors (invalid data or command line, stopped, internal error), a failed
    pre-run modifier, or results that do not cover exactly the staged tests.
    """
    output_dir = results_dir(stage, suite_id)
    output_dir.mkdir(parents=True, exist_ok=True)
    with (output_dir / "console.txt").open("wb") as console:
        completed = subprocess.run(
            robot_command(conformance_dir, stage, suite_id, loglevel),
            cwd=stage, env=robot_child_environment({**environment, "IGNIXA_CNF_SUITE": suite_id}),
            stdout=console, stderr=subprocess.STDOUT, check=False,
        )
    if completed.returncode >= _FIRST_RUNNER_ERROR_RC:
        raise ConformanceError(
            f"Robot failed for suite {suite_id} with exit code {completed.returncode}; see {output_dir / 'console.txt'}."
        )
    problems = modifier_errors(output_dir / "output.xml")
    if problems:
        raise ConformanceError(f"A pre-run modifier failed for suite {suite_id}: {problems[0]}")
    robot_root = Path(environment["IGNIXA_CNF_ROBOT_ROOT"])
    expected = staged_test_ids(robot_root, suite_id, Path(environment["IGNIXA_CNF_TENANT_MAP"]))
    check_result_inventory(expected, output_dir / "output.xml", robot_root, suite_id)
    return expected
