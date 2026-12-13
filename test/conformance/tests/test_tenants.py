"""RA-3: tenant per leaf suite file, assigned by a pre-run modifier, and the evidence check on Robot's output."""

import json
from pathlib import Path

import pytest
from robot import run as robot_run

from tenant_evidence import check_tenant_isolation, modifier_errors, observe_request_tenants

CONFORMANCE_DIR = Path(__file__).resolve().parent.parent
URL_1 = "http://h/tenant/1/openehr/v1"
URL_2 = "http://h/tenant/2/openehr/v1"


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


def run_robot(target: Path, output: Path, **options) -> int:
    return robot_run(
        str(target), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None,
        pythonpath=[str(CONFORMANCE_DIR)], **options,
    )


@pytest.fixture
def tenant_tree(tmp_path, monkeypatch):
    """Two leaf files whose imports each try to define the base URL first: a resource, a variable file, a library."""
    robot_root = tmp_path / "robot"
    write(robot_root / "res.robot", "*** Variables ***\n${BASE_URL}    http://from-resource\n")
    write(tmp_path / "libs" / "varfile.py", "BASEURL = 'http://from-variable-file'\n")
    write(
        tmp_path / "libs" / "UrlProbe.py",
        "class UrlProbe:\n    def __init__(self, url):\n        self.url = url\n"
        "    def probe_url(self):\n        return self.url\n",
    )
    expected = {"S/a.robot": URL_1, "S/b.robot": URL_2}
    for relative, url in expected.items():
        write(
            robot_root / relative,
            "*** Settings ***\nResource    ../res.robot\n"
            f"Variables    {(tmp_path / 'libs' / 'varfile.py').as_posix()}\n"
            f"Library    {(tmp_path / 'libs' / 'UrlProbe.py').as_posix()}    ${{BASE_URL}}\n\n"
            "*** Test Cases ***\nUses tenant\n"
            f"    Should Be Equal    ${{BASEURL}}    {url}\n    Should Be Equal    ${{BASE_URL}}    {url}\n"
            f"    ${{seen}}=    Probe Url\n    Should Be Equal    ${{seen}}    {url}\n",
        )
    mapping = tmp_path / "tenants.json"
    mapping.write_text(json.dumps(expected), encoding="utf-8")
    monkeypatch.setenv("IGNIXA_CNF_TENANT_MAP", str(mapping))
    monkeypatch.setenv("IGNIXA_CNF_ROBOT_ROOT", str(robot_root))
    return robot_root


def test_given_two_leaf_files_when_run_then_each_sees_its_own_tenant_url_in_variables_and_at_import_time(
    tenant_tree, tmp_path
):
    rc = run_robot(tenant_tree / "S", tmp_path / "o.xml", prerunmodifier=["ignixa_tenants.AssignTenants"])

    assert rc == 0


def test_given_leaf_file_without_tenant_when_run_then_robot_records_a_modifier_error(tenant_tree, tmp_path):
    write(tenant_tree / "S" / "c.robot", "*** Test Cases ***\nOrphan\n    Log    x\n")

    run_robot(tenant_tree / "S", tmp_path / "o.xml", prerunmodifier=["ignixa_tenants.AssignTenants"])

    errors = modifier_errors(tmp_path / "o.xml")
    assert len(errors) == 1
    assert "S/c.robot" in errors[0]


def test_given_clean_run_when_modifier_errors_read_then_none_are_found(tenant_tree, tmp_path):
    run_robot(tenant_tree / "S", tmp_path / "o.xml", prerunmodifier=["ignixa_tenants.AssignTenants"])

    assert modifier_errors(tmp_path / "o.xml") == []


def test_given_directory_suite_without_tests_when_run_then_nothing_is_assigned_to_it(tenant_tree, tmp_path):
    write(tenant_tree / "S" / "__init__.robot", "*** Settings ***\nDocumentation    dir\n")

    rc = run_robot(tenant_tree / "S", tmp_path / "o.xml", prerunmodifier=["ignixa_tenants.AssignTenants"])

    assert rc == 0


# --- evidence from output.xml -------------------------------------------------------------------------------------


@pytest.fixture
def requests_output(tmp_path):
    robot_root = tmp_path / "robot"
    write(robot_root / "S" / "a.robot", "*** Test Cases ***\nT\n    Log    POST /tenant/1/openehr/v1/ehr HTTP/1.1\n")
    write(
        robot_root / "S" / "b.robot",
        "*** Settings ***\nSuite Teardown    Log    DELETE /tenant/3/openehr/v1/x\n\n*** Test Cases ***\nT\n"
        "    Log    GET /tenant/2/openehr/v1/ehr\n    Log    GET /tenant/2/openehr/v1/ehr/x\n",
    )
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    return robot_root, output


def test_given_output_with_requests_when_observed_then_tenants_are_attributed_to_the_leaf_file(requests_output):
    robot_root, output = requests_output

    observed = observe_request_tenants(output, robot_root)

    assert observed == {"S/a.robot": {1}, "S/b.robot": {2, 3}}


def test_given_requests_only_to_assigned_tenants_when_checked_then_pass():
    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, {"S/a.robot": {1}, "S/b.robot": {2}})

    assert result["id"] == "tenant-isolation"
    assert result["status"] == "PASS"


def test_given_request_to_another_tenant_when_checked_then_fail_naming_file_and_tenants():
    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, {"S/a.robot": {1, 2}, "S/b.robot": {2}})

    assert result["status"] == "FAIL"
    assert "S/a.robot" in result["detail"]
    assert "tenant 2" in result["detail"]


def test_given_no_requests_observed_at_all_when_checked_then_fail_because_nothing_is_verified():
    result = check_tenant_isolation({"S/a.robot": 1}, {})

    assert result["status"] == "FAIL"
    assert "DEBUG" in result["detail"]
