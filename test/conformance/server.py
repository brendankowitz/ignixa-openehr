"""Build, start, wait for and stop the Ignixa openEHR Web host that the conformance suites run against.

The host is started from the built DLL (`dotnet <bin>/Ignixa.OpenEhr.Web.dll`, cwd = the bin directory) so there is no
`dotnet run` child process tree to clean up. All configuration is passed as environment variables; nothing is written
to a file and the environment is never logged.
"""

import os
import socket
import subprocess
import time
from pathlib import Path

from errors import ConformanceError
from runner_checks import request_status

_STOP_TIMEOUT_SECONDS = 20
_POLL_INTERVAL_SECONDS = 0.5
_INHERITED_SETTINGS_TO_DROP = ("ASPNETCORE_ENVIRONMENT", "ASPNETCORE_URLS", "DOTNET_ENVIRONMENT")


def is_port_in_use(port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.settimeout(1)
        return probe.connect_ex(("127.0.0.1", port)) == 0


def build_web_project(project: Path, configuration: str) -> None:
    """`dotnet build` the Web project; raises ConformanceError with the compiler output on failure."""
    completed = subprocess.run(
        ["dotnet", "build", str(project), "-c", configuration, "--nologo", "-v", "q"],
        capture_output=True, text=True, check=False,
    )
    if completed.returncode != 0:
        raise ConformanceError(f"dotnet build failed (exit {completed.returncode}):\n{completed.stdout}\n{completed.stderr}")


def locate_web_dll(project: Path, configuration: str) -> Path:
    candidates = sorted((project.parent / "bin" / configuration).glob(f"net*/{project.stem}.dll"))
    if len(candidates) != 1:
        raise ConformanceError(
            f"Expected exactly one built {project.stem}.dll under {project.parent / 'bin' / configuration}, "
            f"found {len(candidates)}. Build first (omit --no-build) or clean stale target frameworks."
        )
    return candidates[0]


def server_process_environment(settings: dict[str, str]) -> dict[str, str]:
    """The parent environment without ambient OpenEhr settings, plus the given ones."""
    inherited = {
        key: value
        for key, value in os.environ.items()
        if not key.startswith("OpenEhr__") and key not in _INHERITED_SETTINGS_TO_DROP
    }
    return {**inherited, **settings}


class ServerProcess:
    """Context manager: starts the host, always stops it (also on Ctrl+C) and verifies it exited."""

    def __init__(self, dll: Path, settings: dict[str, str], port: int, log_path: Path) -> None:
        self._dll = dll
        self._settings = settings
        self._port = port
        self._log_path = log_path
        self._process: subprocess.Popen | None = None

    def __enter__(self) -> "ServerProcess":
        if is_port_in_use(self._port):
            raise ConformanceError(f"Port {self._port} is already in use; choose another with --port.")
        self._log_path.parent.mkdir(parents=True, exist_ok=True)
        with self._log_path.open("wb") as log:
            self._process = subprocess.Popen(
                ["dotnet", str(self._dll)],
                cwd=self._dll.parent, env=server_process_environment(self._settings),
                stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
            )
        return self

    def __exit__(self, *exc_info) -> None:
        self.stop()

    def wait_until_ready(self, ready_path: str, timeout_seconds: int) -> None:
        """Poll OPTIONS on ready_path until it answers 200; fails fast if the process exits."""
        deadline = time.monotonic() + timeout_seconds
        url = f"http://127.0.0.1:{self._port}"
        while time.monotonic() < deadline:
            if self._process is None or self._process.poll() is not None:
                raise ConformanceError(f"The server exited during startup; see {self._log_path}.")
            if self._answers_ok(url, ready_path):
                return
            time.sleep(_POLL_INTERVAL_SECONDS)
        raise ConformanceError(f"The server was not ready within {timeout_seconds}s; see {self._log_path}.")

    def stop(self) -> None:
        process, self._process = self._process, None
        if process is None:
            return
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=_STOP_TIMEOUT_SECONDS)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=_STOP_TIMEOUT_SECONDS)
        if process.poll() is None or is_port_in_use(self._port):
            raise ConformanceError(f"The server did not stop; port {self._port} is still in use.")

    @staticmethod
    def _answers_ok(url: str, path: str) -> bool:
        try:
            return request_status(url, "OPTIONS", path) == 200
        except OSError:
            return False
