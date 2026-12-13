"""Evidence that every leaf suite file only talked to its own tenant, read from Robot's output.xml.

Only real requests count: messages logged inside a keyword of an HTTP client library (HTTP_CLIENT_LIBRARIES, by the
enclosing keyword's library name in output.xml), never a message from BuiltIn `Log` or any other library, whatever its
text. Within those, only the exact formats of these log messages (anchored at the start of the message):
  - http.client debug:         send: b'POST /tenant/<n>/openehr/v1/ehr HTTP/1.1\\r\\nHost: 127.0.0.1:8090\\r\\n...
    (the line carries only a path, so the Host header, which http.client always sends first, gives host:port; a send
    line without it is skipped. It carries no scheme: the runner's host:port serves plain HTTP only, so it is taken
    as http://host:port)
  - urllib3 connection pool:   http://host:port "GET /tenant/<n>/openehr/v1/ehr HTTP/1.1" 200 ...
  - RequestsLibrary:           GET Request : url=http://host:port/tenant/<n>/openehr/v1/ehr ...
  - RESTinstance Output JSON:  {"request": {"method": ..., "url": "http://host:port/tenant/<n>/..."}, "response": ...}
    (parsed as JSON; only the url of the `request` object counts, never anything in a response body)
A request is evidence only when its authority (scheme://host:port) is exactly the runner's server and its path starts
with the tenant base path (`/tenant/<n>/openehr/v1`, n in canonical decimal form). A request to any other authority
(for example EHRbase's ECIS URL that FLAT tests call) is never evidence; it is counted as a foreign-host request and
reported in the check's detail. `Creating Session using : ... url=.../tenant/<n>/...` lines and `... Response : url=`
lines send nothing and are not requests; arbitrary text that merely mentions a tenant path never matches. Robot records
these messages at log levels INFO and DEBUG.
"""

import json
import re
from dataclasses import dataclass, field
from pathlib import Path
from urllib.parse import urlsplit

from robot.api import ResultVisitor

from errors import ConformanceError
from robot_results import load_execution_result, passed_through_pass_execution

TENANT_ISOLATION_CHECK_ID = "tenant-isolation"
# Names (as recorded in output.xml: the import alias when there is one) of the HTTP client libraries whose keywords
# send the suites' requests: RequestsLibrary, imported `WITH NAME R` by upstream's suite_settings.robot, and
# RESTinstance, imported as REST. The urllib3/http.client debug lines are logged under those keywords.
HTTP_CLIENT_LIBRARIES = frozenset({"RequestsLibrary", "R", "REST", "RESTinstance"})
TENANT_PLACEHOLDER = "{tenantId}"
_METHODS = r"(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)"
_SEND = re.compile(rf"send: b'{_METHODS} (/\S*) HTTP/1\.[01]\\r\\nHost: ([^\\\s']+)\\r\\n")
_URLLIB3 = re.compile(rf'(https?://[^\s"/]+) "{_METHODS} (/[^"\s]*) HTTP/\d(?:\.\d)?" \d{{3}}')
_REQUESTS_LIBRARY = re.compile(rf"{_METHODS} Request : url=(https?://[^/\s?#]+)(\S*)")


def request_target(message: str) -> tuple[str, str] | None:
    """(authority, path) of the request a single log message records, the authority as `scheme://host[:port]` in
    lower case; None for any other text."""
    text = message.lstrip()
    match = _SEND.match(text)
    if match:
        return f"http://{match.group(2)}".lower(), match.group(1)
    for shape in (_URLLIB3, _REQUESTS_LIBRARY):
        match = shape.match(text)
        if match:
            return match.group(1).lower(), match.group(2)
    url = _rest_request_url(text)
    if url is not None:
        parts = urlsplit(url)
        if parts.scheme in ("http", "https") and parts.netloc:
            return f"{parts.scheme}://{parts.netloc}".lower(), parts.path
    return None


def _rest_request_url(text: str) -> str | None:
    if not text.startswith("{"):
        return None
    try:
        document = json.loads(text)
    except ValueError:
        return None
    request = document.get("request") if isinstance(document, dict) else None
    url = request.get("url") if isinstance(request, dict) else None
    return url if isinstance(url, str) else None


def _tenant_path(base_path_template: str) -> re.Pattern:
    prefix = re.escape(base_path_template).replace(re.escape(TENANT_PLACEHOLDER), r"(0|[1-9]\d*)")
    return re.compile(prefix + r"(?=[/?#]|$)")


@dataclass(frozen=True)
class TenantObservation:
    """What the output shows per leaf file: request tenants, every leaf that ran tests, and leaves with a real pass;
    plus how many requests went to a host other than the runner's server."""

    requests: dict[str, set[int]]
    leaves: frozenset[str]
    passing: frozenset[str] = field(default_factory=frozenset)
    foreign_requests: int = 0


