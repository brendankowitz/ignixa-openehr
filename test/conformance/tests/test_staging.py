"""Staging: tenant assignment, leaf-suite discovery, the staged copy and the data overlay."""

from datetime import datetime, timezone
from pathlib import Path

import pytest

from errors import ConformanceError
from staging import (
    assign_tenants,
    check_planned_path_lengths,
    check_staged_path_lengths,
    find_leaf_files,
    first_tenant_id,
    longest_planned_path,
    new_run_id,
    overlay_data,
    stage_robot_tree,
)


def write(path: Path, text: str = "x", data: bytes | None = None) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    if data is not None:
        path.write_bytes(data)
    else:
        path.write_text(text, encoding="utf-8")
    return path


# --- tenant assignment ------------------------------------------------------------------------------------------


def test_given_leaf_files_when_tenants_assigned_then_ids_run_from_one_in_sorted_path_order():
    tenants = assign_tenants(["B/z.robot", "A/b.robot", "A/a.robot"])

    assert tenants == {"A/a.robot": 1, "A/b.robot": 2, "B/z.robot": 3}


def test_given_same_files_in_any_order_when_tenants_assigned_then_result_is_identical():
    files = ["S/c.robot", "S/a.robot", "T/a.robot", "S/b.robot"]

    assert assign_tenants(files) == assign_tenants(list(reversed(files)))


def test_given_duplicate_paths_when_tenants_assigned_then_error():
    with pytest.raises(ConformanceError, match="Duplicate"):
        assign_tenants(["A/a.robot", "A/a.robot"])


def test_given_no_files_when_tenants_assigned_then_result_is_empty():
    assert assign_tenants([]) == {}


# --- leaf discovery -----------------------------------------------------------------------------------------------


def test_given_suite_tree_when_leaf_files_found_then_only_files_with_test_cases_are_returned(tmp_path):
    root = tmp_path / "robot"
    write(root / "S" / "__init__.robot", "*** Settings ***\nSuite Setup    Log    x\n")
    write(root / "S" / "sub" / "a.robot", "*** Test Cases ***\nA\n    Log    x\n")
    write(root / "S" / "sub" / "keywords.robot", "*** Keywords ***\nK\n    Log    x\n")
    write(root / "S" / "b.robot", "*** test case ***\nB\n    Log    x\n")
    write(root / "Other" / "c.robot", "*** Test Cases ***\nC\n    Log    x\n")

    assert find_leaf_files(root, ["S"]) == ["S/b.robot", "S/sub/a.robot"]


def test_given_missing_suite_directory_when_leaf_files_found_then_error_names_the_suite(tmp_path):
    (tmp_path / "robot").mkdir()

    with pytest.raises(ConformanceError, match="I_MISSING"):
        find_leaf_files(tmp_path / "robot", ["I_MISSING"])


# --- staging the robot tree ----------------------------------------------------------------------------------------


def test_given_vendor_tree_when_staged_then_files_are_copied_and_vendor_is_untouched(tmp_path):
    vendor = tmp_path / "vendor" / "robot"
    write(vendor / "S" / "a.robot", "content")
    stage = tmp_path / ".work" / "run1"

    stage_robot_tree(vendor, stage)

    assert (stage / "robot" / "S" / "a.robot").read_text(encoding="utf-8") == "content"
    assert (vendor / "S" / "a.robot").read_text(encoding="utf-8") == "content"


def test_given_missing_vendor_tree_when_staged_then_error_names_the_path(tmp_path):
    with pytest.raises(ConformanceError, match="not-there"):
        stage_robot_tree(tmp_path / "not-there", tmp_path / "stage")


# --- staged path length -------------------------------------------------------------------------------------------


def test_given_staged_path_longer_than_limit_when_checked_then_error_names_the_longest_path(tmp_path):
    write(tmp_path / "robot" / "short.robot", "x")
    long_file = write(tmp_path / "robot" / "deep" / ("n" * 40 + ".json"), "x")

    with pytest.raises(ConformanceError) as error:
        check_staged_path_lengths(tmp_path, limit=len(str(long_file)) - 1, enforce=True)

    assert str(long_file) in str(error.value)
    assert f"limit of {len(str(long_file)) - 1}" in str(error.value)


def test_given_staged_path_exactly_at_limit_when_checked_then_it_is_accepted(tmp_path):
    long_file = write(tmp_path / "robot" / "deep" / "file.json", "x")

    assert check_staged_path_lengths(tmp_path, limit=len(str(long_file)), enforce=True) == len(str(long_file))


def test_given_enforcement_off_when_checked_then_long_paths_are_only_measured(tmp_path):
    long_file = write(tmp_path / "robot" / "deep" / "file.json", "x")

    assert check_staged_path_lengths(tmp_path, limit=1, enforce=False) == len(str(long_file))


def test_given_empty_stage_when_checked_then_longest_is_zero(tmp_path):
    assert check_staged_path_lengths(tmp_path, limit=10, enforce=True) == 0


# --- planned paths (checked before anything is copied) ------------------------------------------------------------


def planned_tree(tmp_path: Path):
    vendor_robot = tmp_path / "vendor" / "robot"
    write(vendor_robot / "S" / "a.robot")
    write(vendor_robot / "_resources" / "test_data_sets" / "x" / "deep" / ("n" * 30 + ".json"))
    overlay = tmp_path / "vendor" / "compositions"
    write(overlay / "LICENSE")
    write(overlay / "ehr" / "valid" / ("o" * 50 + ".json"))
    return vendor_robot, [overlay], tmp_path / "stage"


