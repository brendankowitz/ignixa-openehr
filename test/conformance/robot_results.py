"""Reading Robot's output.xml, turning missing or malformed files into ConformanceError."""

from pathlib import Path

from robot.api import ExecutionResult
from robot.errors import DataError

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
    except DataError as error:
        raise ConformanceError(f"Cannot read Robot output {output_xml}: {error}") from error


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
