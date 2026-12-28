"""Make the runner modules (test/conformance/*.py) importable from the tests; shared fixtures."""

import sys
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
    monkeypatch.setattr("runner.load_named_exceptions", lambda _: [])
    monkeypatch.setattr("runner.write_reports", lambda report, *_: written.append(report))

    def main(*arguments: str) -> int:
        return run_cnf.main([str(argument) for argument in arguments])

    main.written = written
    return main