def test_given_planned_paths_when_longest_is_computed_then_overlay_files_are_placed_under_test_data_sets(tmp_path):
    vendor_robot, overlays, stage = planned_tree(tmp_path)

    longest = longest_planned_path(stage, vendor_robot, overlays)

    expected = stage / "robot" / "_resources" / "test_data_sets" / "ehr" / "valid" / ("o" * 50 + ".json")
    assert longest == expected


def test_given_planned_path_over_limit_when_preflighted_then_error_names_it_and_nothing_was_created(tmp_path):
    vendor_robot, overlays, stage = planned_tree(tmp_path)
    expected = stage / "robot" / "_resources" / "test_data_sets" / "ehr" / "valid" / ("o" * 50 + ".json")

    with pytest.raises(ConformanceError) as error:
        check_planned_path_lengths(stage, vendor_robot, overlays, limit=len(str(expected)) - 1, enforce=True)

    assert str(expected) in str(error.value)
    assert not stage.exists()


def test_given_planned_paths_within_limit_when_preflighted_then_the_longest_length_is_returned(tmp_path):
    vendor_robot, overlays, stage = planned_tree(tmp_path)
    expected = stage / "robot" / "_resources" / "test_data_sets" / "ehr" / "valid" / ("o" * 50 + ".json")

    assert check_planned_path_lengths(stage, vendor_robot, overlays, limit=len(str(expected)), enforce=True) == len(
        str(expected)
    )


# --- tenant ids ---------------------------------------------------------------------------------------------------


def test_given_first_id_when_tenants_assigned_then_ids_start_there():
    assert assign_tenants(["B/b.robot", "A/a.robot"], first_id=5001) == {"A/a.robot": 5001, "B/b.robot": 5002}


def test_given_in_memory_storage_when_first_tenant_id_chosen_then_it_is_one():
    assert first_tenant_id("InMemory", datetime(2026, 12, 14, 1, 0, tzinfo=timezone.utc)) == 1


def test_given_sql_server_storage_when_first_tenant_id_chosen_then_it_derives_from_epoch_minutes():
    now = datetime(2026, 12, 14, 1, 0, tzinfo=timezone.utc)
    minutes = int(now.timestamp() // 60)

    assert first_tenant_id("SqlServer", now) == (minutes % 1_000_000) * 1000 + 1


def test_given_sql_server_runs_one_minute_apart_when_first_tenant_ids_chosen_then_their_ranges_do_not_overlap():
    first = datetime(2026, 12, 14, 1, 0, tzinfo=timezone.utc)
    later = datetime(2026, 12, 14, 1, 1, tzinfo=timezone.utc)

    assert first_tenant_id("SqlServer", later) - first_tenant_id("SqlServer", first) == 1000


def test_given_any_minute_when_sql_server_first_tenant_id_chosen_then_a_full_range_fits_in_an_int32():
    latest = datetime.fromtimestamp(999_999 * 60, tz=timezone.utc)

    assert first_tenant_id("SqlServer", latest) + 999 < 2**31


def test_given_instant_when_run_id_created_then_it_is_short_utc_and_sortable():
    run_id = new_run_id(datetime(2026, 12, 14, 1, 35, 7, tzinfo=timezone.utc))

    assert run_id == "1214T013507"
    assert len(run_id) <= 12


# --- overlay ------------------------------------------------------------------------------------------------------



def test_given_overlay_folders_when_applied_then_data_dirs_are_copied_and_housekeeping_files_are_not(tmp_path):
    templates = tmp_path / "templates"
    write(templates / "valid_templates" / "a" / "t.opt", "opt")
    write(templates / "LICENSE", "license")
    write(templates / "SOURCE.md", "source")
    write(templates / ".gitignore", "x")
    compositions = tmp_path / "compositions"
    write(compositions / "ehr" / "valid" / "e.json", "{}")
    data = tmp_path / "stage" / "robot" / "_resources" / "test_data_sets"
    data.mkdir(parents=True)

    copied = overlay_data([templates, compositions], data)

    assert copied == 2
    assert (data / "valid_templates" / "a" / "t.opt").read_text(encoding="utf-8") == "opt"
    assert (data / "ehr" / "valid" / "e.json").exists()
    assert sorted(p.name for p in data.iterdir()) == ["ehr", "valid_templates"]


def test_given_overlay_file_identical_to_existing_when_applied_then_it_is_accepted(tmp_path):
    overlay = tmp_path / "o"
    write(overlay / "ehr" / "valid" / "e.json", data=b"same")
    data = tmp_path / "data"
    write(data / "ehr" / "valid" / "e.json", data=b"same")

    assert overlay_data([overlay], data) == 0
    assert (data / "ehr" / "valid" / "e.json").read_bytes() == b"same"


def test_given_overlay_file_with_different_bytes_when_applied_then_error_names_the_file(tmp_path):
    overlay = tmp_path / "o"
    write(overlay / "ehr" / "valid" / "e.json", data=b"new")
    data = tmp_path / "data"
    write(data / "ehr" / "valid" / "e.json", data=b"old")

    with pytest.raises(ConformanceError, match="ehr/valid/e.json"):
        overlay_data([overlay], data)


def test_given_two_overlays_with_conflicting_bytes_when_applied_then_error(tmp_path):
    first, second = tmp_path / "a", tmp_path / "b"
    write(first / "query" / "q.json", data=b"1")
    write(second / "query" / "q.json", data=b"2")
    data = tmp_path / "data"
    data.mkdir()

    with pytest.raises(ConformanceError, match="query/q.json"):
        overlay_data([first, second], data)


def test_given_missing_overlay_folder_when_applied_then_error_names_the_folder(tmp_path):
    with pytest.raises(ConformanceError, match="no-such-overlay"):
        overlay_data([tmp_path / "no-such-overlay"], tmp_path / "data")