class _RequestObserver(ResultVisitor):
    def __init__(self, robot_root: Path, server_url: str, base_path_template: str) -> None:
        self.requests: dict[str, set[int]] = {}
        self.leaves: set[str] = set()
        self.passing: set[str] = set()
        self.foreign_requests = 0
        self._root = robot_root.resolve()
        self._authority = server_url.rstrip("/").lower()
        self._tenant_path = _tenant_path(base_path_template)
        self._files: list[str | None] = []

    def start_suite(self, suite) -> None:
        is_leaf_file = bool(suite.tests) and suite.source is not None and Path(suite.source).is_file()
        current = self._files[-1] if self._files else None
        if is_leaf_file:
            current = self._relative(suite.source)
            self.leaves.add(current)
        self._files.append(current)

    def end_suite(self, suite) -> None:
        self._files.pop()

    def visit_test(self, test) -> None:
        current = self._files[-1] if self._files else None
        if current is not None and test.passed and not passed_through_pass_execution(test):
            self.passing.add(current)
        super().visit_test(test)

    def visit_message(self, msg) -> None:
        if getattr(msg.parent, "libname", None) not in HTTP_CLIENT_LIBRARIES:
            return  # only an HTTP client library's own keyword records a request; BuiltIn Log and the rest never do
        target = request_target(msg.message)
        if target is None:
            return
        authority, path = target
        if authority != self._authority:
            self.foreign_requests += 1
            return
        current = self._files[-1] if self._files else None
        match = self._tenant_path.match(path)
        if current is not None and match:
            self.requests.setdefault(current, set()).add(int(match.group(1)))

    def _relative(self, source) -> str:
        try:
            return Path(source).resolve().relative_to(self._root).as_posix()
        except ValueError as error:
            raise ConformanceError(f"Suite source {source} is outside the staged robot tree {self._root}.") from error


def modifier_errors(output_xml: Path) -> list[str]:
    """Messages of Robot execution errors raised by a pre-run modifier (Robot logs them and carries on)."""
    errors = load_execution_result(output_xml).errors.messages
    return [message.message for message in errors if "model modifier" in message.message]


def observe_requests(output_xml: Path, robot_root: Path, server_url: str, base_path_template: str) -> TenantObservation:
    """Read one output.xml. `server_url` is the runner's server (`http://127.0.0.1:<port>`) and `base_path_template`
    the tenant base path with `{tenantId}`; only requests to both count as evidence."""
    observer = _RequestObserver(robot_root, server_url, base_path_template)
    load_execution_result(output_xml).visit(observer)
    return TenantObservation(
        observer.requests, frozenset(observer.leaves), frozenset(observer.passing), observer.foreign_requests
    )


def merge_observations(observations: list[TenantObservation]) -> TenantObservation:
    requests: dict[str, set[int]] = {}
    leaves: set[str] = set()
    passing: set[str] = set()
    for observation in observations:
        requests.update(observation.requests)
        leaves |= observation.leaves
        passing |= observation.passing
    foreign = sum(observation.foreign_requests for observation in observations)
    return TenantObservation(requests, frozenset(leaves), frozenset(passing), foreign)


def check_tenant_isolation(assigned: dict[str, int], observation: TenantObservation) -> dict:
    """FAIL on a request to a foreign tenant, when no request was seen at all, or when a leaf with a passing test
    made no request (a passing conformance test must have exercised the server).

    Leaf files with no request and no passing test, and the number of requests to hosts other than the runner's
    server (never evidence), are listed in the detail (informational only).
    """
    foreign = f"foreign-host requests: {observation.foreign_requests}"
    if not observation.requests:
        return {
            "id": TENANT_ISOLATION_CHECK_ID,
            "status": "FAIL",
            "detail": "No request to the runner's server was found in the Robot output, so tenant isolation is not "
            f"verified; run with --loglevel DEBUG (or INFO). {foreign}.",
        }
    problems = [
        f"{file} (assigned tenant {assigned[file]}) also sent a request to tenant {tenant}"
        for file in sorted(observation.requests)
        if file in assigned
        for tenant in sorted(observation.requests[file] - {assigned[file]})
    ]
    problems += [f"{file} is not an assigned leaf file" for file in sorted(set(observation.requests) - set(assigned))]
    silent = observation.leaves - set(observation.requests)
    silent_passing = sorted(silent & observation.passing)
    silent_other = sorted(silent - observation.passing)
    problems += [f"{file} has passing tests but made no request" for file in silent_passing]
    detail = (
        f"Tenant ids {min(assigned.values())}..{max(assigned.values())}: "
        f"{len(observation.requests)} of {len(assigned)} leaf suite files sent requests; {foreign}"
    )
    if problems:
        detail += "; " + "; ".join(problems)
    if silent_other:
        detail += f". Ran tests without any request and without a pass: {', '.join(silent_other)}"
    return {"id": TENANT_ISOLATION_CHECK_ID, "status": "FAIL" if problems else "PASS", "detail": detail}
