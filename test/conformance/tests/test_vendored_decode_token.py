"""Guard for the PyJWT 2.x incompatibility in the vendored `libraries/token_decoder.py`.

Its keyword `Decode Token` calls `jwt.decode(token, verify=False)`, which PyJWT 2.x rejects with a DecodeError. The
vendored suites do not use the keyword, which is why PyJWT 2.x is pinned; this fails if one starts to (README, "Python
packages", pyjwt row).
"""

import re
from pathlib import Path

VENDORED_ROBOT_ROOT = Path(__file__).resolve().parents[3] / "vendor" / "openehr-cnf-robot" / "robot"
_CELL_SEPARATOR = re.compile(r"\t|\s{2,}")


def _names_the_keyword(cell: str) -> bool:
    name = re.sub(r"[ _]", "", cell).lower()
    return name == "decodetoken" or name.endswith(".decodetoken")


def find_decode_token_calls(root: Path) -> list[str]:
    """`file:line` of every Robot data row that has a cell naming the keyword (any case, spaces or underscores)."""
    calls = []
    for path in sorted([*root.rglob("*.robot"), *root.rglob("*.resource")]):
        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
            if line.lstrip().startswith("#"):
                continue
            if any(_names_the_keyword(cell) for cell in _CELL_SEPARATOR.split(line.strip())):
                calls.append(f"{path}:{number}")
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


def test_given_the_vendored_suites_when_scanned_then_none_calls_decode_token():
    """If this fails, PyJWT 2.x breaks that call: pin PyJWT back to 1.7.1 in requirements.txt or fix the call."""
    assert VENDORED_ROBOT_ROOT.is_dir()

    assert find_decode_token_calls(VENDORED_ROBOT_ROOT) == []
