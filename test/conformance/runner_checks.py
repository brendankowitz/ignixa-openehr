"""Checks that need no Robot: tenant zero is unreachable, and a SQL Server tenant range is empty."""

import json
import urllib.error
import urllib.request
from collections.abc import Callable, Sequence

from errors import ConformanceError

TENANT_ZERO_CHECK_ID = "tenant-zero-unreachable"
_FIXED_EHR_ID = "7d44b88c-4199-4bad-97dc-d78268e01398"
_REQUEST_TIMEOUT_SECONDS = 15
_TEMPLATE_LIST_ROUTE = "/definition/template/adl1.4"
_RANGE_NOT_EMPTY = "tenant range not empty; use a dedicated empty database"


def check_tenants_empty(
    server_url: str,
    base_path_template: str,
    tenant_ids: Sequence[int],
    get_json: Callable[[str, str], tuple[int, object]] | None = None,
) -> None:
    """Preflight for persistent storage: every tenant of the run must list no templates.

    The runner never deletes data, so a tenant that already holds templates (a previous run, or any other use of the
    database) would make the suites meaningless. Raises ConformanceError naming the first offending tenant.
    """
    fetch = get_json or request_json
    for tenant_id in tenant_ids:
        path = base_path_template.replace("{tenantId}", str(tenant_id)) + _TEMPLATE_LIST_ROUTE
        status, body = fetch(server_url, path)
        if status != 200:
            raise ConformanceError(f"Preflight: GET for tenant {tenant_id} answered {status}, expected 200 and an empty list.")
        if body != []:
            raise ConformanceError(f"{_RANGE_NOT_EMPTY} (tenant {tenant_id} lists templates).")


def probe_opener() -> urllib.request.OpenerDirector:
    """The opener for every request the runner itself makes (readiness, tenant zero, SQL preflight): no proxy.

    The server under test listens on 127.0.0.1, so a proxy from the environment (or, on Windows, the registry, which
    urllib's default opener reads) could only misroute or leak the probes. An empty ProxyHandler replaces the default
    one, which reads those settings.
    """
    return urllib.request.build_opener(urllib.request.ProxyHandler({}))


def request_json(server_url: str, path: str) -> tuple[int, object]:
    """GET path as JSON: (status, parsed body); the body is None when the answer is not JSON."""
    request = urllib.request.Request(server_url + path, headers={"Accept": "application/json"})
    try:
        with probe_opener().open(request, timeout=_REQUEST_TIMEOUT_SECONDS) as response:
            status, raw = response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, None
    try:
        return status, json.loads(raw)
    except ValueError:
        return status, None


def check_tenant_zero_unreachable(server_url: str, base_path_template: str, control_tenant_id: int = 1) -> dict:
    """Tenant 0 (and its non-canonical spelling 00) must answer 404 for every request, while a served tenant answers 200.

    The positive control (OPTIONS on a served tenant must be 200) makes the check fail, not pass, when the server is
    not answering at all. The detail lists request lines and statuses only, never bodies.
    """
    zero = base_path_template.replace("{tenantId}", "0")
    double_zero = base_path_template.replace("{tenantId}", "00")
    one = base_path_template.replace("{tenantId}", str(control_tenant_id))
    must_be_404 = [
        ("OPTIONS", f"{zero}/"),
        ("GET", f"{zero}/ehr/{_FIXED_EHR_ID}"),
        ("POST", f"{zero}/ehr"),
        ("GET", f"{double_zero}/ehr/{_FIXED_EHR_ID}"),
    ]
    control = ("OPTIONS", f"{one}/")
    lines: list[str] = []
    failures: list[str] = []
    for method, path in must_be_404:
        status = _status(server_url, method, path)
        lines.append(f"{method} {path} -> {status}")
        if status != "404":
            failures.append(f"{method} {path} answered {status}, expected 404")
    status = _status(server_url, *control)
    lines.append(f"{control[0]} {control[1]} -> {status} (positive control)")
    if status != "200":
        failures.append(f"positive control {control[0]} {control[1]} answered {status}, expected 200")
    detail = "; ".join(lines) + ("" if not failures else ". Failures: " + "; ".join(failures))
    return {"id": TENANT_ZERO_CHECK_ID, "status": "FAIL" if failures else "PASS", "detail": detail}


def request_status(server_url: str, method: str, path: str) -> int:
    """HTTP status of one request (no body is read into the report); raises URLError when the server is down."""
    data = b"{}" if method == "POST" else None
    request = urllib.request.Request(server_url + path, data=data, method=method)
    if data is not None:
        request.add_header("Content-Type", "application/json")
    try:
        with probe_opener().open(request, timeout=_REQUEST_TIMEOUT_SECONDS) as response:
            return response.status
    except urllib.error.HTTPError as error:
        return error.code


def _status(server_url: str, method: str, path: str) -> str:
    try:
        return str(request_status(server_url, method, path))
    except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
        return f"request failed ({type(error).__name__})"
