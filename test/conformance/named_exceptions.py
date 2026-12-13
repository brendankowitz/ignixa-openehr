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
APPROVED = "approved"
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
    # Repo-relative path of a NOT RUN evidence file ({test id: [steps not run]}), checked against every run.
    evidence: str | None = None

    @property
    def approved(self) -> bool:
        """Only an approved exception classifies tests; a proposed one is pending."""
        return self.approval == APPROVED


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
    exceptions: list[NamedException],
    known_test_ids: set[str],
    configured_suites: set[str],
    suites_in_run: set[str],
) -> list[str]:
    """Validate the listed test ids against the run; return the ids that were skipped because their suite did not run.

    An id whose suite is not a configured suite is always an error (a typo must never be ignored). In a full run
    every id must exist; in a partial run only ids of suites that ran are checked.
    """
    skipped: list[str] = []
    for exception in exceptions:
        for test_id in exception.tests:
            suite = _suite_of(test_id)
            if suite not in configured_suites:
                raise ConformanceError(
                    f"Named exception {exception.id} lists test id {test_id!r} of suite {suite!r}, which is not a configured suite."
                )
            if suite not in suites_in_run:
                skipped.append(test_id)
            elif test_id not in known_test_ids:
                raise ConformanceError(f"Named exception {exception.id} lists unknown test id {test_id!r}.")
    return skipped


def exception_tests_not_run(exceptions: list[NamedException], suites_in_run: set[str]) -> list[str]:
    return [t for exception in exceptions for t in exception.tests if _suite_of(t) not in suites_in_run]


def _suite_of(test_id: str) -> str:
    return test_id.split("/", 1)[0]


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
        tests=_parse_tests(entry.get("tests"), label, allow_empty=category == "sut-configuration"),
        evidence=_parse_evidence(entry, label),
    )


def _parse_evidence(entry: dict, label: str) -> str | None:
    """An optional repo-relative POSIX path to a .json evidence file, never outside the repository."""
    if "evidence" not in entry:
        return None
    value = entry["evidence"]
    parts = value.split("/") if isinstance(value, str) else []
    if (
        not isinstance(value, str)
        or not value.endswith(".json")
        or value.startswith("/")
        or "\\" in value
        or ":" in value
        or any(part in ("", ".", "..") for part in parts)
    ):
        raise ConformanceError(
            f"Named exception {label}: 'evidence' must be a repository-relative POSIX path to a .json file."
        )
    return value


def _required_text(entry: dict, key: str, label: str) -> str:
    value = entry.get(key)
    if not isinstance(value, str) or not value.strip():
        raise ConformanceError(f"Named exception {label}: '{key}' must be a non-empty string.")
    return value


def _parse_tests(value: object, label: str, allow_empty: bool) -> tuple[str, ...]:
    if not isinstance(value, list) or not all(isinstance(item, str) and item for item in value):
        raise ConformanceError(f"Named exception {label}: 'tests' must be a list of test id strings.")
    if not value and not allow_empty:
        raise ConformanceError(
            f"Named exception {label}: 'tests' must not be empty (only a sut-configuration exception may apply to the whole run)."
        )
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
