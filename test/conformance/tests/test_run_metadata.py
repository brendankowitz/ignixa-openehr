"""run.json: everything about a run that the report needs, persisted at run time so --report-only reproduces it."""

import json
from pathlib import Path

import pytest

from errors import ConformanceError
from report import ReportInput, assemble_report
from report_helpers import collected, report_input
from run_metadata import build_run_metadata, load_run_metadata, report_input_from_metadata


def full_input() -> ReportInput:
    return report_input(
        compatibility={"Api:Compatibility:X": "true"},
        storage="SqlServer",
        adaptations=[
            {"id": "RA-3", "description": "d", "firstTenantId": 7001, "leafFiles": 3},
            {"id": "RA-4", "description": "s", "files": ["I_DEF/a.robot"], "evidence": "e"},
        ],
        runner_checks=[{"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"}],
        suites=[("I_EHR_SERVICE", "EHR", []), ("I_EHR_STATUS", "EHR_STATUS", [])],
    )


def test_given_a_run_when_metadata_is_serialised_and_read_back_then_the_report_input_is_identical(tmp_path):
    original = full_input()
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, first_tenant_id=7001, tenant_count=3)), encoding="utf-8")

    restored = report_input_from_metadata(load_run_metadata(path), [(s, t, []) for s, t, _ in original.suites])

    assert restored == original


def test_given_metadata_when_the_report_is_built_then_it_needs_nothing_but_metadata_and_results(tmp_path):
    original = full_input()
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, 7001, 3)), encoding="utf-8")
    meta = load_run_metadata(path)
    results = [("I_EHR_SERVICE", "EHR", [collected("I_EHR_SERVICE/a.robot::A", "PASS")]), ("I_EHR_STATUS", "EHR_STATUS", [])]

    report = assemble_report(report_input_from_metadata(meta, results), [])

    assert report["server"]["storage"] == "SqlServer"
    assert report["server"]["compatibility"] == {"Api:Compatibility:X": "true"}
    assert report["runner"]["adaptations"][1]["files"] == ["I_DEF/a.robot"]
    assert report["runner"]["python"] == "3.12.10" and report["runner"]["robotFramework"] == "6.1.1"
    assert report["cnf"]["commit"] == "239dfb4ed2c634ca713aee95df074604a6f5ab56"
    assert report["generatedAt"] == "2026-12-14T00:00:00Z"


def test_given_aql_enabled_run_when_metadata_is_round_tripped_then_the_report_shows_aql_enabled(tmp_path):
    original = report_input(aql_enabled=True)
    path = tmp_path / "run.json"
    path.write_text(json.dumps(build_run_metadata(original, 1, 1)), encoding="utf-8")

    restored = report_input_from_metadata(load_run_metadata(path), original.suites)

    assert assemble_report(restored, [])["server"]["aqlEnabled"] is True


def test_given_metadata_when_built_then_tenant_range_is_recorded():
    meta = build_run_metadata(full_input(), first_tenant_id=7001, tenant_count=3)

    assert meta["tenants"] == {"firstId": 7001, "count": 3}


def test_given_metadata_with_unsupported_schema_when_loaded_then_error_says_to_rerun(tmp_path):
    path = tmp_path / "run.json"
    path.write_text(json.dumps({"schemaVersion": "9"}), encoding="utf-8")

    with pytest.raises(ConformanceError, match="run metadata predates schema 1; re-run the suite"):
        load_run_metadata(path)


def test_given_legacy_metadata_without_schema_version_when_loaded_then_error_says_to_rerun(tmp_path):
    path = tmp_path / "run.json"
    path.write_text(json.dumps({"generatedAt": "x", "serverCommit": "abc", "suitesRun": ["I_EHR_SERVICE"]}), encoding="utf-8")

    with pytest.raises(ConformanceError, match="run metadata predates schema 1; re-run the suite"):
        load_run_metadata(path)


def test_given_a_legacy_run_directory_when_report_only_is_run_then_exit_code_is_two(tmp_path, monkeypatch, capsys):
    import run_cnf

    (tmp_path / "run.json").write_text(json.dumps({"serverCommit": "abc"}), encoding="utf-8")
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)

    assert run_cnf.main(["--report-only", str(tmp_path)]) == 2
    assert "re-run the suite" in capsys.readouterr().err


def test_given_metadata_missing_a_section_when_loaded_then_error_names_it(tmp_path):
    meta = build_run_metadata(full_input(), 1, 3)
    del meta["server"]
    path = tmp_path / "run.json"
    path.write_text(json.dumps(meta), encoding="utf-8")

    with pytest.raises(ConformanceError, match="server"):
        load_run_metadata(path)


def test_given_missing_or_invalid_file_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="run.json"):
        load_run_metadata(tmp_path / "run.json")
    (tmp_path / "run.json").write_text("{ nope", encoding="utf-8")
    with pytest.raises(ConformanceError, match="not valid JSON"):
        load_run_metadata(tmp_path / "run.json")
