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


def test_given_empty_tests_for_sut_configuration_when_loaded_then_it_is_accepted(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry(category="sut-configuration", tests=[])]))

    assert loaded[0].tests == ()


@pytest.mark.parametrize("category", ["spec-deviation", "out-of-scope", "upstream-defect", "upstream-not-ready"])
def test_given_empty_tests_for_another_category_when_loaded_then_error(tmp_path, category):
    with pytest.raises(ConformanceError, match="tests"):
        load_named_exceptions(write(tmp_path, [entry(category=category, tests=[])]))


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
        check_tests_exist(loaded, {"other.robot::B"}, {"I_EHR_SERVICE"}, {"I_EHR_SERVICE"})


def test_given_exception_for_known_test_when_checked_then_no_error_and_nothing_is_skipped(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry()]))

    skipped = check_tests_exist(loaded, {"I_EHR_SERVICE/a.robot::A test"}, {"I_EHR_SERVICE"}, {"I_EHR_SERVICE"})

    assert skipped == []


def test_given_exception_for_suite_that_is_not_configured_when_checked_then_error_even_in_a_partial_run(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry(tests=["I_TYPO/a.robot::A"])]))

    with pytest.raises(ConformanceError, match="I_TYPO"):
        check_tests_exist(loaded, set(), {"I_EHR_SERVICE", "I_EHR_STATUS"}, {"I_EHR_SERVICE"})


def test_given_exception_for_configured_suite_not_run_when_checked_then_it_is_skipped_and_reported(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry(tests=["I_EHR_STATUS/b.robot::B"])]))

    skipped = check_tests_exist(loaded, set(), {"I_EHR_SERVICE", "I_EHR_STATUS"}, {"I_EHR_SERVICE"})

    assert skipped == ["I_EHR_STATUS/b.robot::B"]


def test_given_full_run_when_exception_lists_a_missing_test_then_it_is_an_error(tmp_path):
    loaded = load_named_exceptions(write(tmp_path, [entry(tests=["I_EHR_STATUS/b.robot::B"])]))
    suites = {"I_EHR_SERVICE", "I_EHR_STATUS"}

    with pytest.raises(ConformanceError, match="b.robot::B"):
        check_tests_exist(loaded, {"I_EHR_SERVICE/a.robot::A"}, suites, suites)
