"""Named-exception file loading and validation."""

import json
from pathlib import Path

import pytest

from errors import ConformanceError
from named_exceptions import check_tests_exist, load_named_exceptions


def write(tmp_path: Path, exceptions: list[dict], schema_version: str = "1.0") -> Path:
    path = tmp_path / "named-exceptions.json"
    path.write_text(json.dumps({"schemaVersion": schema_version, "exceptions": exceptions}), encoding="utf-8")
    return path


def entry(**overrides) -> dict:
    base = {
        "id": "NE-001",
        "title": "Some deviation",
        "category": "spec-deviation",
        "reason": "The server follows the specification.",
        "reference": "src/Application/Ignixa.OpenEhr.Api/README.md",
        "approval": "approved",
        "tests": ["I_EHR_SERVICE/a.robot::A test"],
    }
    base.update(overrides)
    return base


def test_given_empty_exception_list_when_loaded_then_result_is_empty(tmp_path):
    assert load_named_exceptions(write(tmp_path, [])) == []


def test_given_valid_entry_when_loaded_then_fields_are_available(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry()]))

    assert [e.id for e in loaded] == ["NE-001"]
    assert loaded[0].tests == ("I_EHR_SERVICE/a.robot::A test",)
    assert loaded[0].approval == "approved"


def test_given_duplicate_ids_when_loaded_then_error_names_the_id(tmp_path):
    path = write(tmp_path, [entry(), entry(tests=["x.robot::T"])])

    with pytest.raises(ConformanceError, match="NE-001"):
        load_named_exceptions(path)


def test_given_unknown_category_when_loaded_then_error_names_category_and_id(tmp_path):
    with pytest.raises(ConformanceError, match=r"NE-001.*bogus"):
        load_named_exceptions(write(tmp_path, [entry(category="bogus")]))


def test_given_unknown_approval_when_loaded_then_error_is_raised(tmp_path):
    with pytest.raises(ConformanceError, match="approval"):
        load_named_exceptions(write(tmp_path, [entry(approval="maybe")]))


def test_given_blank_reason_when_loaded_then_error_is_raised(tmp_path):
    with pytest.raises(ConformanceError, match="reason"):
        load_named_exceptions(write(tmp_path, [entry(reason="  ")]))


def test_given_missing_reference_when_loaded_then_error_is_raised(tmp_path):
    bad = entry()
    del bad["reference"]

    with pytest.raises(ConformanceError, match="reference"):
        load_named_exceptions(write(tmp_path, [bad]))


def test_given_same_test_in_two_exceptions_when_loaded_then_error_names_the_test(tmp_path):
    path = write(tmp_path, [entry(), entry(id="NE-002")])

    with pytest.raises(ConformanceError, match="a.robot::A test"):
        load_named_exceptions(path)


def test_given_wildcard_test_id_when_loaded_then_error_is_raised(tmp_path):
    with pytest.raises(ConformanceError, match="wildcard"):
        load_named_exceptions(write(tmp_path, [entry(tests=["I_EHR_SERVICE/*::A test"])]))


def test_given_unsupported_schema_version_when_loaded_then_error_is_raised(tmp_path):
    with pytest.raises(ConformanceError, match="schemaVersion"):
        load_named_exceptions(write(tmp_path, [], schema_version="2.0"))


def test_given_missing_file_when_loaded_then_error_names_the_path(tmp_path):
    with pytest.raises(ConformanceError, match="named-exceptions.json"):
        load_named_exceptions(tmp_path / "named-exceptions.json")


def test_given_invalid_json_when_loaded_then_error_is_raised(tmp_path):
    path = tmp_path / "named-exceptions.json"
    path.write_text("{ not json", encoding="utf-8")

    with pytest.raises(ConformanceError, match="not valid JSON"):
        load_named_exceptions(path)


def test_given_exception_for_unknown_test_when_checked_then_error_names_the_test(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry()]))

    with pytest.raises(ConformanceError, match="a.robot::A test"):
        check_tests_exist(loaded, {"other.robot::B"})


def test_given_exception_for_known_test_when_checked_then_no_error(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry()]))

    check_tests_exist(loaded, {"I_EHR_SERVICE/a.robot::A test"})
