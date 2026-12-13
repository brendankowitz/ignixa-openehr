"""Reading Robot's output.xml, turning missing or malformed files into ConformanceError."""

from pathlib import Path

from robot.api import ExecutionResult
from robot.errors import DataError

from errors import ConformanceError


def load_execution_result(output_xml: Path):
    if not output_xml.is_file():
        raise ConformanceError(f"Robot output not found: {output_xml}")
    try:
        return ExecutionResult(str(output_xml))
    except DataError as error:
        raise ConformanceError(f"Cannot read Robot output {output_xml}: {error}") from error
