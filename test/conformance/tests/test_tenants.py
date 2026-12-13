"""RA-3: tenant per leaf suite file, assigned by a pre-run modifier, and the evidence check on Robot's output."""

import json
import re
from pathlib import Path

import pytest
from robot import run as robot_run

from tenant_evidence import (
    HTTP_CLIENT_LIBRARIES,
    TenantObservation,
    check_tenant_isolation,
    merge_observations,
    modifier_errors,
    observe_requests,
)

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

SERVER_URL = "http://127.0.0.1:8090"
BASE_PATH_TEMPLATE = "/tenant/{tenantId}/openehr/v1"
# http.client's debug line is the repr of the bytes sent: `\r\n` are literal backslash sequences in the log.
SEND_LINE = r"send: b'POST /tenant/{n}/openehr/v1/ehr HTTP/1.1\r\nHost: 127.0.0.1:8090\r\nUser-Agent: x\r\n\r\n'"
URLLIB3_LINE = 'http://127.0.0.1:8090 "GET /tenant/{n}/openehr/v1/ehr HTTP/1.1" 200 427'
REST_JSON_LINE = '{{"request": {{"method": "GET", "url": "http://127.0.0.1:8090/tenant/{n}/openehr/v1/ehr/x"}}}}'
SESSION_LINE = "Creating Session using : alias=ethlocal, url=http://127.0.0.1:8090/tenant/{n}/openehr/v1, headers={{}}"
# Stands in for an HTTP client library: its keyword logs the given line, as RequestsLibrary, RESTinstance and the
# urllib3/http.client debug output captured under their keywords do. Evidence depends on the name it is imported as.
HTTP_LOG_LIBRARY = "from robot.api import logger\n\nclass HttpLog:\n    def emit(self, message):\n        logger.info(message)\n"


def http_library(tmp_path: Path, alias: str = "REST") -> str:
    """The Settings line that imports the stand-in HTTP library under `alias`."""
    library = write(tmp_path / "libs" / "HttpLog.py", HTTP_LOG_LIBRARY)
    return f"Library    {library.as_posix()}    WITH NAME    {alias}\n"


def observe(tmp_path: Path, files: dict[str, list[str]]) -> TenantObservation:
    """Run Robot on leaf files whose HTTP library keyword only logs the given lines, then observe the output."""
    robot_root = tmp_path / "robot"
    for relative, lines in files.items():
        body = "".join(f"    Emit    {_robot_literal(line)}\n" for line in lines) or "    No Operation\n"
        write(robot_root / relative, f"*** Settings ***\n{http_library(tmp_path)}\n*** Test Cases ***\nT\n{body}")
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)
    return observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)


def _robot_literal(text: str) -> str:
    return text.replace("\\", "\\\\")


def test_given_the_three_request_shapes_when_observed_then_tenants_are_attributed_to_the_leaf_file(tmp_path):
    observation = observe(
        tmp_path,
        {
            "S/a.robot": [SEND_LINE.format(n=1)],
            "S/b.robot": [URLLIB3_LINE.format(n=2), REST_JSON_LINE.format(n=3)],
        },
    )

    assert observation.requests == {"S/a.robot": {1}, "S/b.robot": {2, 3}}


def test_given_session_creation_lines_when_observed_then_they_are_not_counted_as_requests(tmp_path):
    observation = observe(tmp_path, {"S/a.robot": [SESSION_LINE.format(n=7)]})

    assert observation.requests == {}


def test_given_leaf_without_requests_when_observed_then_it_is_still_known_as_a_leaf_that_ran_tests(tmp_path):
    observation = observe(tmp_path, {"S/a.robot": [SEND_LINE.format(n=1)], "S/b.robot": []})

    assert observation.leaves == {"S/a.robot", "S/b.robot"}
    assert "S/b.robot" not in observation.requests


def test_given_passing_and_failing_leaves_when_observed_then_only_passing_ones_are_recorded_as_passing(tmp_path):
    robot_root = tmp_path / "robot"
    write(robot_root / "S" / "ok.robot", "*** Test Cases ***\nT\n    Log    x\n")
    write(robot_root / "S" / "bad.robot", "*** Test Cases ***\nT\n    Fail    nope\n")
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)

    observation = observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)

    assert observation.passing == {"S/ok.robot"}


def test_given_a_pass_through_pass_execution_when_observed_then_it_does_not_count_as_a_passing_leaf(tmp_path):
    # A vacuous pass (Robot status PASS with a message) is not a conformance pass, so it cannot demand requests.
    robot_root = tmp_path / "robot"
    write(robot_root / "S" / "na.robot", "*** Test Cases ***\nT\n    Pass Execution    NOT APPLICABLE FOR ADL 1.4\n")
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)

    observation = observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)

    assert observation.leaves == {"S/na.robot"}
    assert observation.passing == frozenset()


