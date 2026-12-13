"""Staging of a run directory: the robot tree copy, the test-data overlay, leaf-suite discovery and tenant ids.

The vendored tree is never a working directory: upstream tests write temporary files into test_data_sets, so every
run works on a copy under test/conformance/.work/<run-id>/.
"""

import filecmp
import os
import re
import secrets
import shutil
from collections.abc import Callable, Iterable, Sequence
from datetime import datetime, timezone
from pathlib import Path

from errors import ConformanceError

WINDOWS_PATH_LIMIT = 250
_MIN_SQL_TENANT_ID = 1_000_000
_MAX_TENANT_ID = 2_000_000_000
_TEST_CASES_HEADER = re.compile(r"^\*+\s*test\s+cases?\s*\**\s*$", re.IGNORECASE | re.MULTILINE)
_ROBOT_SUFFIX = ".robot"
_INIT_FILE = "__init__.robot"


def assign_tenants(leaf_files: Iterable[str], first_id: int = 1) -> dict[str, int]:
    """Give each leaf suite file its own tenant: consecutive ids from first_id in sorted path order."""
    ordered = sorted(leaf_files)
    if len(set(ordered)) != len(ordered):
        raise ConformanceError("Duplicate leaf suite file paths while assigning tenants.")
    return {path: tenant_id for tenant_id, path in enumerate(ordered, start=first_id)}


def first_tenant_id(storage: str, tenant_count: int, randbelow: Callable[[int], int] = secrets.randbelow) -> int:
    """First tenant id of a run: 1 for the in-memory store; random in [1,000,000, 2,000,000,000 - N] for SQL Server.

    SQL Server keeps tenant data between runs and the runner never deletes data, so a re-used tenant id would see an
    earlier run's templates and EHRs. The range is drawn at random (not from the clock, which two runs could share)
    and the runner checks that every tenant in it is empty before running; see check_tenants_empty. The largest id
    stays below 2**31, the range of the tenant id type.
    """
    if storage != "SqlServer":
        return 1
    span = _MAX_TENANT_ID - tenant_count - _MIN_SQL_TENANT_ID + 1
    return _MIN_SQL_TENANT_ID + randbelow(span)


def find_leaf_files(robot_root: Path, suite_ids: Sequence[str]) -> list[str]:
    """Staged-relative POSIX paths of the .robot files under the given suites that define test cases, sorted."""
    leaves: list[str] = []
    for suite_id in suite_ids:
        suite_dir = robot_root / suite_id
        if not suite_dir.is_dir():
            raise ConformanceError(f"Suite directory {suite_id} not found under {robot_root}.")
        for path in suite_dir.rglob(f"*{_ROBOT_SUFFIX}"):
            if path.name != _INIT_FILE and _defines_test_cases(path):
                leaves.append(path.relative_to(robot_root).as_posix())
    return sorted(leaves)


def stage_robot_tree(vendor_robot: Path, stage: Path) -> Path:
    """Copy the vendored robot tree to <stage>/robot and return that path."""
    if not vendor_robot.is_dir():
        raise ConformanceError(f"Vendored robot tree not found: {vendor_robot}")
    target = stage / "robot"
    shutil.copytree(vendor_robot, target)
    return target


def overlay_data(overlay_roots: Sequence[Path], data_dir: Path) -> int:
    """Copy each overlay folder's data directories into data_dir; return the number of files copied.

    Top-level files and dot-directories of an overlay folder (LICENSE, SOURCE.md, .gitattributes, ...) are
    housekeeping, not test data. A destination file with different bytes is an error, never overwritten.
    """
    copied = 0
    for root in overlay_roots:
        if not root.is_dir():
            raise ConformanceError(f"Overlay folder not found: {root}")
        for data_root in _overlay_data_roots(root):
            copied += _overlay_directory(data_root, data_dir / data_root.name, data_dir)
    return copied


def _overlay_data_roots(root: Path) -> list[Path]:
    """The data directories of an overlay folder: its top-level directories except dot-directories."""
    return sorted(p for p in root.iterdir() if p.is_dir() and not p.name.startswith("."))


def _overlay_directory(source_dir: Path, target_dir: Path, data_dir: Path) -> int:
    copied = 0
    for source in sorted(p for p in source_dir.rglob("*") if p.is_file()):
        target = target_dir / source.relative_to(source_dir)
        if target.exists():
            if not filecmp.cmp(source, target, shallow=False):
                relative = target.relative_to(data_dir).as_posix()
                raise ConformanceError(f"Overlay would overwrite {relative} with different bytes (from {source}).")
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
        copied += 1
    return copied


def check_staged_path_lengths(stage: Path, limit: int = WINDOWS_PATH_LIMIT, enforce: bool | None = None) -> int:
    """Return the length of the longest absolute path under the stage; on Windows fail if it exceeds `limit`.

    Windows tools (Python's open, Robot's file keywords) hit MAX_PATH-style failures with long paths, and upstream
    suites write temporary files into the data directories. This is the check after staging; the preflight below
    runs before anything is copied.
    """
    longest = max((p for p in stage.rglob("*")), key=lambda p: len(str(p)), default=None)
    return _enforce_path_limit(longest, limit, enforce)


def longest_planned_path(stage: Path, vendor_robot: Path, overlay_roots: Sequence[Path]) -> Path | None:
    """The longest absolute path the staging would create, computed from the sources without copying anything."""
    planned = [stage / "robot" / p.relative_to(vendor_robot) for p in vendor_robot.rglob("*") if p.is_file()]
    data_dir = stage / "robot" / "_resources" / "test_data_sets"
    for root in overlay_roots:
        if not root.is_dir():
            raise ConformanceError(f"Overlay folder not found: {root}")
        for data_root in _overlay_data_roots(root):
            planned += [data_dir / data_root.name / p.relative_to(data_root) for p in data_root.rglob("*") if p.is_file()]
    return max(planned, key=lambda p: len(str(p)), default=None)


def check_planned_path_lengths(
    stage: Path,
    vendor_robot: Path,
    overlay_roots: Sequence[Path],
    limit: int = WINDOWS_PATH_LIMIT,
    enforce: bool | None = None,
) -> int:
    """Preflight: fail (on Windows) before copying when a planned staged path would exceed the limit."""
    if not vendor_robot.is_dir():
        raise ConformanceError(f"Vendored robot tree not found: {vendor_robot}")
    return _enforce_path_limit(longest_planned_path(stage, vendor_robot, overlay_roots), limit, enforce)


def _enforce_path_limit(longest: Path | None, limit: int, enforce: bool | None) -> int:
    length = len(str(longest)) if longest is not None else 0
    enforced = (os.name == "nt") if enforce is None else enforce
    if enforced and length > limit:
        raise ConformanceError(
            f"Staged path exceeds the limit of {limit} characters ({length}): {longest}. "
            "Use a shorter checkout path for this worktree."
        )
    return length


def new_run_id(now: datetime) -> str:
    """Short UTC run id (MMDDTHHMMSS, 11 characters): the stage path is kept short on purpose."""
    return now.astimezone(timezone.utc).strftime("%m%dT%H%M%S")


def _defines_test_cases(path: Path) -> bool:
    return _TEST_CASES_HEADER.search(path.read_text(encoding="utf-8", errors="replace")) is not None
