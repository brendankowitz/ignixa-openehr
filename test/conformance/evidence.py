"""Evidence for named exceptions: the ordered steps that did not run in each listed test.

An exception with an `evidence` path names a JSON file `{test id: [steps not run]}`, generated mechanically from
Robot's output.xml (`run_cnf.py --report-only <run> --write-evidence <id>`). Every run and every --report-only
compares each matching test's NOT RUN steps (report.CollectedTest.not_run) with the recorded ones; any difference,
including a missing or extra test, is a runner error, so the reason can never silently outgrow what really happened.
"""

import json
from collections.abc import Callable, Mapping
from pathlib import Path

from errors import ConformanceError
from named_exceptions import NamedException
from report import CollectedTest, matches_signature

_SHOWN_STEPS = 3


def load_not_run_evidence(path: Path, contents: bytes | None = None) -> dict[str, list[str]]:
    """Read and validate an evidence file: an object mapping test ids to non-empty lists of step names."""
    try:
        data = path.read_bytes() if contents is None else contents
        document = json.loads(data.decode("utf-8"))
    except OSError as error:
        raise ConformanceError(f"Cannot read named-exception evidence {path}: {error}") from error
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise ConformanceError(f"Named-exception evidence {path} is not valid JSON: {error}") from error
    if not isinstance(document, dict):
        raise ConformanceError(f"Named-exception evidence {path} must map test ids to lists of steps.")
    for test_id, steps in document.items():
        if not (isinstance(steps, list) and steps and all(isinstance(step, str) and step for step in steps)):
            raise ConformanceError(
                f"Named-exception evidence {path}: {test_id!r} must map to a non-empty list of step names."
            )
    return document


def not_run_evidence(exception: NamedException, tests: Mapping[str, CollectedTest]) -> dict[str, list[str]]:
    """The evidence document for `exception` from a run's results, in the exception's test order."""
    missing = [test_id for test_id in exception.tests if test_id not in tests]
    if missing:
        raise ConformanceError(f"Cannot write evidence for {exception.id}: test {missing[0]!r} is not in the run.")
    for test_id in exception.tests:
        if not matches_signature(tests[test_id], exception):
            raise ConformanceError(f"Cannot write evidence for {exception.id}: {test_id!r} does not match its signature.")
    return {test_id: list(tests[test_id].not_run) for test_id in exception.tests}


def write_not_run_evidence(path: Path, document: dict[str, list[str]]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(document, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def check_not_run_evidence(
    exceptions: list[NamedException], tests: Mapping[str, CollectedTest], suites_in_run: set[str], repo_root: Path,
    read_evidence: Callable[[Path], dict[str, list[str]]] = load_not_run_evidence,
) -> None:
    """Raise ConformanceError naming the exception and test when recorded and actual NOT RUN steps differ.

    The recorded tests must be exactly the exception's tests. Tests of suites that did not run (a --suite run) are not
    compared, as everywhere else.
    """
    for exception in exceptions:
        if exception.evidence is None:
            continue
        recorded = read_evidence(repo_root / exception.evidence)
        _check_same_tests(exception, recorded)
        for test_id in exception.tests:
            if test_id.split("/", 1)[0] not in suites_in_run:
                continue
            test = tests.get(test_id)
            if test is not None and not matches_signature(test, exception):
                continue  # A different failure is unexplained, and a real pass is stale; neither claims this evidence.
            actual = list(test.not_run) if test is not None else None
            if actual != recorded[test_id]:
                raise ConformanceError(
                    f"Named exception {exception.id}: the steps that did not run in {test_id!r} differ from "
                    f"{exception.evidence}; {_difference(recorded[test_id], actual)}. Review the run, then regenerate "
                    f"the evidence with --write-evidence {exception.id}."
                )


def _check_same_tests(exception: NamedException, recorded: dict[str, list[str]]) -> None:
    missing = [test_id for test_id in exception.tests if test_id not in recorded]
    extra = [test_id for test_id in recorded if test_id not in exception.tests]
    if missing or extra:
        parts = ([f"missing {missing[0]!r}"] if missing else []) + ([f"not listed by the exception {extra[0]!r}"] if extra else [])
        raise ConformanceError(
            f"Named exception {exception.id}: {exception.evidence} must cover exactly its tests; {'; '.join(parts)}."
        )


def _difference(recorded: list[str], actual: list[str] | None) -> str:
    if actual is None:
        return "the test has no result"
    index = next((i for i, (a, b) in enumerate(zip(recorded, actual)) if a != b), min(len(recorded), len(actual)))
    return (
        f"recorded {len(recorded)} steps, the run has {len(actual)}; first difference at step {index + 1}: "
        f"recorded {recorded[index:index + _SHOWN_STEPS]}, run {actual[index:index + _SHOWN_STEPS]}"
    )
