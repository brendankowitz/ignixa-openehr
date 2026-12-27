import pytest
from robot.api import get_model
from robot.parsing.model.statements import EmptyLine

from errors import ConformanceError
from ignixa_variables import get_variables
from query_suite import prepare_query_suite


def _steps(path, name):
    [block] = [node for section in get_model(path).sections for node in section.body if getattr(node, "name", None) == name]
    return [(step.keyword, tuple(step.args)) for step in block.body if not isinstance(step, EmptyLine)]


def test_given_staged_query_suite_when_prepared_then_only_database_control_is_replaced(tmp_path):
    keywords = tmp_path / "_resources" / "keywords"
    keywords.mkdir(parents=True)
    resource = keywords / "aql_query_keywords.robot"
    resource.write_text(
        "*** Keywords ***\nEstablish Preconditions\n    Restore Cache\n\nQuery and Compare\n    Should Be Equal    a    b\n",
        encoding="utf-8",
    )
    database = keywords / "db_keywords.robot"
    database.write_text(
        "*** Keywords ***\ndump db\n    Run Process    docker\n\nrestore db from dump\n    Run Process    psql\n",
        encoding="utf-8",
    )
    suite = tmp_path / "I_QUERY_SERVICE"
    suite.mkdir()
    smoke = suite / "I_QUERY_SERVICE.smoke_test.robot"
    smoke.write_text(
        "*** Test Cases ***\nCLEAN UP SUT\n    dump db\n\nOrdinary Query\n    Query and Compare\n\n"
        "*** Keywords ***\nEstablish Preconditions\n    Restore Cache\n",
        encoding="utf-8",
    )

    prepare_query_suite(tmp_path)

    assert _steps(resource, "Establish Preconditions") == [
        ("Preconditions (PART 1) - Load Blueprints of Queries and Expected-Results", ()),
        ("Preconditions (PART 2) - Generate Test-Data and Expected-Results", ()),
    ]
    assert _steps(smoke, "Establish Preconditions") == [
        ("Preconditions (PART 1) - Load Blueprints of Queries and Expected-Results", ()),
        ("Preconditions (PART 2) - Generate Test-Data and Expected-Results (MINIMAL SET)", ()),
    ]
    assert _steps(smoke, "CLEAN UP SUT") == [("Skip", ("EHRbase database dump is not a conformance assertion",))]
    for name in ("dump db", "restore db from dump"):
        assert _steps(database, name) == [("Fail", ("EHRbase database control is disabled in the STANDARD harness",))]
    assert _steps(resource, "Query and Compare") == [("Should Be Equal", ("a", "b"))]
    assert _steps(smoke, "Ordinary Query") == [("Query and Compare", ())]
    with pytest.raises(ConformanceError, match="expected one 'Establish Preconditions'"):
        resource.write_text("*** Keywords ***\nUnexpected\n    No Operation\n", encoding="utf-8")
        prepare_query_suite(tmp_path)


def test_given_query_and_core_robot_processes_when_variables_loaded_then_seed_paths_are_isolated(monkeypatch, tmp_path):
    monkeypatch.setenv("IGNIXA_CNF_STAGE", str(tmp_path))
    monkeypatch.setenv("IGNIXA_CNF_SYSTEM_ID", "test")
    monkeypatch.setenv("IGNIXA_CNF_SUITE", "I_QUERY_SERVICE")
    query = get_variables()
    assert query["COMPO DATA SETS"].endswith("/test_data_sets/query/data_load/compositions")
    assert query["EHR DATA SETS"].endswith("/test_data_sets/query/data_load/ehrs")

    monkeypatch.setenv("IGNIXA_CNF_SUITE", "I_EHR_COMPOSITION")
    core = get_variables()
    assert core["COMPO DATA SETS"].endswith("/test_data_sets/compositions")
    assert "EHR DATA SETS" not in core
