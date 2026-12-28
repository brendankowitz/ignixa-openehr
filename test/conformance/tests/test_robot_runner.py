"""Running Robot for one suite: the child environment and the check that the results cover the staged inventory."""

import json
import os
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from robot_results import load_execution_result
from robot_runner import (
    check_result_inventory, results_dir, robot_child_environment, robot_command, run_suite, staged_test_ids,
)
from test_aql_empty_result_exceptions import _only, _report
from test_aql_syntax_error_exceptions import _reply, _syntax_error, _variant

CONFORMANCE_DIR = Path(__file__).resolve().parent.parent
PROXY = "http://proxy.invalid:3128"


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


# --- child environment -------------------------------------------------------------------------------------------


def test_given_proxy_and_robot_settings_in_any_case_when_the_child_environment_is_built_then_they_are_removed():
    inherited = {
        "PATH": "p",
        "http_proxy": PROXY,
        "HTTPS_PROXY": PROXY,
        "All_Proxy": PROXY,
        "ftp_proxy": PROXY,
        "no_proxy": "example.org",
        "ROBOT_OPTIONS": "--dryrun",
        "robot_syslog_file": "syslog.txt",
        "Robot_Syslog_Level": "TRACE",
        "IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION": "dummy-connection-string",
        "UNRELATED_SECRET": "dummy-secret",
        "SystemRoot": r"C:\Windows",
        "TMPDIR": "/tmp/robot",
    }

    env = robot_child_environment({"IGNIXA_CNF_STAGE": "s"}, inherited)

    removed = {"HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "FTP_PROXY", "ROBOT_OPTIONS", "ROBOT_SYSLOG_FILE", "ROBOT_SYSLOG_LEVEL"}
    assert not {key.upper() for key in env} & removed
    assert (env["NO_PROXY"], env["no_proxy"]) == ("*", "*")
    assert "IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION" not in env
    assert "UNRELATED_SECRET" not in env
    assert (env["PATH"], env["SystemRoot"], env["TMPDIR"], env["IGNIXA_CNF_STAGE"]) == (
        "p", r"C:\Windows", "/tmp/robot", "s"
    )


def test_given_proxies_in_the_parent_when_requests_runs_in_the_child_then_it_uses_no_proxy_not_even_the_system_one():
    # NO_PROXY=* in the environment also stops urllib (and so requests) from reading the Windows registry proxy:
    # getproxies() only falls back to the registry when the environment names no proxy setting at all.
    probe = (
        "import json, requests, urllib.request\n"
        "urls = ['http://127.0.0.1:8090/tenant/1/openehr/v1/ehr', 'https://example.org/']\n"
        "session = requests.Session()\n"
        "print(json.dumps({'urllib': urllib.request.getproxies(),\n"
        "    'requests': [dict(session.merge_environment_settings(u, {}, None, None, None)['proxies']) for u in urls]}))\n"
    )
    env = robot_child_environment({}, {**os.environ, "HTTP_PROXY": PROXY, "https_proxy": PROXY, "ALL_PROXY": PROXY})

    completed = subprocess.run([sys.executable, "-c", probe], env=env, capture_output=True, text=True, check=True)

    seen = json.loads(completed.stdout)
    assert seen["requests"] == [{}, {}]
    assert set(seen["urllib"]) == {"no"}  # only NO_PROXY: nothing from the parent's proxies or the registry


# --- inventory -------------------------------------------------------------------------------------------------------

LEAF = "*** Test Cases ***\nFirst\n    [Tags]    first\n    Log    one\nSecond\n    Log    two\n"


@pytest.fixture
def staged(tmp_path):
    """A stage with one suite S of two leaf files, the tenant map and the environment run_suite needs."""
    stage = tmp_path / "stage"
    robot_root = stage / "robot"
    write(robot_root / "S" / "a.robot", LEAF)
    write(robot_root / "S" / "sub" / "b.robot", "*** Test Cases ***\nOnly\n    Log    b\n")
    tenants = {"S/a.robot": "http://127.0.0.1:1/tenant/1/openehr/v1", "S/sub/b.robot": "http://127.0.0.1:1/tenant/2/openehr/v1"}
    write(stage / "tenants.json", json.dumps(tenants))
    environment = {
        "IGNIXA_CNF_STAGE": str(stage),
        "IGNIXA_CNF_SYSTEM_ID": "sys",
        "IGNIXA_CNF_TENANT_MAP": str(stage / "tenants.json"),
        "IGNIXA_CNF_ROBOT_ROOT": str(robot_root),
        "IGNIXA_CNF_PRERUN_LOG": str(stage / "prerun.log"),
    }
    return stage, environment


def test_given_a_staged_suite_when_its_inventory_is_read_then_every_test_of_every_leaf_file_is_listed(staged):
    stage, _ = staged

    ids = staged_test_ids(stage / "robot", "S", stage / "tenants.json")

    assert sorted(ids) == ["S/a.robot::First", "S/a.robot::Second", "S/sub/b.robot::Only"]


def test_given_an_inherited_prerun_log_when_the_inventory_is_read_then_nothing_is_logged(staged, tmp_path, monkeypatch):
    # The inventory pass applies StripSutControl in the runner's own process; it must not add removals to the log the
    # run's Robot writes (the RA-2 count would double).
    stage, _ = staged
    write(
        stage / "robot" / "S" / "c.robot",
        "*** Settings ***\nSuite Setup    startup SUT\n\n*** Keywords ***\nstartup SUT\n    No Operation\n\n"
        "*** Test Cases ***\nT\n    Log    c\n",
    )
    tenants = json.loads((stage / "tenants.json").read_text(encoding="utf-8"))
    write(stage / "tenants.json", json.dumps({**tenants, "S/c.robot": "http://127.0.0.1:1/tenant/3/openehr/v1"}))
    log = tmp_path / "inherited-prerun.log"
    monkeypatch.setenv("IGNIXA_CNF_PRERUN_LOG", str(log))

    assert "S/c.robot::T" in staged_test_ids(stage / "robot", "S", stage / "tenants.json")
    assert not log.exists()


def run_robot(stage: Path, output: Path, **options) -> Path:
    robot_run(str(stage / "robot" / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None, **options)
    return output


def test_given_results_for_exactly_the_inventory_when_checked_then_no_error(staged, tmp_path):
    stage, _ = staged
    output = run_robot(stage, tmp_path / "o.xml")

    check_result_inventory(staged_test_ids(stage / "robot", "S", stage / "tenants.json"), output, stage / "robot", "S")


def test_given_results_missing_a_staged_test_when_checked_then_error_names_it(staged, tmp_path):
    stage, _ = staged
    output = run_robot(stage, tmp_path / "o.xml", exclude=["first"])

    with pytest.raises(ConformanceError, match=r"missing.*S/a\.robot::First"):
        check_result_inventory(staged_test_ids(stage / "robot", "S", stage / "tenants.json"), output, stage / "robot", "S")


def test_given_results_with_a_test_that_is_not_staged_when_checked_then_error_names_it(staged, tmp_path):
    stage, _ = staged
    output = run_robot(stage, tmp_path / "o.xml")
    expected = [test_id for test_id in staged_test_ids(stage / "robot", "S", stage / "tenants.json") if "Only" not in test_id]

    with pytest.raises(ConformanceError, match=r"unexpected.*S/sub/b\.robot::Only"):
        check_result_inventory(expected, output, stage / "robot", "S")


def test_given_robot_options_in_the_parent_environment_when_a_suite_runs_then_they_are_ignored(staged, monkeypatch):
    # ROBOT_OPTIONS would otherwise reach the child Robot and drop tests (here: every test tagged `first`).
    stage, environment = staged
    monkeypatch.setenv("ROBOT_OPTIONS", "--exclude first")

    inventory = run_suite(CONFORMANCE_DIR, stage, "S", "DEBUG", environment)

    assert inventory == ["S/a.robot::First", "S/a.robot::Second", "S/sub/b.robot::Only"]  # verified, sorted


def test_given_runner_and_hostile_inherited_variables_when_run_suite_starts_robot_then_child_gets_only_safe_values(
    staged, monkeypatch,
):
    stage, environment = staged
    monkeypatch.setenv("HTTPS_PROXY", PROXY)
    monkeypatch.setenv("no_proxy", "localhost")
    monkeypatch.setenv("IGNIXA_CNF_SUITE", "wrong")
    write(stage / "robot" / "S" / "a.robot", """\
*** Test Cases ***
Probe
    Should Be Equal    %{IGNIXA_CNF_SUITE}    S
    Should Be Equal    %{IGNIXA_CNF_SYSTEM_ID}    sys
    Should Be Equal    %{NO_PROXY}    *
    Should Be Equal    %{HTTPS_PROXY=missing}    missing
""")

    assert "S/a.robot::Probe" in run_suite(CONFORMANCE_DIR, stage, "S", "INFO", environment)

    result = load_execution_result(results_dir(stage, "S") / "output.xml")
    assert result.statistics.total.failed == 0


# --- assignment logs --------------------------------------------------------------------------------------------


def test_given_a_suite_when_the_robot_command_is_built_then_assigned_values_are_logged_up_to_512_characters(tmp_path):
    command = robot_command(CONFORMANCE_DIR, tmp_path, "S", "INFO")

    assert command[command.index("--maxassignlength") + 1] == "512"


# The observed timing that broke B-104, and the longest repr that REST's `microseconds / 1e6` can take.
@pytest.mark.parametrize("seconds", [0.0033039999999999996, 5.9999999999999995e-05])
def test_given_a_long_rest_timing_when_the_runners_robot_logs_the_syntax_400_then_it_is_whole_and_proven(
    staged, tmp_path, seconds,
):
    stage, environment = staged
    reply = _reply(seconds)
    write(stage / "robot" / "S" / "a.robot", f"*** Test Cases ***\nReply\n    ${{resp}}=    Evaluate    {reply!r}\n")

    run_suite(CONFORMANCE_DIR, stage, "S", "INFO", environment)

    messages = [m.text for m in ET.parse(results_dir(stage, "S") / "output.xml").iter("msg")]
    [log] = [m for m in messages if m.startswith("${resp} = ")]
    assert log == f"${{resp}} = {reply}"
    report = _report(_syntax_error(tmp_path, resp_log=log), _variant("NSV-005"))
    assert _only(report)["outcome"] == "named-exception"
