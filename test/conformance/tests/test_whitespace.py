"""Whitespace hygiene of the runner's own files, as `git diff --check` enforces it."""

from pathlib import Path

import pytest

CONFORMANCE_DIR = Path(__file__).resolve().parent.parent
_SKIPPED_DIRECTORIES = {".venv", ".work", "__pycache__", ".pytest_cache"}
_TEXT_SUFFIXES = {".py", ".md", ".json", ".txt", ".robot", ".gitignore"}


def runner_text_files() -> list[Path]:
    return sorted(
        path
        for path in CONFORMANCE_DIR.rglob("*")
        if path.is_file()
        and (path.suffix in _TEXT_SUFFIXES or path.name in _TEXT_SUFFIXES)
        and not _SKIPPED_DIRECTORIES & set(path.relative_to(CONFORMANCE_DIR).parts)
    )


@pytest.mark.parametrize("path", runner_text_files(), ids=lambda path: path.relative_to(CONFORMANCE_DIR).as_posix())
def test_given_a_runner_file_when_checked_then_it_has_no_trailing_whitespace_and_no_blank_line_at_eof(path):
    text = path.read_text(encoding="utf-8")

    assert not text.endswith("\n\n"), "blank line at end of file"
    assert [n for n, line in enumerate(text.split("\n"), 1) if line.rstrip(" \t\r") != line.rstrip("\r")] == []
