"""Evidence that every leaf suite file only talked to its own tenant, read from Robot's output.xml.

The tenant id is taken from the `/tenant/<n>/` segment of request URLs in the logged messages, which Robot records
at log levels INFO and DEBUG (RESTinstance and RequestsLibrary log the request line and URL).
"""

import re
from pathlib import Path

from robot.api import ExecutionResult, ResultVisitor

from errors import ConformanceError

TENANT_ISOLATION_CHECK_ID = "tenant-isolation"
_TENANT_IN_URL = re.compile(r"/tenant/(\d+)/")


class _TenantObserver(ResultVisitor):
    def __init__(self, robot_root: Path) -> None:
        self.observed: dict[str, set[int]] = {}
        self._root = robot_root.resolve()
        self._files: list[str | None] = []

    def start_suite(self, suite) -> None:
        is_leaf_file = bool(suite.tests) and suite.source is not None and Path(suite.source).is_file()
        self._files.append(self._relative(suite.source) if is_leaf_file else (self._files[-1] if self._files else None))

    def end_suite(self, suite) -> None:
        self._files.pop()

    def visit_message(self, msg) -> None:
        current = self._files[-1] if self._files else None
        if current is not None:
            for tenant in _TENANT_IN_URL.findall(msg.message):
                self.observed.setdefault(current, set()).add(int(tenant))

    def _relative(self, source) -> str:
        try:
            return Path(source).resolve().relative_to(self._root).as_posix()
        except ValueError as error:
            raise ConformanceError(f"Suite source {source} is outside the staged robot tree {self._root}.") from error


def modifier_errors(output_xml: Path) -> list[str]:
    """Messages of Robot execution errors raised by a pre-run modifier (Robot logs them and carries on)."""
    errors = ExecutionResult(str(output_xml)).errors.messages
    return [message.message for message in errors if "model modifier" in message.message]


def observe_request_tenants(output_xml: Path, robot_root: Path) -> dict[str, set[int]]:
    """Tenant ids seen in request URLs, per staged-relative leaf file."""
    observer = _TenantObserver(robot_root)
    ExecutionResult(str(output_xml)).visit(observer)
    return observer.observed


def check_tenant_isolation(assigned: dict[str, int], observed: dict[str, set[int]]) -> dict:
    """Every request a leaf file made must have gone to its assigned tenant; with none observed nothing is verified."""
    if not observed:
        return {
            "id": TENANT_ISOLATION_CHECK_ID,
            "status": "FAIL",
            "detail": "No request URLs were found in the Robot output; run with --loglevel DEBUG or INFO to verify tenant isolation.",
        }
    problems = [
        f"{file} (assigned tenant {assigned[file]}) also used tenant {tenant}"
        for file in sorted(observed)
        if file in assigned
        for tenant in sorted(observed[file] - {assigned[file]})
    ]
    problems += [f"{file} is not an assigned leaf file" for file in sorted(set(observed) - set(assigned))]
    detail = f"{len(observed)} of {len(assigned)} leaf suite files issued requests" + (
        "" if not problems else "; " + "; ".join(problems)
    )
    return {"id": TENANT_ISOLATION_CHECK_ID, "status": "FAIL" if problems else "PASS", "detail": detail}
