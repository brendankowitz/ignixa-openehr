"""Guard for the PyJWT 2.x incompatibility in the vendored `libraries/token_decoder.py`.

Its keyword `Decode Token` calls `jwt.decode(token, verify=False)`, which PyJWT 2.x rejects with a DecodeError. The
vendored suites do not use the keyword, which is why PyJWT 2.x is pinned; this fails if one starts to (README, "Python
packages", pyjwt row).
"""

import re
from pathlib import Path

from robot.api import get_model, get_resource_model
from robot.parsing import ModelVisitor

VENDORED_ROBOT_ROOT = Path(__file__).resolve().parents[3] / "vendor" / "openehr-cnf-robot" / "robot"


def _normalised(name: str) -> str:
    """Robot's keyword name matching: case, spaces and underscores are ignored."""
    return re.sub(r"[ _]", "", name).lower()


def _is_decode_token(name: str) -> bool:
    """The keyword, optionally with a library prefix such as `token_decoder.`."""
    normalised = _normalised(name)
    return normalised == "decodetoken" or normalised.endswith(".decodetoken")


# BuiltIn wrappers that run another keyword, by normalised name, with the index of the keyword name among their
# arguments. `Run Keyword If` and `Run Keywords` take several keywords and are handled separately.
_WRAPPER_KEYWORD_POSITION = {
    "runkeyword": 0,
    "runkeywordandreturnstatus": 0,
    "runkeywordandignoreerror": 0,
    "runkeywordandcontinueonfailure": 0,
    "runkeywordandwarnonfailure": 0,
    "runkeywordandreturn": 0,
    "runkeywordiftestfailed": 0,
    "runkeywordiftestpassed": 0,
    "runkeywordiftimeoutoccurred": 0,
    "runkeywordifalltestspassed": 0,
    "runkeywordifanytestsfailed": 0,
    "runkeywordandexpecterror": 1,
    "runkeywordunless": 1,
    "runkeywordandreturnif": 1,
    "repeatkeyword": 1,
    "waituntilkeywordsucceeds": 2,
}


def _run_keyword_if_calls(arguments: tuple[str, ...]):
    """The (keyword, arguments) of each branch of `Run Keyword If cond kw ... [ELSE IF cond kw ...] [ELSE kw ...]`."""
    markers = [
        (i, i + 2 if a == "ELSE IF" else i + 1) for i, a in enumerate(arguments) if i >= 2 and a in ("ELSE IF", "ELSE")
    ]
    starts = [1, *(start for _, start in markers)]
    ends = [*(index for index, _ in markers), len(arguments)]
    return [(arguments[start], arguments[start + 1:end]) for start, end in zip(starts, ends) if start < end]


def _run_keywords_calls(arguments: tuple[str, ...]):
    """The (keyword, arguments) of `Run Keywords`: AND-separated if there is an AND, else one keyword per argument."""
    if "AND" not in arguments:
        return [(argument, ()) for argument in arguments]
    segments, current = [], []
    for argument in arguments:
        if argument == "AND":
            segments.append(current)
            current = []
        else:
            current.append(argument)
    segments.append(current)
    return [(segment[0], tuple(segment[1:])) for segment in segments if segment]


def _runs_decode_token(name: str, arguments: tuple[str, ...]) -> bool:
    """Whether running keyword `name` with `arguments` runs `Decode Token`, directly or through BuiltIn wrappers."""
    if _is_decode_token(name):
        return True
    wrapper = _normalised(name).removeprefix("builtin.")
    if wrapper == "runkeywordif":
        calls = _run_keyword_if_calls(arguments)
    elif wrapper == "runkeywords":
        calls = _run_keywords_calls(arguments)
    elif wrapper in _WRAPPER_KEYWORD_POSITION:
        position = _WRAPPER_KEYWORD_POSITION[wrapper]
        calls = [(arguments[position], arguments[position + 1:])] if len(arguments) > position else []
    else:
        return False
    return any(_runs_decode_token(*call) for call in calls)


