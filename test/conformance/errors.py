"""Error type for runner and setup failures (run_cnf.py exits with code 2)."""


class ConformanceError(Exception):
    """A runner, configuration or staging problem, as opposed to a failing conformance test."""
