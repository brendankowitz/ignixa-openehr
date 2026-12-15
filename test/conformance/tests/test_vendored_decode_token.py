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


def _is_run_keyword_wrapper(name: str) -> bool:
    normalised = _normalised(name)
    return normalised.rsplit(".", 1)[-1].startswith("runkeyword")


class _DecodeTokenCalls(ModelVisitor):
    """Collects the line of every place the parsed model runs the keyword: a keyword call, a Setup/Teardown/Template
    setting, or an argument of a `Run Keyword*` wrapper (any argument, so `Run Keyword If`, `Run Keywords` and
    `Run Keyword And Expect Error` are covered). Names that are only data, such as `Log    Decode Token`, are not."""

    def __init__(self):
        self.lines: list[int] = []

    def _check(self, node, name: str, arguments: tuple[str, ...]):
        if _is_decode_token(name) or (_is_run_keyword_wrapper(name) and any(map(_is_decode_token, arguments))):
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


def test_given_the_vendored_suites_when_scanned_then_none_calls_decode_token():
    """If this fails, PyJWT 2.x breaks that call: pin PyJWT back to 1.7.1 in requirements.txt or fix the call."""
    assert VENDORED_ROBOT_ROOT.is_dir()

    assert find_decode_token_calls(VENDORED_ROBOT_ROOT) == []
