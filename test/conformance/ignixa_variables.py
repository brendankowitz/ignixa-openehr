"""RA-1: Robot variable file for the Ignixa server under test (passed with --variablefile).

It outranks the suite's own `Variables variables/sut_config.py` import and the `*** Variables ***` sections of the
upstream resource files. Upstream builds the data-set paths from `${PROJECT_ROOT}/tests/robot/...`, which is wrong
after upstream's own relocation, so they are pointed at the staged test_data_sets here.

Configuration comes from environment variables set by run_cnf.py:
  IGNIXA_CNF_STAGE      the staged run directory (contains robot/)
  IGNIXA_CNF_SYSTEM_ID  the server's configured system id

BASEURL and BASE_URL are deliberately not defined here: a variable file outranks every suite, so the per-leaf-file
tenant URL (RA-3, ignixa_tenants.py) could not take effect.

Every other base URL the upstream sut_config.py defines with a host is EHRbase-only (ECIS, admin, heartbeat,
Keycloak/OAuth). They point at hosts under the RFC 6761 reserved top-level domain `.invalid`, which never resolves, so a
keyword that calls one fails on name resolution and nothing can receive the request.
"""

import os
from pathlib import Path

from query_suite import QUERY_SUITE

# Upstream variable name -> URL on a reserved `.invalid` host; the host names what is not supported, the path mirrors
# upstream's.
_KEYCLOAK = "http://keycloak-not-supported.invalid/auth"
EHRBASE_ONLY_URLS = {
    "ECISURL": "http://ecis-not-supported.invalid/ehrbase/rest/ecis/v1",
    "ADMIN_BASEURL": "http://admin-not-supported.invalid/ehrbase/rest/admin",
    "HEARTBEAT_URL": "http://heartbeat-not-supported.invalid/",
    "KEYCLOAK_URL": _KEYCLOAK,
    "KC_AUTH_URL": f"{_KEYCLOAK}/realms/ehrbase/protocol/openid-connect/auth",
    "KC_ACCESS_TOKEN_URL": f"{_KEYCLOAK}/realms/ehrbase/protocol/openid-connect/token",
    "JWT_ISSUERURI": f"{_KEYCLOAK}/realms/ehrbase",
}

# Variable name -> sub-path of test_data_sets, as defined by the upstream keyword files' *** Variables *** sections.
_DATA_SET_PATHS = {
    "VALID DATA SETS": "valid_templates",
    "INVALID DATA SETS": "invalid_templates",
    "COMPO DATA SETS": "compositions",
    "VALID EHR DATA SETS": "ehr/valid",
    "INVALID EHR DATA SETS": "ehr/invalid",
    "VALID CONTRI DATA SETS": "contributions/valid",
    "INVALID CONTRI DATA SETS": "contributions/invalid",
    "VALID COMPO DATA SETS": "compositions/valid",
    "VALID QUERY DATA SETS": "query/aql_queries_valid",
    "INVALID QUERY DATA SETS": "query/aql_queries_invalid",
    "QUERY RESULTS LOADED DB": "query/expected_results/loaded_db",
    "QUERY RESULTS EMPTY DB": "query/expected_results/empty_db",
    "VALID DIR DATA SETS": "directory",
    "INVALID DIR DATA SETS": "directory",
}


def data_set_variables(stage: Path) -> dict[str, str]:
    base = (stage / "robot" / "_resources" / "test_data_sets").as_posix()
    return {name: f"{base}/{sub_path}" for name, sub_path in _DATA_SET_PATHS.items()}


def get_variables() -> dict:
    stage = Path(_required_env("IGNIXA_CNF_STAGE"))
    system_id = _required_env("IGNIXA_CNF_SYSTEM_ID")
    data_sets = data_set_variables(stage)
    if os.environ.get("IGNIXA_CNF_SUITE") == QUERY_SUITE:
        query_data = (stage / "robot" / "_resources" / "test_data_sets" / "query" / "data_load").as_posix()
        data_sets.update({"COMPO DATA SETS": f"{query_data}/compositions", "EHR DATA SETS": f"{query_data}/ehrs"})
    return {
        "SECURITY_AUTHTYPE": "NONE",
        "AUTHORIZATION": {},  # LocalDemo authentication needs no header.
        "NODENAME": system_id,
        "CREATING_SYSTEM_ID": system_id,
        "CONTROL_MODE": "NONE",  # Remote SUT: the suite does not control the server.
        **EHRBASE_ONLY_URLS,
        **data_sets,
    }


def _required_env(name: str) -> str:
    value = os.environ.get(name)
    if not value:
        raise RuntimeError(f"{name} must be set by run_cnf.py before Robot starts.")
    return value
