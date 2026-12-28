"""A completed run directory for the command-line tests: real Robot output, run.json, and robot/ deleted."""

import json
import shutil
from pathlib import Path

from robot import run as robot_run

import runner
from report_helpers import report_input
from run_metadata import build_run_metadata

CORE_CONFIG = json.loads((Path(__file__).resolve().parents[1] / "conformance.json").read_text(encoding="utf-8"))
CORE_OVERLAYS = tuple(CORE_CONFIG["overlays"])

CHECKS_PASS = [
    {"id": "tenant-zero-unreachable", "status": "PASS", "detail": "ok"},
    {"id": "tenant-isolation", "status": "PASS", "detail": "ok"},
]


def stage_dir(tmp_path: Path, name: str, statuses: dict[str, str], suite_text: str | None = None, **overrides) -> Path:
    """A completed run directory (robot/ deleted) for suite I_EHR_SERVICE with tests of the given Robot statuses.

    `suite_text` replaces the generated a.robot; its test names must be the keys of `statuses`.
    """
    stage = tmp_path / name
    suite_dir = stage / "robot" / "I_EHR_SERVICE"
    suite_dir.mkdir(parents=True)
    body = "".join(f"{test}\n    {'Log    ok' if status == 'PASS' else 'Fail    400 != 201'}\n" for test, status in statuses.items())
    (suite_dir / "a.robot").write_text(suite_text or f"*** Test Cases ***\n{body}", encoding="utf-8")
    robot_run(
        str(suite_dir), output=str(stage / "results" / "I_EHR_SERVICE" / "output.xml"), log="NONE", report="NONE",
        stdout=None, stderr=None,
    )
    shutil.rmtree(stage / "robot")
    fields = dict(
        runner_checks=CHECKS_PASS, suites=[("I_EHR_SERVICE", "EHR", [])], server_commit=runner._git("rev-parse", "HEAD"),
        compatibility=CORE_CONFIG["compatibility"],
    )
    fields.update(overrides)
    inventory = {"I_EHR_SERVICE": [f"I_EHR_SERVICE/a.robot::{test}" for test in statuses]}
    (stage / "run.json").write_text(
        json.dumps(build_run_metadata(report_input(**fields), 1, 1, "DEBUG", inventory, overlays=CORE_OVERLAYS)),
        encoding="utf-8",
    )
    return stage
