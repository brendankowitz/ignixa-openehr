"""Runner check that runs outside Robot: tenant zero is unreachable."""

import threading
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import pytest

import runner_checks
from errors import ConformanceError
from runner_checks import check_tenant_zero_unreachable, check_tenants_empty

TEMPLATE = "/tenant/{tenantId}/openehr/v1"


class StubServer:
    def __init__(self, statuses: dict[str, int]):
        """statuses maps the tenant path segment (e.g. '0', '1') to the status the stub answers with."""
        owner = self

        class Handler(BaseHTTPRequestHandler):
            def _answer(self):
                owner.requests.append(f"{self.command} {self.path}")
                tenant = self.path.split("/")[2]
                self.send_response(statuses.get(tenant, 404))
                self.send_header("Content-Length", "0")
                self.end_headers()

            do_GET = do_POST = do_OPTIONS = _answer

            def log_message(self, *args):
                pass

        self.requests: list[str] = []
        self._server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self._server.server_port}"
        threading.Thread(target=self._server.serve_forever, daemon=True).start()

    def close(self):
        self._server.shutdown()
        self._server.server_close()


@pytest.fixture
def stub():
    servers = []

    def make(statuses):
        server = StubServer(statuses)
        servers.append(server)
        return server

    yield make
    for server in servers:
        server.close()


def test_given_tenant_zero_answering_404_and_the_control_tenant_200_when_checked_then_pass_with_each_request_listed(stub):
    server = stub({"1": 200})

    result = check_tenant_zero_unreachable(server.url, TEMPLATE)

    assert result["id"] == "tenant-zero-unreachable"
    assert result["status"] == "PASS"
    assert "OPTIONS /tenant/0/openehr/v1/ -> 404" in result["detail"]
    assert "POST /tenant/0/openehr/v1/ehr -> 404" in result["detail"]
    assert "GET /tenant/00/openehr/v1/ehr/" in result["detail"]
    assert "OPTIONS /tenant/1/openehr/v1/ -> 200" in result["detail"]


def test_given_a_non_default_control_tenant_when_checked_then_the_positive_control_uses_it(stub):
    server = stub({"5001": 200})

    result = check_tenant_zero_unreachable(server.url, TEMPLATE, control_tenant_id=5001)

    assert result["status"] == "PASS"
    assert "OPTIONS /tenant/5001/openehr/v1/ -> 200" in result["detail"]


def test_given_tenant_zero_answering_200_when_checked_then_fail(stub):
    server = stub({"0": 200, "1": 200})

    assert check_tenant_zero_unreachable(server.url, TEMPLATE)["status"] == "FAIL"


def test_given_positive_control_not_200_when_checked_then_fail_not_pass(stub):
    server = stub({})

    result = check_tenant_zero_unreachable(server.url, TEMPLATE)

    assert result["status"] == "FAIL"
    assert "control" in result["detail"].lower()


def test_given_unreachable_server_when_checked_then_fail_with_the_error_class(monkeypatch):
    def refuse(*_):
        raise urllib.error.URLError("connection refused")

    monkeypatch.setattr(runner_checks, "request_status", refuse)

    result = check_tenant_zero_unreachable("http://127.0.0.1:1", TEMPLATE)

    assert result["status"] == "FAIL"
    assert "URLError" in result["detail"]


# --- the runner's own probes never use a proxy -------------------------------------------------------------------


def test_given_proxy_settings_in_the_environment_when_the_probe_opener_is_built_then_it_has_no_proxy_handler(monkeypatch):
    monkeypatch.setenv("HTTP_PROXY", "http://proxy.invalid:3128")
    monkeypatch.setenv("HTTPS_PROXY", "http://proxy.invalid:3128")

    opener = runner_checks.probe_opener()

    assert not any(isinstance(handler, urllib.request.ProxyHandler) for handler in opener.handlers)


def test_given_a_dead_proxy_in_the_environment_when_probing_the_local_server_then_the_request_goes_direct(stub, monkeypatch):
    for name in ("NO_PROXY", "no_proxy"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv("HTTP_PROXY", "http://127.0.0.1:9")  # nothing listens: a proxied request would fail
    monkeypatch.setattr(urllib.request, "_opener", None)  # urlopen's cached opener would hide the proxy setting
    server = stub({"1": 200})

    assert runner_checks.request_status(server.url, "OPTIONS", "/tenant/1/openehr/v1/") == 200
    assert server.requests == ["OPTIONS /tenant/1/openehr/v1/"]


# --- tenant range preflight (SQL Server) ------------------------------------------------------------------------


def fetch_from(answers: dict[int, tuple[int, object]]):
    requested = []

    def fetch(url: str, path: str):
        requested.append(path)
        tenant = int(path.split("/")[2])
        return answers.get(tenant, (200, []))

    fetch.requested = requested
    return fetch


def test_given_empty_template_lists_when_range_is_checked_then_every_tenant_is_asked_at_the_template_list_route():
    fetch = fetch_from({})

    check_tenants_empty("http://h", TEMPLATE, [5001, 5002, 5003], fetch)

    assert fetch.requested == [
        "/tenant/5001/openehr/v1/definition/template/adl1.4",
        "/tenant/5002/openehr/v1/definition/template/adl1.4",
        "/tenant/5003/openehr/v1/definition/template/adl1.4",
    ]


def test_given_a_non_empty_list_when_range_is_checked_then_it_fails_with_the_dedicated_database_advice():
    fetch = fetch_from({5002: (200, [{"template_id": "t"}])})

    with pytest.raises(ConformanceError, match="tenant range not empty; use a dedicated empty database"):
        check_tenants_empty("http://h", TEMPLATE, [5001, 5002], fetch)


def test_given_a_non_list_answer_when_range_is_checked_then_it_fails():
    with pytest.raises(ConformanceError, match="tenant range not empty"):
        check_tenants_empty("http://h", TEMPLATE, [5001], fetch_from({5001: (200, {"x": 1})}))


def test_given_an_error_status_when_range_is_checked_then_it_fails_naming_the_status_and_tenant():
    with pytest.raises(ConformanceError, match=r"tenant 5001.*500"):
        check_tenants_empty("http://h", TEMPLATE, [5001], fetch_from({5001: (500, None)}))