def test_given_vacuous_and_real_passes_whatever_their_final_message_when_observed_then_only_real_ones_count(tmp_path):
    # Vacuousness comes from the executed keywords, not the final message: a teardown can clear the message of a
    # Pass Execution, and a real pass can carry a message from Set Test Message.
    robot_root = tmp_path / "robot"
    write(
        robot_root / "S" / "cleared.robot",
        "*** Test Cases ***\nT\n    [Teardown]    Set Test Message    ${EMPTY}\n    Pass Execution    placeholder\n",
    )
    write(robot_root / "S" / "noted.robot", "*** Test Cases ***\nT\n    Log    x\n    Set Test Message    note\n")
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)

    observation = observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)

    assert observation.passing == {"S/noted.robot"}


REQUESTS_LIBRARY_LINE = "GET Request : url=http://127.0.0.1:8090/tenant/{n}/openehr/v1/ehr/x \n path_url=/tenant/{n}/openehr/v1/ehr/x"
REST_OUTPUT_JSON = (
    '{{"request": {{"method": "POST", "url": "http://127.0.0.1:8090/tenant/{n}/openehr/v1/ehr", "body": null}}, '
    '"response": {{"status": 201, "body": {{"url": "http://elsewhere/tenant/99/x"}}}}}}'
)


def message_observation(tmp_path: Path, message: str, alias: str = "R") -> TenantObservation:
    """One leaf file whose keyword logs `message`: the stand-in HTTP library under `alias`, or BuiltIn's Log."""
    robot_root = tmp_path / "robot"
    if alias == "BuiltIn":
        write(robot_root / "S" / "a.robot", "*** Test Cases ***\nT\n    Log    ${MESSAGE}\n")
    else:
        write(
            robot_root / "S" / "a.robot",
            f"*** Settings ***\n{http_library(tmp_path, alias)}\n*** Test Cases ***\nT\n    Emit    ${{MESSAGE}}\n",
        )
    output = tmp_path / "o.xml"
    robot_run(
        str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None,
        variable=["MESSAGE:" + message.replace("\n", " ")],
    )
    return observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)


@pytest.mark.parametrize("alias", ["R", "RequestsLibrary", "REST", "RESTinstance"])
def test_given_a_request_logged_by_an_http_client_library_keyword_when_observed_then_it_counts(tmp_path, alias):
    observation = message_observation(tmp_path, URLLIB3_LINE.format(n=4), alias)

    assert observation.requests == {"S/a.robot": {4}}


@pytest.mark.parametrize("alias", ["BuiltIn", "Custom", "JSONLibrary"])
@pytest.mark.parametrize(
    "line",
    [
        SEND_LINE.format(n=4),
        URLLIB3_LINE.format(n=4),
        REQUESTS_LIBRARY_LINE.format(n=4),
        REST_JSON_LINE.format(n=4),
        'http://localhost:8080 "GET /ehrbase/rest/ecis/v1/composition HTTP/1.1" 200 12',
    ],
)
def test_given_a_request_shaped_line_from_any_other_library_when_observed_then_it_is_neither_evidence_nor_foreign(
    tmp_path, alias, line
):
    observation = message_observation(tmp_path, line, alias)

    assert (observation.requests, observation.foreign_requests) == ({}, 0)


def test_given_a_log_that_fakes_a_send_line_and_a_real_pass_without_http_when_checked_then_fail(tmp_path):
    robot_root = tmp_path / "robot"
    fake = SEND_LINE.format(n=1)
    write(robot_root / "S" / "a.robot", f"*** Test Cases ***\nFaked\n    Log    {_robot_literal(fake)}\n")
    write(robot_root / "S" / "b.robot", "*** Test Cases ***\nNo HTTP\n    Should Be Equal    1    1\n")
    output = tmp_path / "o.xml"
    robot_run(str(robot_root / "S"), output=str(output), log="NONE", report="NONE", stdout=None, stderr=None)

    observation = observe_requests(output, robot_root, SERVER_URL, BASE_PATH_TEMPLATE)
    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert observation.requests == {}  # the faked line is no evidence
    assert result["status"] == "FAIL"


