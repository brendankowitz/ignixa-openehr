"""Reading Robot's output.xml, turning missing or malformed files into ConformanceError."""

from pathlib import Path
from typing import NamedTuple

from robot.api import ExecutionResult
from robot.errors import DataError

from aql_difference import DIFF_MESSAGE, verified_difference
from aql_missing_fixture import verified_missing_fixture
from aql_syntax_error import SYNTAX_ERROR_FAIL_MESSAGE, verified_syntax_error
from errors import ConformanceError

_PASS_EXECUTION = "Pass Execution"
_PASS_EXECUTION_IF = "Pass Execution If"
# What BuiltIn's pass_execution logs (level INFO) just before it ends the test; `Pass Execution If` logs it only when
# its condition held.
_PASSED_LOG_PREFIX = "Execution passed with message:"


def load_execution_result(output_xml: Path):
    if not output_xml.is_file():
        raise ConformanceError(f"Robot output not found: {output_xml}")
    try:
        return ExecutionResult(str(output_xml))
    except DataError:
        # Parser details can quote raw content from the local Robot output.
        raise ConformanceError(f"Cannot read Robot output {output_xml}; inspect the local Robot output.") from None


def test_ids(suite, robot_root: Path) -> list[str]:
    """`<staged-relative file>::<test name>` of every test under `suite`, in execution order. Works on both the
    running model (TestSuiteBuilder) and the result model (output.xml)."""
    root = robot_root.resolve()
    ids = [f"{relative_source(test.parent, root)}::{test.name}" for test in suite.tests]
    for child in suite.suites:
        ids += test_ids(child, root)
    return ids


def relative_source(suite, root: Path) -> str:
    """The suite's source file relative to the (resolved) staged robot root, as a POSIX path."""
    if suite.source is None:
        raise ConformanceError(f"Suite {suite.longname!r} has no source file in the Robot output.")
    try:
        return Path(suite.source).resolve().relative_to(root).as_posix()
    except ValueError as error:
        raise ConformanceError(f"Suite source {suite.source} is outside the staged robot tree {root}.") from error


_KEYWORD_TYPES = frozenset({"KEYWORD", "SETUP", "TEARDOWN"})
_NOT_RUN = "NOT RUN"


class KeywordEvidence(NamedTuple):
    keyword: str
    status: str
    message: str
    parents: tuple[str, ...]
    proved_exception: str | None = None


def keyword_evidence(test, setup_failures: dict[str, tuple[KeywordEvidence, ...]]) -> tuple[bool, tuple[KeywordEvidence, ...]]:
    """All deepest failures, not just any matching assertion; an independent teardown failure must remain visible."""
    if test.status == "FAIL":
        failures = tuple(_failed_keywords(test))
        if not failures and test.message.startswith("Parent suite setup failed:\n"):
            suite = test.parent
            while suite is not None:
                if suite.setup and suite.setup.status == "FAIL":
                    if suite.id not in setup_failures:
                        setup_failures[suite.id] = tuple(_failed_keywords(suite.setup))
                    return True, setup_failures[suite.id]
                suite = suite.parent
        return False, failures
    if test.status == "PASS":
        return False, tuple(
            KeywordEvidence(kw.name, kw.status, msg.message.removeprefix(_PASSED_LOG_PREFIX).strip(), ())
            for kw in _pass_execution_keywords(test.body)
            for msg in kw.messages
            if msg.level == "INFO" and msg.message.startswith(_PASSED_LOG_PREFIX)
        )
    return False, ()


def _failed_keywords(item, parents=()):
    keyword = getattr(item, "type", None) in _KEYWORD_TYPES
    descendants = [
        failure
        for child in _execution_children(item)
        for failure in _failed_keywords(child, (*parents, item.kwname) if keyword else parents)
    ]
    if descendants:
        yield from descendants
    elif keyword and item.status == "FAIL":
        messages = [msg.message for msg in item.messages if msg.level == "FAIL"]
        yield KeywordEvidence(item.name, item.status, "\n".join(messages), parents, _proved_exception(item, messages))


def _proved_exception(item, messages: list[str]) -> str | None:
    """The exception ID that a structural proof of this failed keyword establishes, if its message is one we prove."""
    if messages == [DIFF_MESSAGE]:
        return verified_difference(item)
    if messages == ["OSError"]:
        return verified_missing_fixture(item)
    if messages == [SYNTAX_ERROR_FAIL_MESSAGE]:
        return verified_syntax_error(item)
    return None


def _pass_execution_keywords(items):
    for item in items:
        if getattr(item, "type", None) == "KEYWORD" and item.name == "BuiltIn.Pass Execution" and item.status == "PASS":
            yield item
        if getattr(item, "type", None) != "MESSAGE":
            yield from _pass_execution_keywords(getattr(item, "body", ()))


def not_run_steps(test) -> list[str]:
    """Full names (`library or resource.keyword`) of every keyword in the test with status NOT RUN, at any depth, in
    execution order: setup, body, teardown, each keyword's own body before the next step. Repeats are kept, so the
    list's order and counts are exactly the steps Robot recorded as not run (no arguments: they can carry data)."""
    steps: list[str] = []
    _collect_not_run(test, steps)
    return steps


def _collect_not_run(item, steps: list[str]) -> None:
    for child in _execution_children(item):
        if getattr(child, "type", None) in _KEYWORD_TYPES and child.status == _NOT_RUN:
            steps.append(child.name)
        _collect_not_run(child, steps)


def _execution_children(item):
    setup = getattr(item, "setup", None)
    if setup:
        yield setup
    for child in getattr(item, "body", ()):
        if getattr(child, "type", None) != "MESSAGE":
            yield child
    teardown = getattr(item, "teardown", None)
    if teardown:
        yield teardown


def passed_through_pass_execution(test) -> bool:
    """True when the test's body (at any nesting depth) executed BuiltIn's `Pass Execution`, or a `Pass Execution If`
    whose condition held: the test ended there with PASS without exercising anything after it.

    Read from the executed keyword tree, not from the final test message: a teardown can clear the message, and a
    real pass can carry one (`Set Test Message`). Setups and teardowns are not searched; a pass there passes only the
    setup or teardown. `Pass Execution If` is recognised by its log message, so it needs log level INFO or lower (the
    runner refuses higher levels, see robot_runner.check_log_level).
    """
    return any(_passes_execution(item) for item in test.body)


def _passes_execution(item) -> bool:
    if getattr(item, "type", None) == "KEYWORD" and item.status == "PASS" and item.libname == "BuiltIn":
        if item.kwname == _PASS_EXECUTION:
            return True
        if item.kwname == _PASS_EXECUTION_IF and any(
            getattr(child, "type", None) == "MESSAGE" and child.message.startswith(_PASSED_LOG_PREFIX)
            for child in item.body
        ):
            return True
    return any(_passes_execution(child) for child in getattr(item, "body", ()))
