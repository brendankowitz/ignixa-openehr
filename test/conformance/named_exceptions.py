"""Named exceptions: reviewed, documented reasons why specific conformance tests are allowed to fail."""

import json
from dataclasses import dataclass
from pathlib import Path

from errors import ConformanceError

SCHEMA_VERSION = "1.0"
CATEGORIES = frozenset(
    {"spec-deviation", "out-of-scope", "upstream-defect", "upstream-not-ready", "sut-configuration"}
)
APPROVALS = frozenset({"approved", "proposed"})
_WILDCARDS = ("*", "?")


@dataclass(frozen=True)
class NamedException:
    id: str
    title: str
    category: str
    reason: str
    reference: str
    approval: str
    tests: tuple[str, ...]


def load_named_exceptions(path: Path) -> list[NamedException]:
    """Load and validate the exceptions file; every violation raises ConformanceError naming the entry."""
    document = _read_document(path)
    if document.get("schemaVersion") != SCHEMA_VERSION:
        raise ConformanceError(f"{path}: schemaVersion must be {SCHEMA_VERSION!r}.")
    entries = document.get("exceptions")
    if not isinstance(entries, list):
        raise ConformanceError(f"{path}: 'exceptions' must be a list.")
    loaded = [_parse_entry(entry, index) for index, entry in enumerate(entries)]
    _check_unique(loaded)
    return loaded


def check_tests_exist(
    exceptions: list[NamedException], known_test_ids: set[str], suites_in_run: set[str] | None = None
) -> None:
    """Every listed test must exist in the run; tests of suites outside a partial run are not checked."""
    for exception in exceptions:
        for test_id in exception.tests:
            if suites_in_run is not None and test_id.split("/", 1)[0] not in suites_in_run:
                continue
            if test_id not in known_test_ids:
                raise ConformanceError(f"Named exception {exception.id} lists unknown test id {test_id!r}.")


def _read_document(path: Path) -> dict:
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as error:
        raise ConformanceError(f"Cannot read named exceptions file {path}: {error}") from error
    try:
        document = json.loads(text)
    except json.JSONDecodeError as error:
        raise ConformanceError(f"{path} is not valid JSON: {error}") from error
    if not isinstance(document, dict):
        raise ConformanceError(f"{path}: the top level must be an object.")
    return document


def _parse_entry(entry: object, index: int) -> NamedException:
    if not isinstance(entry, dict):
        raise ConformanceError(f"Named exception #{index} must be an object.")
    label = str(entry.get("id") or f"#{index}")
    exception_id = _required_text(entry, "id", label)
    category = _required_text(entry, "category", label)
    if category not in CATEGORIES:
        raise ConformanceError(f"Named exception {label}: unknown category {category!r}.")
    approval = _required_text(entry, "approval", label)
    if approval not in APPROVALS:
        raise ConformanceError(f"Named exception {label}: unknown approval {approval!r}.")
    return NamedException(
        id=exception_id,
        title=_required_text(entry, "title", label),
        category=category,
        reason=_required_text(entry, "reason", label),
        reference=_required_text(entry, "reference", label),
        approval=approval,
        tests=_parse_tests(entry.get("tests"), label),
    )


def _required_text(entry: dict, key: str, label: str) -> str:
    value = entry.get(key)
    if not isinstance(value, str) or not value.strip():
        raise ConformanceError(f"Named exception {label}: '{key}' must be a non-empty string.")
    return value


def _parse_tests(value: object, label: str) -> tuple[str, ...]:
    if not isinstance(value, list) or not all(isinstance(item, str) and item for item in value):
        raise ConformanceError(f"Named exception {label}: 'tests' must be a list of test id strings.")
    for test_id in value:
        if any(wildcard in test_id for wildcard in _WILDCARDS):
            raise ConformanceError(f"Named exception {label}: wildcard in test id {test_id!r}; list exact ids.")
    return tuple(value)


def _check_unique(exceptions: list[NamedException]) -> None:
    seen_ids: set[str] = set()
    owner_of_test: dict[str, str] = {}
    for exception in exceptions:
        if exception.id in seen_ids:
            raise ConformanceError(f"Duplicate named exception id {exception.id}.")
        seen_ids.add(exception.id)
        for test_id in exception.tests:
            if test_id in owner_of_test:
                raise ConformanceError(
                    f"Test {test_id!r} is listed in both {owner_of_test[test_id]} and {exception.id}."
                )
            owner_of_test[test_id] = exception.id
