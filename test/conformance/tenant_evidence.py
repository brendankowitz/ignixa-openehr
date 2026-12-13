"""Evidence that every leaf suite file only talked to its own tenant, read from Robot's output.xml.

Only real requests count, and only the exact formats of these log messages (anchored at the start of the message):
  - http.client debug:         send: b'POST /tenant/<n>/openehr/v1/ehr HTTP/1.1...
  - urllib3 connection pool:   http://host:port "GET /tenant/<n>/openehr/v1/ehr HTTP/1.1" 200 ...
  - RequestsLibrary:           GET Request : url=http://host:port/tenant/<n>/openehr/v1/ehr ...
  - RESTinstance Output JSON:  {"request": {"method": ..., "url": "http://host:port/tenant/<n>/..."}, "response": ...}
    (parsed as JSON; only the url of the `request` object counts, never anything in a response body)
`Creating Session using : ... url=.../tenant/<n>/...` lines and `... Response : url=` lines send nothing and are not
evidence; arbitrary text that merely mentions a tenant path never matches. Robot records these messages at log
levels INFO and DEBUG.
"""

import json
import re
from dataclasses import dataclass, field
from pathlib import Path

from robot.api import ResultVisitor

from errors import ConformanceError
from robot_results import load_execution_result

TENANT_ISOLATION_CHECK_ID = "tenant-isolation"
_METHODS = r"(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)"
_TENANT_URL = re.compile(r"https?://[^/\s\"]+/tenant/(\d+)/")
_LINE_SHAPES = (
    re.compile(rf"send: b'{_METHODS} /tenant/(\d+)/"),
    re.compile(rf'https?://[^\s"]+ "{_METHODS} /tenant/(\d+)/[^"\s]* HTTP/\d(?:\.\d)?" \d{{3}}'),
    re.compile(rf"{_METHODS} Request : url=https?://[^/\s]+/tenant/(\d+)/"),
)


def request_tenants(message: str) -> set[int]:
    """Tenant ids of the request(s) a single log message records; empty for any other text."""
    text = message.lstrip()
    for shape in _LINE_SHAPES:
        match = shape.match(text)
        if match:
            return {int(match.group(1))}
    url = _rest_request_url(text)
    if url is not None:
        match = _TENANT_URL.match(url)
        if match:
            return {int(match.group(1))}
    return set()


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


@dataclass(frozen=True)
class TenantObservation:
    """What the output shows per leaf file: request tenants, every leaf that ran tests, and leaves with a pass."""

    requests: dict[str, set[int]]
    leaves: frozenset[str]
    passing: frozenset[str] = field(default_factory=frozenset)


class _RequestObserver(ResultVisitor):
    def __init__(self, robot_root: Path) -> None:
        self.requests: dict[str, set[int]] = {}
        self.leaves: set[str] = set()
        self.passing: set[str] = set()
        self._root = robot_root.resolve()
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
        if current is not None and test.passed and not test.message:  # a pass with a message is vacuous
            self.passing.add(current)
        super().visit_test(test)

    def visit_message(self, msg) -> None:
        current = self._files[-1] if self._files else None
        if current is None:
            return
        for tenant in request_tenants(msg.message):
            self.requests.setdefault(current, set()).add(tenant)

    def _relative(self, source) -> str:
        try:
            return Path(source).resolve().relative_to(self._root).as_posix()
        except ValueError as error:
            raise ConformanceError(f"Suite source {source} is outside the staged robot tree {self._root}.") from error


def modifier_errors(output_xml: Path) -> list[str]:
    """Messages of Robot execution errors raised by a pre-run modifier (Robot logs them and carries on)."""
    errors = load_execution_result(output_xml).errors.messages
    return [message.message for message in errors if "model modifier" in message.message]


def observe_requests(output_xml: Path, robot_root: Path) -> TenantObservation:
    observer = _RequestObserver(robot_root)
    load_execution_result(output_xml).visit(observer)
    return TenantObservation(observer.requests, frozenset(observer.leaves), frozenset(observer.passing))


def merge_observations(observations: list[TenantObservation]) -> TenantObservation:
    requests: dict[str, set[int]] = {}
    leaves: set[str] = set()
    passing: set[str] = set()
    for observation in observations:
        requests.update(observation.requests)
        leaves |= observation.leaves
        passing |= observation.passing
    return TenantObservation(requests, frozenset(leaves), frozenset(passing))


def check_tenant_isolation(assigned: dict[str, int], observation: TenantObservation) -> dict:
    """FAIL on a request to a foreign tenant, when no request was seen at all, or when a leaf with a passing test
    made no request (a passing conformance test must have exercised the server).

    Leaf files with no request and no passing test are listed in the detail (informational only).
    """
    if not observation.requests:
        return {
            "id": TENANT_ISOLATION_CHECK_ID,
            "status": "FAIL",
            "detail": "No request was found in the Robot output, so tenant isolation is not verified; "
            "run with --loglevel DEBUG (or INFO).",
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
        f"{len(observation.requests)} of {len(assigned)} leaf suite files sent requests"
    )
    if problems:
        detail += "; " + "; ".join(problems)
    if silent_other:
        detail += f". Ran tests without any request and without a pass: {', '.join(silent_other)}"
    return {"id": TENANT_ISOLATION_CHECK_ID, "status": "FAIL" if problems else "PASS", "detail": detail}
