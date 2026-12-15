"""run_cnf.py: environment bootstrap decisions and exit codes."""

import subprocess
import sys
from pathlib import Path

import pytest

import run_cnf


def test_given_the_enable_aql_option_when_arguments_are_parsed_then_it_is_set_and_off_by_default():
    assert run_cnf.parse_args(["--enable-aql"]).enable_aql is True
    assert run_cnf.parse_args([]).enable_aql is False


def test_given_matching_hash_file_when_checked_then_requirements_are_up_to_date(tmp_path):
    requirements = tmp_path / "requirements.txt"
    requirements.write_text("a==1\n", encoding="utf-8")
    hash_file = tmp_path / "hash"
    hash_file.write_text(run_cnf.requirements_digest(requirements) + "\n", encoding="utf-8")

    assert run_cnf.requirements_up_to_date(requirements, hash_file) is True


def test_given_changed_requirements_when_checked_then_they_are_not_up_to_date(tmp_path):
    requirements = tmp_path / "requirements.txt"
    requirements.write_text("a==1\n", encoding="utf-8")
    hash_file = tmp_path / "hash"
    hash_file.write_text(run_cnf.requirements_digest(requirements) + "\n", encoding="utf-8")
    requirements.write_text("a==2\n", encoding="utf-8")

    assert run_cnf.requirements_up_to_date(requirements, hash_file) is False


def test_given_missing_hash_file_when_checked_then_they_are_not_up_to_date(tmp_path):
    requirements = tmp_path / "requirements.txt"
    requirements.write_text("a==1\n", encoding="utf-8")

    assert run_cnf.requirements_up_to_date(requirements, tmp_path / "hash") is False


def test_given_wrong_python_version_when_checked_then_setup_error_names_the_required_version():
    with pytest.raises(run_cnf.SetupError, match="3.12"):
        run_cnf.check_python_version((3, 11))


def test_given_required_python_version_when_checked_then_no_error():
    run_cnf.check_python_version(run_cnf.REQUIRED_PYTHON)


def test_given_venv_with_current_requirements_when_environment_ensured_then_no_relaunch(monkeypatch):
    monkeypatch.setattr(run_cnf, "_inside_venv", lambda: True)
    monkeypatch.setattr(run_cnf, "requirements_up_to_date", lambda *_: True)

    assert run_cnf.ensure_environment() is None


def test_given_venv_with_stale_requirements_when_environment_ensured_then_it_reinstalls_and_relaunches(monkeypatch):
    calls = []
    monkeypatch.setattr(run_cnf, "_inside_venv", lambda: True)
    monkeypatch.setattr(run_cnf, "requirements_up_to_date", lambda *_: False)
    monkeypatch.setattr(run_cnf, "_install_requirements", lambda interpreter: calls.append(("install", interpreter)))
    monkeypatch.setattr(run_cnf, "_relaunch", lambda interpreter: calls.append(("relaunch", interpreter)) or 0)

    assert run_cnf.ensure_environment() == 0
    assert [name for name, _ in calls] == ["install", "relaunch"]


@pytest.mark.parametrize(
    "error",
    [
        OSError("disk full"),
        subprocess.CalledProcessError(1, "git"),
        FileNotFoundError("dotnet"),
        run_cnf.SetupError("pip failed"),
        ValueError("bad value"),
        KeyError("missing"),
        TypeError("wrong type"),
        RuntimeError("boom"),
    ],
)
def test_given_setup_failure_when_run_then_exit_code_is_two_with_a_message(monkeypatch, capsys, error):
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: (_ for _ in ()).throw(error))

    assert run_cnf.main(["--no-build"]) == run_cnf.EXIT_RUNNER_ERROR
    assert "error:" in capsys.readouterr().err


def test_given_runner_error_when_run_then_exit_code_is_two(monkeypatch, capsys):
    from errors import ConformanceError

    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.execute", lambda args: (_ for _ in ()).throw(ConformanceError("bad config")))

    assert run_cnf.main([]) == 2
    assert "bad config" in capsys.readouterr().err


def test_given_filesystem_error_inside_the_run_when_run_then_exit_code_is_two(monkeypatch, capsys):
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner.execute", lambda args: (_ for _ in ()).throw(PermissionError("denied")))

    assert run_cnf.main([]) == 2
    assert "denied" in capsys.readouterr().err


@pytest.mark.parametrize("level", ["WARN", "warn", "ERROR", "NONE", "WARN:INFO", "LOUD"])
def test_given_a_log_level_above_info_when_run_then_exit_code_is_two_naming_what_needs_info(monkeypatch, capsys, level):
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner._run", lambda *_: pytest.fail("the run must be refused before anything starts"))

    assert run_cnf.main(["--loglevel", level, "--no-build"]) == 2
    error = capsys.readouterr().err
    assert "INFO or lower" in error
    assert "vacuous-pass" in error and "tenant evidence" in error


@pytest.mark.parametrize("level", ["TRACE", "DEBUG", "INFO", "debug", "DEBUG:INFO", "TRACE:WARN"])
def test_given_a_log_level_of_info_or_lower_when_checked_then_it_is_accepted(level):
    from robot_runner import check_log_level

    check_log_level(level)
