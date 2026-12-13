"""RA-4 layout shim: which imports are shimmed, which are reported, and what is refused."""

from pathlib import Path

import pytest
from robot import run as robot_run

from errors import ConformanceError
from layout_shim import apply_layout_shim, plan_layout_shim

LEAF = "*** Settings ***\nResource    {import_path}\n\n*** Test Cases ***\nUses keyword\n    Shared Keyword\n"


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


@pytest.fixture
def robot_root(tmp_path) -> Path:
    root = tmp_path / "robot"
    write(root / "_resources" / "keywords" / "shared.robot", "*** Keywords ***\nShared Keyword\n    Log    shared\n")
    return root


def leaf(root: Path, relative: str, import_path: str) -> Path:
    return write(root / relative, LEAF.format(import_path=import_path))


def test_given_import_one_level_too_shallow_in_allowed_suite_when_planned_then_it_is_shimmed(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../_resources/keywords/shared.robot")
    leaf(robot_root, "I_DEFINITION_ADL14/other/b.robot", "../_resources/keywords/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert [(s.path, s.files) for s in plan.stubs] == [
        ("I_DEFINITION_ADL14/_resources/keywords/shared.robot", ("I_DEFINITION_ADL14/other/b.robot", "I_DEFINITION_ADL14/sub/a.robot"))
    ]
    assert plan.unresolved == ()


def test_given_shim_plan_when_applied_then_the_leaf_suite_runs_and_the_stub_lives_only_in_the_stage(robot_root, tmp_path):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../_resources/keywords/shared.robot")
    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    apply_layout_shim(robot_root, plan)

    stub = robot_root / "I_DEFINITION_ADL14" / "_resources" / "keywords" / "shared.robot"
    assert stub.exists()
    assert not (robot_root / "I_DEFINITION_ADL14" / "_resources" / "suite_settings.robot").exists()
    rc = robot_run(
        str(robot_root / "I_DEFINITION_ADL14" / "sub" / "a.robot"),
        dryrun=True, output=str(tmp_path / "o.xml"), log="NONE", report="NONE", stdout=None, stderr=None,
    )
    assert rc == 0


def test_given_resolving_import_when_planned_then_nothing_is_shimmed_or_reported(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/a.robot", "../_resources/keywords/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert plan.unresolved == ()


def test_given_non_allowed_suite_meeting_the_conditions_when_planned_then_error_names_suite_and_file(robot_root):
    leaf(robot_root, "I_OTHER/sub/a.robot", "../_resources/keywords/shared.robot")

    with pytest.raises(ConformanceError) as error:
        plan_layout_shim(robot_root, ["I_OTHER"], {"I_DEFINITION_ADL14"})

    assert "I_OTHER" in str(error.value)
    assert "I_OTHER/sub/a.robot" in str(error.value)


def test_given_unresolved_import_of_another_form_when_planned_then_it_is_reported_and_not_shimmed(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../keywords/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert [(u.file, u.resource) for u in plan.unresolved] == [("I_DEFINITION_ADL14/sub/a.robot", "../keywords/shared.robot")]


def test_given_deeper_parent_import_when_planned_then_it_is_reported_and_not_shimmed(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../../_resources/nope/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert len(plan.unresolved) == 1


def test_given_target_missing_from_resources_when_planned_then_it_is_reported_and_not_shimmed(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../_resources/keywords/missing.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert [u.resource for u in plan.unresolved] == ["../_resources/keywords/missing.robot"]


def test_given_unresolved_import_that_is_not_shimmable_in_non_allowed_suite_when_planned_then_no_error(robot_root):
    leaf(robot_root, "I_OTHER/sub/a.robot", "../_resources/keywords/missing.robot")

    plan = plan_layout_shim(robot_root, ["I_OTHER"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert len(plan.unresolved) == 1


def test_given_variable_based_import_when_planned_then_it_is_ignored(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/a.robot", "${EXECDIR}/robot/_resources/keywords/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()
    assert plan.unresolved == ()


def test_given_shim_target_directory_already_holding_the_file_when_planned_then_import_resolves_and_is_untouched(robot_root):
    write(robot_root / "I_DEFINITION_ADL14" / "_resources" / "keywords" / "shared.robot", "*** Keywords ***\nOther\n    Log    x\n")
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../_resources/keywords/shared.robot")

    plan = plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], {"I_DEFINITION_ADL14"})

    assert plan.stubs == ()


# --- the RA-4 ceiling is enforced in code, not trusted from the configuration ----------------------------------


@pytest.mark.parametrize("allowed", [{"I_OTHER"}, {"I_DEFINITION_ADL14", "I_OTHER"}, {"I_EHR_SERVICE"}])
def test_given_allowed_suites_beyond_the_ra4_ceiling_when_planned_then_error_before_any_shim(robot_root, allowed):
    leaf(robot_root, "I_OTHER/sub/a.robot", "../_resources/keywords/shared.robot")

    with pytest.raises(ConformanceError, match="I_DEFINITION_ADL14"):
        plan_layout_shim(robot_root, ["I_OTHER"], allowed)


def test_given_no_allowed_suites_when_planned_then_shimmable_imports_are_refused(robot_root):
    leaf(robot_root, "I_DEFINITION_ADL14/sub/a.robot", "../_resources/keywords/shared.robot")

    with pytest.raises(ConformanceError, match="allowedSuites"):
        plan_layout_shim(robot_root, ["I_DEFINITION_ADL14"], set())