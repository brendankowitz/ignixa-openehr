"""RA-4: forwarding stubs for upstream Resource imports that are one directory level too shallow.

Upstream moved the I_DEFINITION_ADL14 leaf files one level deeper without fixing their imports, so
`Resource ../_resources/keywords/<file>` resolves to `I_DEFINITION_ADL14/_resources/...`, which does not exist. For
each such import the shim writes a stub at the missing path that only imports the real file by a relative path. A
stub is used instead of a copy of `_resources` so a suite never sees two copies of the same keyword and library
files. Stubs are written only into the staged tree, never into vendor/.
"""

import os
import re
from collections.abc import Collection, Sequence
from dataclasses import dataclass
from pathlib import Path

from robot.api import get_model
from robot.parsing import ModelVisitor
from robot.parsing.model.statements import ResourceImport

from errors import ConformanceError

_SHALLOW_PREFIX = "../_resources/"
_RESOURCES_DIR = "_resources"
_VARIABLE_MARKER = re.compile(r"[$@&%]\{")
# The only suite whose leaf files upstream moved without fixing their imports (specifications-CNF 239dfb4). The
# configuration may narrow the shim to a subset of this, never widen it.
RA4_SUITE_CEILING = frozenset({"I_DEFINITION_ADL14"})


def check_allowed_suites(allowed_suites: Collection[str]) -> None:
    """Refuse layoutShim.allowedSuites beyond the RA-4 ceiling."""
    beyond = sorted(set(allowed_suites) - RA4_SUITE_CEILING)
    if beyond:
        raise ConformanceError(
            f"layoutShim.allowedSuites may only name {sorted(RA4_SUITE_CEILING)} (the RA-4 ceiling); "
            f"refused: {beyond}."
        )


@dataclass(frozen=True)
class ShimStub:
    """A stub at `path` (staged-relative) that forwards to the real resource, used by the leaf `files`."""

    path: str
    forwards_to: str
    files: tuple[str, ...]


@dataclass(frozen=True)
class UnresolvedImport:
    """A literal Resource import that does not resolve and is not shimmed; reported, never fixed."""

    file: str
    resource: str
    reason: str


@dataclass(frozen=True)
class ShimPlan:
    stubs: tuple[ShimStub, ...]
    unresolved: tuple[UnresolvedImport, ...]


def plan_layout_shim(robot_root: Path, suite_ids: Sequence[str], allowed_suites: Collection[str]) -> ShimPlan:
    """Find unresolved literal Resource imports under the suites and decide which are shimmed.

    An import is shimmed only when it has the form `../_resources/...` and the target exists under
    `<robot_root>/_resources`. When that holds in a suite outside `allowed_suites` the run is refused: the shim must
    not spread silently. `allowed_suites` itself is checked against the RA-4 ceiling first, whoever passes it.
    """
    check_allowed_suites(allowed_suites)
    stubs: dict[str, tuple[str, list[str]]] = {}
    unresolved: list[UnresolvedImport] = []
    for suite_id in suite_ids:
        for file in sorted((robot_root / suite_id).rglob("*.robot")):
            relative_file = file.relative_to(robot_root).as_posix()
            for resource in _unresolved_literal_imports(file):
                stub = _stub_for(robot_root, file, resource)
                if stub is None:
                    unresolved.append(UnresolvedImport(relative_file, resource, _reason(resource)))
                    continue
                if suite_id not in allowed_suites:
                    raise ConformanceError(
                        f"Layout shim conditions are met in suite {suite_id} (file {relative_file}, import "
                        f"{resource!r}), which is not in layoutShim.allowedSuites."
                    )
                stub_path, forwards_to = stub
                stubs.setdefault(stub_path, (forwards_to, []))[1].append(relative_file)
    planned = tuple(ShimStub(path, forwards, tuple(files)) for path, (forwards, files) in sorted(stubs.items()))
    return ShimPlan(planned, tuple(unresolved))


def apply_layout_shim(robot_root: Path, plan: ShimPlan) -> None:
    """Write the planned stubs under robot_root."""
    for stub in plan.stubs:
        target = robot_root / stub.path
        if target.exists():
            raise ConformanceError(f"Layout shim stub target already exists: {stub.path}")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(_stub_text(stub), encoding="utf-8", newline="\n")


def _unresolved_literal_imports(file: Path) -> list[str]:
    found: list[str] = []
    for statement in _resource_imports(file):
        name = statement.name
        if name and not _VARIABLE_MARKER.search(name) and not (file.parent / name).is_file():
            found.append(name)
    return found


def _resource_imports(file: Path) -> list[ResourceImport]:
    imports: list[ResourceImport] = []

    class ImportCollector(ModelVisitor):
        def visit_ResourceImport(self, node):  # noqa: N802 - Robot visitor naming
            imports.append(node)

    ImportCollector().visit(get_model(file))
    return imports


def _stub_for(robot_root: Path, file: Path, resource: str) -> tuple[str, str] | None:
    if not resource.startswith(_SHALLOW_PREFIX):
        return None
    remainder = resource[len(_SHALLOW_PREFIX):]
    real = robot_root / _RESOURCES_DIR / remainder
    if not remainder or not real.is_file():
        return None
    stub_file = (file.parent.parent / _RESOURCES_DIR / remainder).resolve()
    stub_path = stub_file.relative_to(robot_root.resolve()).as_posix()
    forwards_to = Path(os.path.relpath(real.resolve(), stub_file.parent)).as_posix()
    return stub_path, forwards_to


def _reason(resource: str) -> str:
    if not resource.startswith(_SHALLOW_PREFIX):
        return "not of the form ../_resources/..."
    return "target does not exist under _resources"


def _stub_text(stub: ShimStub) -> str:
    return (
        "*** Settings ***\n"
        "Documentation    Generated by test/conformance (RA-4): forwards to the real resource file.\n"
        f"Resource    {stub.forwards_to}\n"
    )
