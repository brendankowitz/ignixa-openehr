"""Robot-side adaptations: variable file (RA-1), pre-run modifier (RA-2) and tenant listener (RA-3).

Each is exercised by running Robot on a tiny generated tree, so these tests also pin the Robot behaviour they rely on.
"""

import json
from pathlib import Path

import pytest
from robot import run as robot_run
from robot.api import ExecutionResult

from ignixa_variables import data_set_variables, get_variables

CONFORMANCE_DIR = Path(__file__).resolve().parent.parent


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


def run_robot(target: Path, output: Path, **options) -> int:
    return robot_run(
        str(target),
        output=str(output), log="NONE", report="NONE", stdout=None, stderr=None,
        pythonpath=[str(CONFORMANCE_DIR)], **options,
    )


# --- RA-1 variables ---------------------------------------------------------------------------------------------


def test_given_stage_when_data_set_variables_built_then_paths_point_into_the_staged_test_data_sets(tmp_path):
    variables = data_set_variables(tmp_path)

    base = (tmp_path / "robot" / "_resources" / "test_data_sets").as_posix()
    assert variables["VALID DATA SETS"] == f"{base}/valid_templates"
    assert variables["INVALID DATA SETS"] == f"{base}/invalid_templates"
    assert variables["COMPO DATA SETS"] == f"{base}/compositions"
    assert variables["VALID EHR DATA SETS"] == f"{base}/ehr/valid"
    assert variables["INVALID CONTRI DATA SETS"] == f"{base}/contributions/invalid"
    assert variables["VALID COMPO DATA SETS"] == f"{base}/compositions/valid"
    assert variables["QUERY RESULTS LOADED DB"] == f"{base}/query/expected_results/loaded_db"
    assert variables["VALID DIR DATA SETS"] == f"{base}/directory"


def test_given_environment_when_variables_requested_then_connection_variables_are_set(tmp_path, monkeypatch):
    monkeypatch.setenv("IGNIXA_CNF_STAGE", str(tmp_path))
    monkeypatch.setenv("IGNIXA_CNF_SYSTEM_ID", "my-system")

    variables = get_variables()

    assert "BASEURL" not in variables and "BASE_URL" not in variables  # per-leaf tenant URLs, see RA-3
    assert variables["SECURITY_AUTHTYPE"] == "NONE"
    assert variables["AUTHORIZATION"] == {}
    assert variables["NODENAME"] == variables["CREATING_SYSTEM_ID"] == "my-system"
    assert variables["CONTROL_MODE"] == "NONE"


def test_given_missing_environment_when_variables_requested_then_error_names_the_variable(monkeypatch):
    monkeypatch.delenv("IGNIXA_CNF_STAGE", raising=False)

    with pytest.raises(RuntimeError, match="IGNIXA_CNF_STAGE"):
        get_variables()


# --- RA-2 pre-run modifier ----------------------------------------------------------------------------------------

SUT_KEYWORDS = "*** Keywords ***\nstartup SUT\n    Fail    startup must not run\nshutdown SUT\n    Fail    shutdown must not run\n"


def test_given_suite_with_sut_control_setup_and_teardown_when_run_then_they_are_removed(tmp_path, monkeypatch):
    log = tmp_path / "prerun.log"
    monkeypatch.setenv("IGNIXA_CNF_PRERUN_LOG", str(log))
    write(
        tmp_path / "robot" / "S" / "a.robot",
        "*** Settings ***\nSuite Setup    Startup_SUT\nSuite Teardown    shutdown sut\n\n" + SUT_KEYWORDS
        + "\n*** Test Cases ***\nT\n    Log    ok\n",
    )

    rc = run_robot(tmp_path / "robot", tmp_path / "o.xml", prerunmodifier=["ignixa_prerun.StripSutControl"])

    assert rc == 0
    assert sorted(line.split("\t")[1:] for line in log.read_text(encoding="utf-8").splitlines()) == [
        ["setup", "Startup_SUT"], ["teardown", "shutdown sut"],
    ]


def test_given_other_setups_when_run_then_only_the_sut_control_keywords_are_removed(tmp_path, monkeypatch):
    monkeypatch.setenv("IGNIXA_CNF_PRERUN_LOG", str(tmp_path / "prerun.log"))
    write(
        tmp_path / "robot" / "S" / "a.robot",
        "*** Settings ***\nSuite Setup    Prepare\nSuite Teardown    Delete All Templates\n\n"
        "*** Keywords ***\nPrepare\n    Fail    setup kept\nDelete All Templates\n    Log    ok\n\n"
        "*** Test Cases ***\nT\n    Log    ok\n",
    )

    rc = run_robot(tmp_path / "robot", tmp_path / "o.xml", prerunmodifier=["ignixa_prerun.StripSutControl"])

    assert rc != 0
    result = ExecutionResult(str(tmp_path / "o.xml"))
    assert "setup kept" in next(iter(result.suite.suites[0].suites[0].tests)).message
    assert not (tmp_path / "prerun.log").exists() or (tmp_path / "prerun.log").read_text(encoding="utf-8") == ""


