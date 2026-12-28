"""RA-5: seed STANDARD AQL tenants via HTTP, without EHRbase's shared dump cache."""

from pathlib import Path

from robot.api import get_model
from robot.parsing.model.blocks import Keyword, TestCase as RobotTestCase

from errors import ConformanceError

QUERY_SUITE = "I_QUERY_SERVICE"
_BLUEPRINTS = "Preconditions (PART 1) - Load Blueprints of Queries and Expected-Results"
_SEED = "Preconditions (PART 2) - Generate Test-Data and Expected-Results"


def prepare_query_suite(robot_root: Path) -> None:
    resource = robot_root / "_resources" / "keywords" / "aql_query_keywords.robot"
    smoke = robot_root / QUERY_SUITE / "I_QUERY_SERVICE.smoke_test.robot"
    _replace_body(resource, Keyword, "Establish Preconditions", (_BLUEPRINTS, _SEED))
    _replace_body(smoke, Keyword, "Establish Preconditions", (_BLUEPRINTS, f"{_SEED} (MINIMAL SET)"))
    _replace_body(smoke, RobotTestCase, "CLEAN UP SUT", ("Skip    EHRbase database dump is not a conformance assertion",))
    database = robot_root / "_resources" / "keywords" / "db_keywords.robot"
    refused = ("Fail    EHRbase database control is disabled in the STANDARD harness",)
    _replace_body(database, Keyword, "dump db", refused)
    _replace_body(database, Keyword, "restore db from dump", refused)


def _replace_body(path: Path, kind: type, name: str, steps: tuple[str, ...]) -> None:
    text = path.read_text(encoding="utf-8")
    model = get_model(path)
    blocks = [node for section in model.sections for node in section.body if isinstance(node, kind) and node.name == name]
    if len(blocks) != 1:
        raise ConformanceError(f"RA-5 expected one {name!r} block in {path.name}; found {len(blocks)}.")
    [block] = blocks
    lines = text.splitlines(keepends=True)
    lines[block.header.end_lineno:block.end_lineno] = [*(f"    {step}\n" for step in steps), "\n"]
    path.write_text("".join(lines), encoding="utf-8", newline="\n")
