#!/usr/bin/env python
"""Run the openEHR CNF Robot CORE conformance suites against the Ignixa openEHR server and write the report.

Usage: python test/conformance/run_cnf.py [options]    (see README.md)

The first run creates test/conformance/.venv and installs the pinned requirements; the script then re-runs itself
with that interpreter. Exit code: 0 all good, 1 test failures or a failed runner check, 2 runner or setup error.
"""

import argparse
import hashlib
import subprocess
import sys
from pathlib import Path

CONFORMANCE_DIR = Path(__file__).resolve().parent
VENV_DIR = CONFORMANCE_DIR / ".venv"
REQUIREMENTS = CONFORMANCE_DIR / "requirements.txt"
REQUIREMENTS_HASH = VENV_DIR / ".requirements.sha256"
EXIT_RUNNER_ERROR = 2
REQUIRED_PYTHON = (3, 12)


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--config", default=str(CONFORMANCE_DIR / "conformance.json"), help="runner configuration file")
    parser.add_argument("--suite", action="append", metavar="ID", help="run only this suite (repeatable)")
    parser.add_argument("--port", type=int, help="server port (default from the configuration, 8090)")
    parser.add_argument("--storage", choices=("InMemory", "SqlServer"), help="storage provider")
    parser.add_argument(
        "--sqlserver-env", default="IGNIXA_OPENEHR_CNF_SQLSERVER", metavar="VAR",
        help="environment variable holding the SQL Server connection string (never passed on the command line)",
    )
    parser.add_argument("--compat", action="append", default=[], metavar="KEY=VALUE", help="compatibility setting under OpenEhr: (repeatable)")
    parser.add_argument("--enable-aql", action="store_true", help="enable the server's AQL endpoints (OpenEhr:Api:Aql:Enabled)")
    parser.add_argument("--configuration", default="Release", choices=("Debug", "Release"), help="dotnet build configuration")
    parser.add_argument("--no-build", action="store_true", help="skip dotnet build")
    parser.add_argument("--no-layout-shim", action="store_true", help="disable adaptation RA-4")
    parser.add_argument("--keep-work", action="store_true", help="keep the staged robot tree under .work/<run-id>")
    parser.add_argument("--report-only", metavar="STAGE_DIR", help="rebuild the report from an existing run directory")
    parser.add_argument(
        "--variant", action="append", default=[], metavar="RUN_DIR",
        help="with --report-only: add this run directory as a labelled variant run (repeatable)",
    )
    parser.add_argument(
        "--write-evidence", metavar="EXCEPTION_ID",
        help="with --report-only: regenerate this named exception's NOT RUN evidence file from the run (no report)",
    )
    parser.add_argument("--loglevel", default="DEBUG", help="Robot log level (default DEBUG)")
    return parser.parse_args(argv)


class SetupError(Exception):
    """A bootstrap failure (virtual environment, package install, wrong Python); exit code 2."""


def requirements_digest(requirements: Path) -> str:
    return hashlib.sha256(requirements.read_bytes()).hexdigest()


def requirements_up_to_date(requirements: Path, hash_file: Path) -> bool:
    """True when the installed requirements are the current ones (the recorded SHA-256 matches the file)."""
    return hash_file.is_file() and hash_file.read_text(encoding="utf-8").strip() == requirements_digest(requirements)


def check_python_version(version: tuple[int, int]) -> None:
    if tuple(version[:2]) != REQUIRED_PYTHON:
        raise SetupError(f"Python {REQUIRED_PYTHON[0]}.{REQUIRED_PYTHON[1]} is required to create the virtual environment.")


def _inside_venv() -> bool:
    return Path(sys.prefix).resolve() == VENV_DIR.resolve()


def _venv_interpreter() -> Path:
    return VENV_DIR / ("Scripts/python.exe" if sys.platform == "win32" else "bin/python")


def ensure_environment() -> int | None:
    """Make the managed venv match requirements.txt and re-run this script with it.

    Returns None when this process already runs in an up-to-date venv, so the caller continues. Otherwise the
    venv is created or refreshed, the script is re-run with the venv interpreter, and that exit code is returned.
    The hash is checked on every start, including when the venv interpreter is invoked directly.
    """
    if _inside_venv() and requirements_up_to_date(REQUIREMENTS, REQUIREMENTS_HASH):
        return None
    if not _inside_venv():
        check_python_version(sys.version_info[:2])
        if not VENV_DIR.exists():
            print(f"Creating {VENV_DIR}", flush=True)
            _run([sys.executable, "-m", "venv", str(VENV_DIR)])
    interpreter = _venv_interpreter()
    if not requirements_up_to_date(REQUIREMENTS, REQUIREMENTS_HASH):
        _install_requirements(interpreter)
    return _relaunch(interpreter)


def _install_requirements(interpreter: Path) -> None:
    print("Installing requirements", flush=True)
    # --no-deps: requirements.txt is the complete pinned set. Some upstream packages declare bogus dependencies
    # (robotframework-jsonlibrary 0.3.1 requires tox==3.0.0, which conflicts with pytest).
    _run([str(interpreter), "-m", "pip", "install", "--no-deps", "-r", str(REQUIREMENTS)])
    REQUIREMENTS_HASH.write_text(requirements_digest(REQUIREMENTS) + "\n", encoding="utf-8")


def _relaunch(interpreter: Path) -> int:
    return subprocess.run([str(interpreter), str(Path(__file__).resolve()), *sys.argv[1:]], check=False).returncode


def _run(command: list[str]) -> None:
    completed = subprocess.run(command, check=False)
    if completed.returncode != 0:
        raise SetupError(f"{' '.join(command[:4])} failed with exit code {completed.returncode}")


def main(argv: list[str]) -> int:
    args = parse_args(argv)
    try:
        relaunched = ensure_environment()
        if relaunched is not None:
            return relaunched
        sys.path.insert(0, str(CONFORMANCE_DIR))
        from errors import ConformanceError
        from runner import execute

        try:
            return execute(args)
        except ConformanceError as error:
            return _fail(str(error))
    except (SetupError, OSError, subprocess.SubprocessError) as error:
        return _fail(f"{type(error).__name__}: {error}" if not isinstance(error, SetupError) else str(error))
    except KeyboardInterrupt:
        return _fail("interrupted")
    except Exception as error:  # noqa: BLE001 - any other setup or runner defect is exit 2, never exit 1 (test failures)
        return _fail(f"unexpected {type(error).__name__}: {error}")


def _fail(message: str) -> int:
    print(f"error: {message}", file=sys.stderr)
    return EXIT_RUNNER_ERROR


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
