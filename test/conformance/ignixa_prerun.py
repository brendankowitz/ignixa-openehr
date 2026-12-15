"""RA-2: Robot pre-run modifier that removes the EHRbase-specific `startup SUT` / `shutdown SUT` suite setups.

Those keywords control EHRbase's docker and postgres, parse an EHRbase pom.xml and expect an EHRbase-only heartbeat
body, so they cannot run against another server. Nothing else is removed: other setups and teardowns stay.

Each removal is appended to the file named by IGNIXA_CNF_PRERUN_LOG (tab separated: suite, setup|teardown, keyword)
so the runner can report how many were removed.
"""

import os

from robot.api import SuiteVisitor
from robot.utils import normalize

_SUT_CONTROL_KEYWORDS = frozenset({"startupsut", "shutdownsut"})


class StripSutControl(SuiteVisitor):
    def __init__(self, record: bool = True) -> None:
        """`record=False` is the no-logging mode for a second application outside the run (the runner's inventory
        check), which must not add to the run's removal count. Robot instantiates the modifier with the default."""
        self._record_removals = record

    def start_suite(self, suite):
        for kind in ("setup", "teardown"):
            keyword = getattr(suite, kind)
            if keyword.name and normalize(keyword.name, ignore="_") in _SUT_CONTROL_KEYWORDS:
                if self._record_removals:
                    self._record(suite, kind, keyword.name)
                keyword.config(name=None)

    @staticmethod
    def _record(suite, kind: str, keyword_name: str) -> None:
        log_path = os.environ.get("IGNIXA_CNF_PRERUN_LOG")
        if log_path:
            with open(log_path, "a", encoding="utf-8", newline="\n") as log:
                log.write(f"{suite.longname}\t{kind}\t{keyword_name}\n")