def test_given_the_vendored_suite_settings_when_scanned_then_every_http_library_import_name_is_recognised():
    # Pins the accepted names to the pinned upstream: RequestsLibrary is imported `WITH NAME R`, RESTinstance as REST.
    settings = (
        Path(__file__).resolve().parents[3] / "vendor/openehr-cnf-robot/robot/_resources/suite_settings.robot"
    ).read_text(encoding="utf-8")
    imports = re.findall(r"^Library\s{2,}(RequestsLibrary|REST)\b(?:.*?\s{2,}WITH NAME\s{2,}(\S+))?", settings, re.M)

    names = {alias or library for library, alias in imports}

    assert names == {"R", "REST"}
    assert names <= HTTP_CLIENT_LIBRARIES


def test_given_a_requestslibrary_request_message_when_observed_then_its_tenant_counts(tmp_path):
    observation = message_observation(tmp_path, REQUESTS_LIBRARY_LINE.format(n=4))

    assert observation.requests == {"S/a.robot": {4}}


def test_given_a_restinstance_request_json_when_observed_then_only_the_request_url_counts(tmp_path):
    observation = message_observation(tmp_path, REST_OUTPUT_JSON.format(n=5))

    assert observation.requests == {"S/a.robot": {5}}  # the response body's tenant 99 is ignored


@pytest.mark.parametrize(
    "message",
    [
        "Note: GET Request : url=http://h/tenant/9/openehr/v1/x",  # not at the start of the message
        "see send: b'POST /tenant/9/openehr/v1/x",
        'text http://h:1 "GET /tenant/9/openehr/v1/x HTTP/1.1" 200',
        '{"response": {"url": "http://h/tenant/9/x"}}',  # not a request
        '{"request": {"method": "GET"}, "note": "/tenant/9/"}',
        "Creating Session using : alias=a, url=http://h/tenant/9/openehr/v1",
        "GET /tenant/9/openehr/v1/ehr",
    ],
)
def test_given_arbitrary_text_that_merely_mentions_a_tenant_when_observed_then_nothing_counts(tmp_path, message):
    assert message_observation(tmp_path, message).requests == {}


# --- only the runner's own server counts as evidence ----------------------------------------------------------------


def test_given_a_send_line_whose_host_header_is_the_runner_when_observed_via_cli_variable_then_its_tenant_counts(
    tmp_path,
):
    observation = message_observation(tmp_path, SEND_LINE.format(n=6))

    assert (observation.requests, observation.foreign_requests) == ({"S/a.robot": {6}}, 0)


@pytest.mark.parametrize(
    "message",
    [
        r"send: b'POST /tenant/6/openehr/v1/ehr HTTP/1.1\r\nHost: localhost:8080\r\n\r\n'",
        r"send: b'POST /tenant/6/openehr/v1/ehr HTTP/1.1\r\nHost: 127.0.0.1:8091\r\n\r\n'",
        'http://localhost:8080 "POST /ehrbase/rest/ecis/v1/composition?format=FLAT HTTP/1.1" 201 12',
        'http://127.0.0.1:8091 "GET /tenant/6/openehr/v1/ehr HTTP/1.1" 200 12',  # same host, other port
        'https://127.0.0.1:8090 "GET /tenant/6/openehr/v1/ehr HTTP/1.1" 200 12',  # other scheme
        "GET Request : url=http://localhost:8080/tenant/6/openehr/v1/ehr",  # tenant path on a foreign host
        "POST Request : url=http://127.0.0.2:8090/tenant/6/openehr/v1/ehr",
        '{"request": {"method": "GET", "url": "http://localhost:8080/ehrbase/rest/ecis/v1/composition"}}',
        '{"request": {"method": "GET", "url": "http://localhost:8090/tenant/6/openehr/v1/ehr"}}',  # name, not address
    ],
)
def test_given_a_request_to_another_host_when_observed_then_it_is_counted_as_foreign_and_is_no_evidence(
    tmp_path, message
):
    observation = message_observation(tmp_path, message)

    assert (observation.requests, observation.foreign_requests) == ({}, 1)


@pytest.mark.parametrize(
    "message",
    [
        "send: b'POST /tenant/6/openehr/v1/ehr HTTP/1.1'",  # bare path, host unknown
        r"send: b'POST /tenant/6/openehr/v1/ehr HTTP/1.1\r\nUser-Agent: x\r\nHost: 127.0.0.1:8090\r\n\r\n'",
        'http://127.0.0.1:8090 "GET /openehr/v1/ehr HTTP/1.1" 404 0',  # runner host, no tenant
        'http://127.0.0.1:8090 "GET /tenant/6/other HTTP/1.1" 404 0',
        'http://127.0.0.1:8090 "GET /tenant/06/openehr/v1/ehr HTTP/1.1" 404 0',  # non-canonical id
        'http://127.0.0.1:8090 "GET /tenant/6/openehr/v10/ehr HTTP/1.1" 404 0',
    ],
)
def test_given_a_request_line_that_is_not_a_runner_tenant_request_when_observed_then_it_is_neither_evidence_nor_foreign(
    tmp_path, message
):
    observation = message_observation(tmp_path, message)

    assert (observation.requests, observation.foreign_requests) == ({}, 0)


