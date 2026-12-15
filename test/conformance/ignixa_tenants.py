"""RA-3: pre-run modifier that gives each leaf suite file its own tenant.

For every suite whose source is a .robot file with tests, `${BASEURL}` and `${BASE_URL}` are defined in that suite's
own variable table with the file's tenant base URL. The suite's table is read before any import, and the first
definition wins over imported resources and variable files, so the value is also what `Library REST ${BASE_URL}`
(a library whose scope is the suite and which fixes its URL when imported) receives. A listener cannot do this: Robot
runs the imports before it calls a listener's start_suite.

So that nothing overrides it, the variable file (RA-1) does not define BASEURL or BASE_URL.

Configuration (environment variables set by run_cnf.py):
  IGNIXA_CNF_TENANT_MAP  JSON file: staged-relative file path -> tenant base URL
  IGNIXA_CNF_ROBOT_ROOT  the staged robot directory
A leaf file missing from the map is an error: the run stops with a Robot data error instead of running it on a
shared tenant.
"""

import json
import os
from pathlib import Path

from robot.api import SuiteVisitor


class AssignTenants(SuiteVisitor):
    def __init__(self, robot_root: Path | None = None, tenant_map: Path | None = None) -> None:
        """Robot instantiates the modifier without arguments, so the paths come from the environment; the runner's
        inventory check (robot_runner.staged_test_ids) passes them explicitly."""
        self._robot_root = Path(robot_root or os.environ["IGNIXA_CNF_ROBOT_ROOT"]).resolve()
        self._base_urls: dict[str, str] = json.loads(
            Path(tenant_map or os.environ["IGNIXA_CNF_TENANT_MAP"]).read_text(encoding="utf-8")
        )

    def start_suite(self, suite) -> None:
        if not suite.tests or suite.source is None or not Path(suite.source).is_file():
            return
        relative = Path(suite.source).resolve().relative_to(self._robot_root).as_posix()
        base_url = self._base_urls.get(relative)
        if base_url is None:
            raise ValueError(f"No tenant assigned to leaf suite file {relative}.")
        suite.resource.variables.create(name="${BASEURL}", value=(base_url,))
        suite.resource.variables.create(name="${BASE_URL}", value=(base_url,))
