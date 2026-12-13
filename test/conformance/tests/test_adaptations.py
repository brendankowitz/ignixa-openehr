"""The runner adaptations listed in the report (RA-1..RA-4)."""

from adaptations import build_adaptations, count_prerun_removals
from ignixa_variables import EHRBASE_ONLY_URLS
from layout_shim import ShimPlan, ShimStub, UnresolvedImport

COMMIT = "239dfb4ed2c634ca713aee95df074604a6f5ab56"
REPOSITORY = "https://github.com/openEHR/specifications-CNF"


def adaptations(shim_plan, removals=0, tenant_files=3, first_tenant_id=1):
    return build_adaptations(
        cnf_repository=REPOSITORY, cnf_commit=COMMIT, shim_plan=shim_plan, tenant_files=tenant_files,
        first_tenant_id=first_tenant_id, prerun_removals=removals,
    )


def shim_plan() -> ShimPlan:
    stub = ShimStub(
        "I_DEFINITION_ADL14/_resources/keywords/template_opt1.4_keywords.robot",
        "../../../_resources/keywords/template_opt1.4_keywords.robot",
        ("I_DEFINITION_ADL14/upload_opt/a.robot", "I_DEFINITION_ADL14/get_opt/b.robot"),
    )
    return ShimPlan((stub,), ())


def test_given_shim_enabled_when_built_then_four_adaptations_are_listed_in_order():
    assert [a["id"] for a in adaptations(shim_plan())] == ["RA-1", "RA-2", "RA-3", "RA-4"]


def test_given_shim_disabled_when_built_then_ra4_is_absent():
    assert [a["id"] for a in adaptations(None)] == ["RA-1", "RA-2", "RA-3"]


def test_given_shim_plan_when_built_then_ra4_lists_affected_files_and_upstream_evidence():
    ra4 = adaptations(shim_plan())[3]

    assert ra4["files"] == ["I_DEFINITION_ADL14/get_opt/b.robot", "I_DEFINITION_ADL14/upload_opt/a.robot"]
    assert COMMIT in ra4["evidence"]
    assert "I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot:39" in ra4["evidence"]
    assert "../_resources/keywords/template_opt1.4_keywords.robot" in ra4["evidence"]


def test_given_unresolved_imports_when_built_then_they_are_listed_in_ra4():
    plan = ShimPlan(shim_plan().stubs, (UnresolvedImport("S/a.robot", "../x.robot", "not of the form"),))

    assert adaptations(plan)[3]["unresolvedImports"] == ["S/a.robot: ../x.robot"]


def test_given_removals_when_built_then_ra2_reports_the_count_and_ra3_the_file_count_and_first_tenant_id():
    result = adaptations(shim_plan(), removals=7, tenant_files=135, first_tenant_id=7001)

    assert result[1]["removed"] == 7
    assert result[2]["leafFiles"] == 135
    assert result[2]["firstTenantId"] == 7001


def test_given_ra1_when_built_then_it_names_every_refused_ehrbase_only_url_and_not_the_tenant_base_url():
    ra1 = adaptations(shim_plan())[0]["description"]

    assert ".invalid" in ra1 and "127.0.0.1:9" not in ra1
    assert all(name in ra1 for name in EHRBASE_ONLY_URLS)
    assert "${BASEURL}" not in ra1 and "${BASE_URL}" not in ra1 and "tenant base URL" not in ra1


def test_given_prerun_log_lines_when_counted_then_each_line_is_one_removal():
    assert count_prerun_removals(["S\tsetup\tstartup SUT", "S\tteardown\tshutdown SUT", ""]) == 2
