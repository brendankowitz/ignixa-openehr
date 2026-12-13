"""Evidence that every leaf suite file only talked to its own tenant, read from Robot's output.xml.

Only real requests count. Three logged shapes carry the request target and the tenant segment of its path:
  - http.client debug:        send: b'POST /tenant/<n>/openehr/v1/ehr HTTP/1.1...
  - urllib3 connection pool:  http://host:port "GET /tenant/<n>/openehr/v1/ehr HTTP/1.1" 200 ...
  - RESTinstance request JSON: "url": "http://host:port/tenant/<n>/openehr/v1/ehr"
`Creating Session using : ... url=.../tenant/<n>/...` lines (RequestsLibrary) name a base URL but send nothing, so
they are deliberately not evidence. Robot records these lines at log levels INFO and DEBUG.
"""

import re
from dataclasses import dataclass
from pathlib import Path

from robot.api import ResultVisitor

from errors import ConformanceError
from robot_results import load_execution_result

TENANT_ISOLATION_CHECK_ID = "tenant-isolation"
_METHODS = r"(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)"
_REQUEST_SHAPES = (
    re.compile(rf"send: b'{_METHODS} /tenant/(\d+)/"),
    re.compile(rf'"{_METHODS} /tenant/(\d+)/[^"]* HTTP/\d(?:\.\d)?" \d{{3}}'),
    re.compile(r'"url": "https?://[^"/]+/tenant/(\d+)/'),
)


@dataclass(frozen=True)
class TenantObservation:
    """Tenant ids of requests seen per leaf file, and every leaf file that ran tests (with or without requests)."""

    requests: dict[str, set[int]]
    leaves: frozenset[str]


class _RequestObserver(ResultVisitor):
    def __init__(self, robot_root: Path) -> None:
        self.requests: dict[str, set[int]] = {}
        self.leaves: set[str] = set()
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

    def visit_message(self, msg) -> None:
        current = self._files[-1] if self._files else None
        if current is None:
            return
        for shape in _REQUEST_SHAPES:
            for tenant in shape.findall(msg.message):
                self.requests.setdefault(current, set()).add(int(tenant))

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
    return TenantObservation(observer.requests, frozenset(observer.leaves))


def merge_observations(observations: list[TenantObservation]) -> TenantObservation:
    requests: dict[str, set[int]] = {}
    leaves: set[str] = set()
    for observation in observations:
        requests.update(observation.requests)
        leaves |= observation.leaves
    return TenantObservation(requests, frozenset(leaves))


def check_tenant_isolation(assigned: dict[str, int], observation: TenantObservation) -> dict:
    """FAIL if any request went to a tenant other than the file's own, or if no request was seen at all.

    Leaf files that ran tests but made no request are listed in the detail (informational only).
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
    silent = sorted(observation.leaves - set(observation.requests))
    detail = (
        f"Tenant ids {min(assigned.values())}..{max(assigned.values())}: "
        f"{len(observation.requests)} of {len(assigned)} leaf suite files sent requests"
    )
    if problems:
        detail += "; " + "; ".join(problems)
    if silent:
        detail += f". Ran tests without any request: {', '.join(silent)}"
    return {"id": TENANT_ISOLATION_CHECK_ID, "status": "FAIL" if problems else "PASS", "detail": detail}
