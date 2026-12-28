"""Make the runner modules (test/conformance/*.py) importable from the tests; shared fixtures."""

import sys
import subprocess
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))


@pytest.fixture
def cli(monkeypatch):
    """run_cnf.main with no named exceptions; captures what would be written instead of writing docs/."""
    import run_cnf
    from run_dir_helpers import CORE_CONFIG

    written: list[dict] = []
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner._canonical_inputs", lambda _: CORE_CONFIG)
    monkeypatch.setattr("runner.load_named_exceptions", lambda *_: [])
    monkeypatch.setattr("runner.write_reports", lambda report, *_: written.append(report))

    def main(*arguments: str) -> int:
        return run_cnf.main([str(argument) for argument in arguments])

    main.written = written
    return main


@pytest.fixture
def registry_repo(tmp_path, monkeypatch):
    from run_dir_helpers import CORE_CONFIG

    def git(*args):
        return subprocess.check_output(["git", "-C", str(tmp_path), *args], text=True).strip()

    git("init", "-q")
    git("config", "core.autocrlf", "false")
    git("config", "user.name", "Fixture")
    git("config", "user.email", "fixture@example.invalid")
    registry = tmp_path / CORE_CONFIG["namedExceptions"]
    registry.parent.mkdir(parents=True)
    registry.write_bytes(b'{"schemaVersion":"1.0","exceptions":[]}\n')
    git("add", str(registry))
    git("commit", "-qm", "Initial registry")
    monkeypatch.setattr("runner.REPO_ROOT", tmp_path)
    return registry, git