class _DecodeTokenCalls(ModelVisitor):
    """Collects the line of every place the parsed model runs the keyword: a keyword call, a Setup/Teardown/Template
    setting, or the keyword position of a BuiltIn wrapper. Names that are only data, such as `Log    Decode Token`
    or `Run Keyword    Log    Decode Token`, are not."""

    def __init__(self):
        self.lines: list[int] = []

    def _check(self, node, name: str, arguments: tuple[str, ...]):
        if _runs_decode_token(name, tuple(arguments)):
            self.lines.append(node.lineno)

    def visit_KeywordCall(self, node):
        self._check(node, node.keyword or "", node.args)

    def _visit_setup_or_teardown(self, node):
        self._check(node, node.name or "", node.args)

    visit_SuiteSetup = visit_SuiteTeardown = visit_TestSetup = visit_TestTeardown = _visit_setup_or_teardown
    visit_Setup = visit_Teardown = _visit_setup_or_teardown

    def _visit_template(self, node):
        self._check(node, node.value or "", ())

    visit_TestTemplate = visit_Template = _visit_template


def find_decode_token_calls(root: Path) -> list[str]:
    """`file:line` of every place a .robot or .resource file under `root` runs the keyword, found with Robot's parser."""
    calls = []
    for path in sorted(root.rglob("*.robot")):
        visitor = _DecodeTokenCalls()
        visitor.visit(get_model(path))
        calls.extend(f"{path}:{line}" for line in visitor.lines)
    for path in sorted(root.rglob("*.resource")):
        visitor = _DecodeTokenCalls()
        visitor.visit(get_resource_model(path))
        calls.extend(f"{path}:{line}" for line in visitor.lines)
    return calls


def _write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def test_given_a_suite_that_calls_decode_token_when_scanned_then_the_call_is_reported(tmp_path):
    _write(tmp_path / "suite" / "a.robot", "*** Test Cases ***\nCase\n    ${claims}=    Decode Token    ${token}\n")

    assert find_decode_token_calls(tmp_path) == [f"{tmp_path / 'suite' / 'a.robot'}:3"]


def test_given_spelling_variants_and_a_library_prefix_when_scanned_then_every_call_is_reported(tmp_path):
    _write(tmp_path / "b.resource", "*** Keywords ***\nK\n    decode_token    ${t}\n    token_decoder.DECODE TOKEN    ${t}\n")

    assert len(find_decode_token_calls(tmp_path)) == 2


def test_given_only_the_library_import_and_comments_when_scanned_then_nothing_is_reported(tmp_path):
    _write(
        tmp_path / "c.robot",
        "*** Settings ***\nLibrary    libraries/token_decoder.py\n*** Keywords ***\nK\n    # Decode Token    ${t}\n"
        "    Log    Decode Token is not called here\n",
    )

    assert find_decode_token_calls(tmp_path) == []


def test_given_a_pipe_separated_call_when_scanned_then_it_is_reported(tmp_path):
    _write(tmp_path / "d.robot", "*** Test Cases ***\n| Case |\n| | Decode Token | ${token} |\n")

    assert find_decode_token_calls(tmp_path) == [f"{tmp_path / 'd.robot'}:3"]


def test_given_the_name_only_as_an_argument_when_scanned_then_nothing_is_reported(tmp_path):
    _write(tmp_path / "e.robot", "*** Test Cases ***\nCase\n    Log    Decode Token\n    Log    Decode Token    WARN\n")

    assert find_decode_token_calls(tmp_path) == []


def test_given_a_run_keyword_wrapper_when_scanned_then_the_wrapped_call_is_reported(tmp_path):
    _write(
        tmp_path / "f.robot",
        "*** Test Cases ***\nCase\n    Run Keyword    Decode Token    ${t}\n"
        "    Run Keyword If    ${x}    decode_token    ${t}\n"
        "    Run Keyword And Ignore Error    token_decoder.Decode Token    ${t}\n"
        "    Run Keywords    Log    hi    AND    Decode Token    ${t}\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3", "4", "5", "6"]