def test_given_foreign_host_requests_when_checked_then_they_are_listed_in_the_detail_without_failing():
    observation = TenantObservation({"S/a.robot": {1}}, frozenset({"S/a.robot"}), frozenset({"S/a.robot"}), 2)

    result = check_tenant_isolation({"S/a.robot": 1}, observation)

    assert result["status"] == "PASS"
    assert "foreign-host requests: 2" in result["detail"]


def test_given_no_foreign_host_request_when_checked_then_the_detail_says_so():
    observation = TenantObservation({"S/a.robot": {1}}, frozenset({"S/a.robot"}))

    assert "foreign-host requests: 0" in check_tenant_isolation({"S/a.robot": 1}, observation)["detail"]


def test_given_foreign_requests_in_several_outputs_when_merged_then_they_are_summed():
    first = TenantObservation({"S/a.robot": {1}}, frozenset({"S/a.robot"}), frozenset(), 1)
    second = TenantObservation({"T/b.robot": {2}}, frozenset({"T/b.robot"}), frozenset(), 3)

    assert merge_observations([first, second]).foreign_requests == 4


def test_given_a_passing_leaf_without_requests_when_checked_then_fail_naming_it():
    observation = TenantObservation(
        {"S/a.robot": {1}}, frozenset({"S/a.robot", "S/b.robot"}), frozenset({"S/a.robot", "S/b.robot"})
    )

    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert result["status"] == "FAIL"
    assert "S/b.robot" in result["detail"]
    assert "passing" in result["detail"]


def test_given_a_failing_leaf_without_requests_when_checked_then_it_stays_informational():
    observation = TenantObservation(
        {"S/a.robot": {1}}, frozenset({"S/a.robot", "S/b.robot"}), frozenset({"S/a.robot"})
    )

    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert result["status"] == "PASS"
    assert "S/b.robot" in result["detail"]


def test_given_requests_only_to_assigned_tenants_when_checked_then_pass_and_silent_leaves_are_listed():
    observation = TenantObservation({"S/a.robot": {1}}, frozenset({"S/a.robot", "S/b.robot"}))

    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert result["id"] == "tenant-isolation"
    assert result["status"] == "PASS"
    assert "S/b.robot" in result["detail"]  # informational: ran tests, made no request


def test_given_request_to_another_tenant_when_checked_then_fail_naming_file_and_tenants():
    observation = TenantObservation({"S/a.robot": {1, 2}, "S/b.robot": {2}}, frozenset({"S/a.robot", "S/b.robot"}))

    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert result["status"] == "FAIL"
    assert "S/a.robot" in result["detail"]
    assert "tenant 2" in result["detail"]


def test_given_no_requests_observed_at_all_when_checked_then_fail_because_nothing_is_verified():
    result = check_tenant_isolation({"S/a.robot": 1}, TenantObservation({}, frozenset({"S/a.robot"})))

    assert result["status"] == "FAIL"
    assert "DEBUG" in result["detail"]


def test_given_only_session_creation_lines_for_the_assigned_tenant_when_checked_then_fail_not_false_pass(tmp_path):
    # Shape 1: the old check counted 'Creating Session' lines as evidence, so a leaf whose session line named its own
    # tenant passed without a single request being seen.
    observation = observe(tmp_path, {"S/a.robot": [SESSION_LINE.format(n=2)]})

    result = check_tenant_isolation({"S/a.robot": 2}, observation)

    assert result["status"] == "FAIL"


def test_given_wrong_tenant_request_seen_only_on_a_send_line_when_checked_then_fail_even_if_others_passed(tmp_path):
    # Shape 2: one leaf is clean, the other misroutes; a check that only needs "some requests observed" would pass.
    observation = observe(
        tmp_path,
        {"S/a.robot": [URLLIB3_LINE.format(n=1)], "S/b.robot": [SESSION_LINE.format(n=2), SEND_LINE.format(n=1)]},
    )

    result = check_tenant_isolation({"S/a.robot": 1, "S/b.robot": 2}, observation)

    assert result["status"] == "FAIL"
    assert "S/b.robot" in result["detail"]
