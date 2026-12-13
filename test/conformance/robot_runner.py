"""Running Robot Framework for one top-level CORE suite directory, in its own process."""

import os
import subprocess
import sys
from pathlib import Path

from errors import ConformanceError
from tenant_evidence import modifier_errors

# Robot return codes: 0..249 = number of failed tests, 250 = 250 or more; 251 = help or version;
# 252 = invalid test data or command line; 253 = stopped by the user; 255 = unexpected internal error.
_FIRST_RUNNER_ERROR_RC = 252
_PRERUN_MODIFIERS = ("ignixa_prerun.StripSutControl", "ignixa_tenants.AssignTenants")
_CONSOLE_WIDTH = "120"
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
        "--pythonpath", str(conformance_dir),
        "--variablefile", str(conformance_dir / "ignixa_variables.py"),
        *[argument for modifier in _PRERUN_MODIFIERS for argument in ("--prerunmodifier", modifier)],
        str(stage / "robot" / suite_id),
    ]


def run_suite(conformance_dir: Path, stage: Path, suite_id: str, loglevel: str, environment: dict[str, str]) -> int:
    """Run one suite directory; console output goes to <results>/console.txt. Returns Robot's exit code.

    Raises ConformanceError for Robot's own errors (invalid data or command line, stopped, internal error).
    """
    output_dir = results_dir(stage, suite_id)
    output_dir.mkdir(parents=True, exist_ok=True)
    with (output_dir / "console.txt").open("wb") as console:
        completed = subprocess.run(
            robot_command(conformance_dir, stage, suite_id, loglevel),
            cwd=stage, env={**os.environ, **environment}, stdout=console, stderr=subprocess.STDOUT, check=False,
        )
    if completed.returncode >= _FIRST_RUNNER_ERROR_RC:
        raise ConformanceError(
            f"Robot failed for suite {suite_id} with exit code {completed.returncode}; see {output_dir / 'console.txt'}."
        )
    problems = modifier_errors(output_dir / "output.xml")
    if problems:
        raise ConformanceError(f"A pre-run modifier failed for suite {suite_id}: {problems[0]}")
    return completed.returncode
