"""Reading Robot's output.xml: a missing or malformed file is a runner error, not a traceback."""

import pytest

from errors import ConformanceError
from robot_results import load_execution_result
from report import collect_tests
from tenant_evidence import modifier_errors, observe_requests


def test_given_missing_output_when_loaded_then_error_names_the_file(tmp_path):
    with pytest.raises(ConformanceError, match="output.xml"):
        load_execution_result(tmp_path / "output.xml")


def test_given_malformed_output_when_loaded_then_conformance_error_not_a_robot_exception(tmp_path):
    (tmp_path / "output.xml").write_text("<robot><suite>", encoding="utf-8")

    with pytest.raises(ConformanceError, match="output.xml"):
        load_execution_result(tmp_path / "output.xml")


@pytest.mark.parametrize("reader", ["collect", "observe", "modifier_errors"])
def test_given_malformed_output_when_read_by_any_consumer_then_conformance_error(tmp_path, reader):
    output = tmp_path / "output.xml"
    output.write_text("not xml at all", encoding="utf-8")
    readers = {
        "collect": lambda: collect_tests(output, tmp_path, "vendor"),
        "observe": lambda: observe_requests(output, tmp_path, "http://127.0.0.1:8090", "/tenant/{tenantId}/openehr/v1"),
        "modifier_errors": lambda: modifier_errors(output),
    }

    with pytest.raises(ConformanceError):
        readers[reader]()
