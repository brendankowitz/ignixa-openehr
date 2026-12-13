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
    parser.add_argument("--configuration", default="Release", choices=("Debug", "Release"), help="dotnet build configuration")
    parser.add_argument("--no-build", action="store_true", help="skip dotnet build")
    parser.add_argument("--no-layout-shim", action="store_true", help="disable adaptation RA-4")
    parser.add_argument("--keep-work", action="store_true", help="keep the staged robot tree under .work/<run-id>")
    parser.add_argument("--report-only", metavar="STAGE_DIR", help="rebuild the report from an existing run directory")
    parser.add_argument("--loglevel", default="DEBUG", help="Robot log level (default DEBUG)")
    return parser.parse_args(argv)


def ensure_venv() -> int | None:
    """Create/refresh the venv and re-run this script with its interpreter. None means: already inside the venv."""
    if Path(sys.prefix).resolve() == VENV_DIR.resolve():
        return None
    if sys.version_info[:2] != REQUIRED_PYTHON:
        raise SystemExit(f"error: Python {REQUIRED_PYTHON[0]}.{REQUIRED_PYTHON[1]} is required to create the virtual environment.")
    if not VENV_DIR.exists():
        print(f"Creating {VENV_DIR}", flush=True)
        _run([sys.executable, "-m", "venv", str(VENV_DIR)])
    interpreter = VENV_DIR / ("Scripts/python.exe" if sys.platform == "win32" else "bin/python")
    digest = hashlib.sha256(REQUIREMENTS.read_bytes()).hexdigest()
    if not REQUIREMENTS_HASH.is_file() or REQUIREMENTS_HASH.read_text(encoding="utf-8").strip() != digest:
        print("Installing requirements", flush=True)
        _run([str(interpreter), "-m", "pip", "install", "-r", str(REQUIREMENTS)])
        REQUIREMENTS_HASH.write_text(digest + "\n", encoding="utf-8")
    return subprocess.run([str(interpreter), str(Path(__file__).resolve()), *sys.argv[1:]], check=False).returncode


def _run(command: list[str]) -> None:
    completed = subprocess.run(command, check=False)
    if completed.returncode != 0:
        raise SystemExit(f"error: {' '.join(command[:4])} failed with exit code {completed.returncode}")


def main(argv: list[str]) -> int:
    args = parse_args(argv)
    relaunched = ensure_venv()
    if relaunched is not None:
        return relaunched
    sys.path.insert(0, str(CONFORMANCE_DIR))
    from errors import ConformanceError
    from runner import execute

    try:
        return execute(args)
    except ConformanceError as error:
        print(f"error: {error}", file=sys.stderr)
        return EXIT_RUNNER_ERROR
    except KeyboardInterrupt:
        print("error: interrupted", file=sys.stderr)
        return EXIT_RUNNER_ERROR


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
