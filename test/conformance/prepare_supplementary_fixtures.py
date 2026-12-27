"""Reproduce the supplementary CNF fixture corrections without editing vendor/."""

import argparse
import json
import shutil
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
WORK = HERE / ".work"


def _copy(source: str, destination: str) -> Path:
    target = WORK / destination
    # Never merge with an old copy: a diagnostic depends on exactly these changes.
    shutil.copytree(ROOT / "vendor" / source, target)
    return target


def _replace(path: Path, old: bytes, new: bytes, *, occurrence: int = 1, count: int = 1) -> None:
    parts = path.read_bytes().split(old)
    if len(parts) != count + 1:
        raise ValueError(f"{path}: expected {count} occurrences of {old!r}, found {len(parts) - 1}")
    path.write_bytes(old.join(parts[:occurrence]) + new + old.join(parts[occurrence:]))


def prepare_core() -> None:
    minimal = _copy("openehr-cnf-templates", "fixed-opt") / "valid_templates/minimal"
    for suffix in ("", "_Berlin_time_zone", "_no_time_zone", "_utc"):
        path = minimal / f"minimal_observation.composition.participations.extdatetimes{suffix}.xml"
        _replace(
            path, b"<value>openEHR-EHR-COMPOSITION.minimal.v1</value>",
            b"<value>openEHR-EHR-OBSERVATION.minimal.v1</value>", occurrence=2, count=2,
        )


def prepare_standard() -> None:
    compositions = _copy("openehr-cnf-compositions", "standard-fixed-seed-both-complete") / "query/data_load/compositions"
    for name, date in (("all_types", "2021-10-18"), ("all_types_v2", "2021-10-20")):
        _replace(
            compositions / f"{name}.composition.json", f'"value": "{date}"'.encode(), b'"value": "2021-10"',
            occurrence=2, count=2,
        )


def prepare_ne026() -> None:
    corrected = _copy("openehr-cnf-robot", "ne-026-robot")
    path = corrected / "robot/_resources/test_data_sets/compositions/STRUCTURED/persistent_minimal.en.v1__full.json"
    for target in (b"target1", b"target2"):
        _replace(path, b'"|target": "' + target + b'"', b'"|target": "ehr://example/' + target + b'"')

    rows = (("217", "signing (face-to-face)"), ("203", "teleconference"),
            ("196", "recorded video"), ("215", "interactive written note"))
    for scenario in ("terms-only", "terms-and-links"):
        config = json.loads((HERE / "conformance.json").read_text(encoding="utf-8"))
        config["supplementary"] = True
        if scenario == "terms-and-links":
            config["vendorRoot"] = corrected.relative_to(ROOT).as_posix()
        for index, (code, display) in enumerate(rows):
            for key, value in dict(Group="participation mode", Language="en", Code=code, Display=display).items():
                config["compatibility"][f"Application:Sdt:TerminologyRows:{index}:{key}"] = value
        stem = f"conformance-supplementary-ne-026-{scenario}"
        config["report"] = {key: f"test/conformance/.work/{stem}.{ext}" for key, ext in (("json", "json"), ("markdown", "md"))}
        with (WORK / f"{stem}-config.json").open("x", encoding="utf-8", newline="\n") as output:
            output.write(json.dumps(config, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    actions = {"core": prepare_core, "standard": prepare_standard, "ne-026": prepare_ne026}
    parser.add_argument("diagnostic", choices=actions)
    actions[parser.parse_args().diagnostic]()