def test_given_a_call_in_setup_teardown_and_template_settings_when_scanned_then_each_is_reported(tmp_path):
    _write(
        tmp_path / "g.robot",
        "*** Settings ***\nSuite Setup    Decode Token    ${t}\nTest Teardown    Run Keyword    Decode Token\n"
        "Test Template    Decode Token\n*** Test Cases ***\nCase\n    [Setup]    Decode Token    ${t}\n"
        "    [Teardown]    DecodeToken\n    [Template]    Decode_Token\n    ${t}\n"
        "*** Keywords ***\nK\n    [Teardown]    Decode Token\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["2", "3", "4", "7", "8", "9", "13"]


def test_given_a_library_prefixed_name_when_scanned_then_it_is_reported_but_another_library_keyword_is_not(tmp_path):
    _write(
        tmp_path / "h.robot",
        "*** Test Cases ***\nCase\n    token_decoder.Decode Token    ${t}\n    other.Decode Token Again    ${t}\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3"]


def test_given_wait_until_and_repeat_wrappers_when_scanned_then_the_keyword_at_its_position_is_reported(tmp_path):
    _write(
        tmp_path / "i.robot",
        "*** Test Cases ***\nCase\n    Wait Until Keyword Succeeds    3x    1s    Decode Token    ${t}\n"
        "    Repeat Keyword    2 times    Decode Token    ${t}\n"
        "    BuiltIn.Run Keyword And Return If    ${x}    Decode Token\n"
        "    Run Keyword And Expect Error    *    Decode Token\n"
        "    Run Keyword Unless    ${x}    Decode Token\n"
        "    Run Keyword And Return Status    Decode Token\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3", "4", "5", "6", "7", "8"]


def test_given_run_keyword_if_branches_when_scanned_then_the_keyword_of_every_branch_is_reported(tmp_path):
    _write(
        tmp_path / "j.robot",
        "*** Test Cases ***\nCase\n    Run Keyword If    ${a}    Log    x    ELSE    Decode Token    ${t}\n"
        "    Run Keyword If    ${a}    Log    x    ELSE IF    ${b}    Decode Token    ELSE    Log    y\n"
        "    Run Keyword If    ${a}    Decode Token    ELSE IF    ${b}    Log    x\n"
        "    Run Keyword If    ${a}    Log    Decode Token    ELSE IF    ${b}    Log    Decode Token\n"
        "    Run Keyword If    ${a}    Log    x    ELSE    Log    Decode Token\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3", "4", "5"]


def test_given_run_keywords_with_and_without_and_when_scanned_then_only_keyword_positions_are_reported(tmp_path):
    _write(
        tmp_path / "k.robot",
        "*** Test Cases ***\nCase\n    Run Keywords    Log    x    AND    Decode Token    ${t}\n"
        "    Run Keywords    Decode Token    Log\n"
        "    Run Keywords    Log    Decode Token    AND    Log    x\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3", "4"]


def test_given_a_nested_wrapper_when_scanned_then_the_innermost_keyword_is_reported(tmp_path):
    _write(
        tmp_path / "l.robot",
        "*** Test Cases ***\nCase\n    Run Keyword If    ${a}    Run Keyword    Decode Token\n"
        "    Wait Until Keyword Succeeds    3x    1s    Run Keyword And Ignore Error    token_decoder.Decode Token\n"
        "    Run Keyword If    ${a}    Run Keyword    Log    Decode Token\n",
    )

    assert [call.rsplit(":", 1)[1] for call in find_decode_token_calls(tmp_path)] == ["3", "4"]


def test_given_run_keyword_with_the_name_only_as_its_keyword_argument_when_scanned_then_nothing_is_reported(tmp_path):
    _write(tmp_path / "m.robot", "*** Test Cases ***\nCase\n    Run Keyword    Log    Decode Token\n")

    assert find_decode_token_calls(tmp_path) == []


def test_given_the_vendored_suites_when_scanned_then_none_calls_decode_token():
    """If this fails, PyJWT 2.x breaks that call: pin PyJWT back to 1.7.1 in requirements.txt or fix the call."""
    assert VENDORED_ROBOT_ROOT.is_dir()

    assert find_decode_token_calls(VENDORED_ROBOT_ROOT) == []
