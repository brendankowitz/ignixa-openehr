#!/usr/bin/env python3
"""Generate the dev-only EHRbase 2.39.0 differential-oracle captures (task m1-12a).

This is a developer tool, never a runtime or CI dependency of ignixa-openehr. It drives a private,
loopback-only Docker Compose project (``oehr-oracle``), replays the vendored openEHR CNF fixtures
against EHRbase, normalizes server-generated identifiers and timestamps into named placeholders and
writes deterministic UTF-8/LF files plus a sha256 manifest.

Commands (run from any directory; paths resolve relative to this file):
  run --out DIR [--replace]  stack A: templates + format captures; stack C: variant OPTs as sole
                             template holders + their fixtures; stack B: AQL corpus.
                             Output is staged in a sibling `.DIR.staging` and moved to DIR only after
                             the whole run succeeded. DIR must be absent or empty; --replace accepts
                             only an intact capture tree (manifest inventory and sha256s verified).
                             The repository, tools/ and the CNF sources are refused as destinations.
                             Each stack is owned by the run: the run refuses to start when project
                             resources already exist and `down -v`s (verified) only stacks it started.
  compare DIR_A DIR_B        exit 0 only when both are intact capture trees with identical files.
  down                       `down -v` the project and verify no container/network/volume remains.
                             This is the only command that removes resources the run did not start.

Secrets: tools/.env (ignored by the repository's ``*.env`` rule) is created with random throwaway
values when absent. Secrets travel only through that file (`--env-file`) and in-process HTTP
headers; they are never placed on a command line, printed, or written to a capture.

Failure semantics: an HTTP response from EHRbase is evidence and is recorded (including refusals
and 5xx). A transport failure (connection refused/reset, timeout), a docker failure, or a
normalization failure (a generated identifier or run-time timestamp with no placeholder) aborts the
run with a non-zero exit; partial output stays in the staging directory for diagnosis and must not be
committed, and an existing DIR is left untouched.
"""

from __future__ import annotations

import argparse
import base64
import datetime as dt
import hashlib
import http.client
import json
import os
import re
import secrets
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from contextlib import contextmanager
from dataclasses import dataclass, field
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
ORACLE_ROOT = TOOLS.parent
REPO = ORACLE_ROOT.parent.parent
VENDOR = REPO / "vendor"
CNF_ROOTS = ("openehr-cnf-templates", "openehr-cnf-compositions")
COMPOSE_FILE = TOOLS / "compose.oracle.yml"
CORPUS_FILE = TOOLS / "aql_corpus.json"
ENV_FILE = TOOLS / ".env"
PROJECT = "oehr-oracle"
BASE_URL = "http://127.0.0.1:18380/ehrbase"
OPENEHR = "/rest/openehr/v1"
SYSTEM_ID = "ehrdb"  # SERVER_NODENAME in compose.oracle.yml
GENERATOR_MARKER = "ehrbase-oracle/tools/generate_oracle.py"
SECRET_KEYS = (
    "ORACLE_POSTGRES_PASSWORD",
    "ORACLE_DB_ADMIN_PASSWORD",
    "ORACLE_DB_PASSWORD",
    "ORACLE_API_PASSWORD",
    "ORACLE_API_ADMIN_PASSWORD",
)
API_USER = "oracle"
API_ADMIN_USER = "oracle-admin"
# Upper bound on any EHRbase response body. The largest capture (the manifest) is about 0.25 MiB and
# the largest web template far less, so 16 MiB only trips on a runaway or hostile response.
MAX_RESPONSE_BYTES = 16 * 1024 * 1024


class OracleError(RuntimeError):
    """Aborts the run: infrastructure failure or an output that cannot be normalized safely."""


# --------------------------------------------------------------------------------------------
# Deterministic JSON. Numbers are kept as their exact source tokens so a capture never rewrites
# numeric text (1.0 stays 1.0, 1E+2 stays 1E+2); objects keep EHRbase's key order.
# --------------------------------------------------------------------------------------------


class Num(str):
    """A JSON number token preserved verbatim."""


def parse_json(raw: bytes):
    return json.loads(raw.decode("utf-8-sig"), parse_int=Num, parse_float=Num)


def _dump(value, depth: int) -> str:
    pad = "  " * (depth + 1)
    if isinstance(value, Num):
        return str(value)
    if value is None or isinstance(value, (bool, str)):
        return json.dumps(value, ensure_ascii=False)
    if isinstance(value, int):
        return str(value)
    if isinstance(value, dict):
        if not value:
            return "{}"
        items = (f"{pad}{json.dumps(k, ensure_ascii=False)}: {_dump(v, depth + 1)}" for k, v in value.items())
        return "{\n" + ",\n".join(items) + "\n" + "  " * depth + "}"
    if isinstance(value, list):
        if not value:
            return "[]"
        return "[\n" + ",\n".join(pad + _dump(v, depth + 1) for v in value) + "\n" + "  " * depth + "]"
    raise TypeError(f"unsupported JSON value {type(value).__name__}")


def to_json(value) -> str:
    return _dump(value, 0) + "\n"


def compact(value) -> str:
    """Single-line deterministic rendering, used for sort keys and diff values."""
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), default=str)


# --------------------------------------------------------------------------------------------
# Secrets and docker.
# --------------------------------------------------------------------------------------------


def ensure_env() -> dict[str, str]:
    if not ENV_FILE.exists():
        lines = "".join(f"{key}={secrets.token_hex(24)}\n" for key in SECRET_KEYS)
        # Created owner-read/write only (0600 on POSIX; Windows honours just the read-only bit) and
        # exclusively, so an existing file, and its secrets, are never overwritten.
        fd = os.open(ENV_FILE, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0), 0o600)
        with os.fdopen(fd, "wb") as handle:
            handle.write(lines.encode("utf-8"))
        print(f"created {ENV_FILE.relative_to(REPO)} with random throwaway secrets")
    values: dict[str, str] = {}
    for line in ENV_FILE.read_text(encoding="utf-8").splitlines():
        if line.strip() and not line.lstrip().startswith("#") and "=" in line:
            key, val = line.split("=", 1)
            values[key.strip()] = val.strip()
    missing = [k for k in SECRET_KEYS if not values.get(k)]
    if missing:
        raise OracleError(f"{ENV_FILE.relative_to(REPO)} lacks values for {', '.join(missing)}")
    return values


def _docker(*args: str) -> str:
    try:
        done = subprocess.run(["docker", *args], check=False, capture_output=True, text=True, timeout=900)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise OracleError(f"docker {args[0]} failed to run: {exc}") from exc
    if done.returncode != 0:
        # Compose/engine diagnostics never contain the secrets: they are interpolated server-side
        # from --env-file and `config` (which would print them) is never invoked.
        raise OracleError(f"docker {' '.join(args[:3])} exited {done.returncode}: {done.stderr.strip()[-2000:]}")
    return done.stdout


def _compose(*args: str) -> str:
    return _docker("compose", "--env-file", str(ENV_FILE), "-p", PROJECT, "-f", str(COMPOSE_FILE), *args)


def _project_resources() -> dict[str, list[str]]:
    label = f"label=com.docker.compose.project={PROJECT}"
    return {
        "containers": _docker("ps", "-a", "--filter", label, "--format", "{{.Names}}").split(),
        "networks": _docker("network", "ls", "--filter", label, "--format", "{{.Name}}").split(),
        "volumes": _docker("volume", "ls", "--filter", label, "--format", "{{.Name}}").split(),
    }


def stack_down() -> None:
    """`down -v`, then prove that no project container, network or volume (incl. anonymous) remains."""
    before = _project_resources()
    anonymous: list[str] = []
    for name in before["containers"]:
        mounts = json.loads(_docker("inspect", "--format", "{{json .Mounts}}", name) or "null") or []
        anonymous += [m["Name"] for m in mounts if m.get("Type") == "volume"]
    _compose("down", "-v", "--remove-orphans")
    after = _project_resources()
    existing = set(_docker("volume", "ls", "--format", "{{.Name}}").split())
    leftovers = {k: v for k, v in after.items() if v}
    if lingering := sorted(set(anonymous) & existing):
        leftovers["anonymous_volumes"] = lingering
    if leftovers:
        raise OracleError(f"`down -v` left project resources behind: {leftovers}")
    print(
        f"down -v verified: removed {len(before['containers'])} containers, {len(before['networks'])} networks, "
        f"{len(set(before['volumes']) | set(anonymous))} volumes; none remain"
    )


@contextmanager
def owned_stack(client: "Client"):
    """Start a fresh project stack owned by this run and always `down -v` it afterwards.

    Refuses (without touching anything) when the project already has resources: they belong to a
    parallel or aborted run, and only the explicit `down` command may remove them. Ownership starts
    with `up`, so a failed or partial `up` is still cleaned up.
    """
    if existing := {k: v for k, v in _project_resources().items() if v}:
        raise OracleError(f"compose project {PROJECT} already has resources {existing}; another run may be using it. "
                          f"If it is stale, remove it with `generate_oracle.py down` and retry")
    try:
        _compose("up", "-d")
        deadline = time.monotonic() + 420
        while True:
            try:
                if client.call("GET", "/rest/status").status == 200:
                    break
            except OracleError:
                pass
            if time.monotonic() > deadline:
                raise OracleError("EHRbase did not become ready within 420 s")
            time.sleep(3)
        print("EHRbase ready")
        yield
    finally:
        stack_down()


# --------------------------------------------------------------------------------------------
# HTTP.
# --------------------------------------------------------------------------------------------


@dataclass(frozen=True)
class Response:
    status: int
    content_type: str | None
    etag: str | None
    body: bytes

    def json(self):
        return parse_json(self.body)


class Client:
    """Minimal EHRbase client. HTTP error statuses are returned; transport failures raise.

    Requests go only to the loopback BASE_URL, over a plain HTTP opener with no ProxyHandler (so
    HTTP(S)_PROXY / system proxies never see the Basic credentials or the synthetic clinical
    payloads) and no redirect handler: a 3xx from the API is not followed and aborts the run.
    """

    def __init__(self, env: dict[str, str]):
        def basic(user: str, password: str) -> str:
            return "Basic " + base64.b64encode(f"{user}:{password}".encode()).decode()

        self._user = basic(API_USER, env["ORACLE_API_PASSWORD"])
        self._admin = basic(API_ADMIN_USER, env["ORACLE_API_ADMIN_PASSWORD"])
        self._opener = urllib.request.OpenerDirector()
        for handler in (urllib.request.HTTPHandler(), urllib.request.HTTPDefaultErrorHandler(),
                        urllib.request.HTTPErrorProcessor()):
            self._opener.add_handler(handler)

    def call(
        self,
        method: str,
        path: str,
        *,
        body: bytes | None = None,
        content_type: str | None = None,
        accept: str = "application/json",
        admin: bool = False,
        prefer: str | None = None,
        if_match: str | None = None,
        params: dict[str, str] | None = None,
    ) -> Response:
        url = BASE_URL + path + ("?" + urllib.parse.urlencode(params) if params else "")
        if urllib.parse.urlsplit(url).hostname != "127.0.0.1":
            raise OracleError(f"refusing to send credentials to non-loopback URL {url}")
        headers = {"Authorization": self._admin if admin else self._user, "Accept": accept}
        if content_type:
            headers["Content-Type"] = content_type
        if prefer:
            headers["Prefer"] = prefer
        if if_match:
            headers["If-Match"] = if_match
        request = urllib.request.Request(url, data=body, method=method, headers=headers)

        def response(resp, status: int) -> Response:
            # Shared by success and HTTPError responses: never buffer more than the cap (+1 to detect excess).
            data = resp.read(MAX_RESPONSE_BYTES + 1)
            if len(data) > MAX_RESPONSE_BYTES:
                raise OracleError(f"HTTP {status} response to {method} {path} exceeds {MAX_RESPONSE_BYTES} bytes")
            return Response(status, resp.headers.get("Content-Type"), resp.headers.get("ETag"), data)

        try:
            with self._opener.open(request, timeout=300) as resp:
                return response(resp, resp.status)
        except urllib.error.HTTPError as err:
            with err:
                if 300 <= err.code < 400:
                    raise OracleError(f"unexpected HTTP {err.code} redirect on {method} {path} "
                                      f"(to {err.headers.get('Location')!r}); redirects are never followed") from None
                return response(err, err.code)
        except (urllib.error.URLError, http.client.HTTPException, ConnectionError, TimeoutError) as exc:
            raise OracleError(f"transport failure on {method} {path}: {exc}") from exc


def version_uid(resp: Response) -> str:
    if not resp.etag:
        raise OracleError("EHRbase returned no ETag for a created version")
    return resp.etag.strip('"')


# --------------------------------------------------------------------------------------------
# Normalization.
# --------------------------------------------------------------------------------------------

UUID_RE = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
DATETIME_RE = re.compile(r"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:[.,]\d+)?)?(?:Z|[+-]\d{2}:?\d{2})?")


def parse_instant(text: str) -> dt.datetime | None:
    """Parse an ISO 8601 date-time with an offset to a UTC instant (microsecond precision)."""
    match = re.fullmatch(
        r"(\d{4}-\d{2}-\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:[.,](\d+))?)?(Z|[+-]\d{2}:?\d{2})?", text
    )
    if not match or not match.group(6):
        return None
    date, hh, mm, ss, frac, zone = match.groups()
    micro = int((frac or "0")[:6].ljust(6, "0"))
    offset = dt.timedelta(0)
    if zone != "Z":
        sign = 1 if zone[0] == "+" else -1
        digits = zone[1:].replace(":", "")
        offset = sign * dt.timedelta(hours=int(digits[:2]), minutes=int(digits[2:]))
    base = dt.datetime.fromisoformat(f"{date}T{hh}:{mm}:{ss or '00'}").replace(microsecond=micro)
    return (base - offset).replace(tzinfo=dt.timezone.utc)


@dataclass
class RunWindow:
    """Wall-clock span of the run; any instant inside it is server-generated, never clinical."""

    start: dt.datetime
    end: dt.datetime | None = None

    def contains(self, instant: dt.datetime) -> bool:
        end = self.end or dt.datetime.now(dt.timezone.utc)
        return self.start - dt.timedelta(minutes=15) <= instant <= end + dt.timedelta(minutes=15)

    def dates(self) -> set[str]:
        end = self.end or dt.datetime.now(dt.timezone.utc)
        days, day = set(), (self.start - dt.timedelta(days=1)).date()
        while day <= (end + dt.timedelta(days=1)).date():
            days.add(day.isoformat())
            day += dt.timedelta(days=1)
        return days


@dataclass
class Normalizer:
    """Replaces server-generated values with named placeholders; fails closed on anything unknown.

    Source-fixture UUIDs and clinical timestamps (outside the run window) are preserved. A UUID not
    present in the CNF sources and not registered, or a run-window instant that is not registered,
    raises instead of leaking a run-specific value into a capture.
    """

    source_uuids: frozenset[str]
    window: RunWindow
    uuids: dict[str, str] = field(default_factory=dict)
    instants: dict[dt.datetime, str] = field(default_factory=dict)

    def scoped(self) -> "Normalizer":
        return Normalizer(self.source_uuids, self.window, dict(self.uuids), dict(self.instants))

    def name_uuid(self, value: str, name: str) -> None:
        match = UUID_RE.search(value)
        if not match:
            raise OracleError(f"no UUID in {value!r} for {name}")
        uuid = match.group(0).lower()
        if uuid not in self.source_uuids:
            self.uuids.setdefault(uuid, name)

    def name_instant(self, value: str, name: str) -> None:
        instant = parse_instant(value)
        if instant is None:
            raise OracleError(f"unparseable instant {value!r} for {name}")
        self.instants.setdefault(instant, name)

    def text(self, value: str, *, volatile_now: bool = False) -> str:
        def uuid_sub(match: re.Match) -> str:
            uuid = match.group(0).lower()
            if uuid in self.uuids:
                return "{{" + self.uuids[uuid] + "}}"
            if uuid in self.source_uuids:
                return match.group(0)
            raise OracleError(f"unmapped generated UUID {match.group(0)} in {value[:200]!r}")

        def instant_sub(match: re.Match) -> str:
            instant = parse_instant(match.group(0))
            if instant is None or not self.window.contains(instant):
                return match.group(0)
            if instant in self.instants:
                return "{{" + self.instants[instant] + "}}"
            if volatile_now:
                return "{{RUN_TIME}}"
            raise OracleError(f"unregistered run-time instant {match.group(0)} in {value[:200]!r}")

        if value == SYSTEM_ID:
            return "{{SYSTEM_ID}}"
        out = UUID_RE.sub(uuid_sub, value)
        out = out.replace(f"::{SYSTEM_ID}::", "::{{SYSTEM_ID}}::").replace(f">{SYSTEM_ID}<", ">{{SYSTEM_ID}}<")
        out = DATETIME_RE.sub(instant_sub, out)
        for day in self.window.dates():
            if day in out:
                if not volatile_now:
                    raise OracleError(f"run date {day} survived normalization in {value[:200]!r}")
                out = out.replace(day, "{{RUN_DATE}}")
        return out

    def resolve(self, text: str) -> str:
        """Inverse of `text` for query templates: `{{NAME}}` becomes the registered UUID (or the
        system id), so a corpus query can address generated identifiers by their stable names."""
        by_name = {name: uuid for uuid, name in self.uuids.items()}
        by_name["SYSTEM_ID"] = SYSTEM_ID

        def sub(match: re.Match) -> str:
            if match.group(1) not in by_name:
                raise OracleError(f"query references unknown placeholder {match.group(0)}")
            return by_name[match.group(1)]

        return re.sub(r"\{\{([^{}]+)\}\}", sub, text)

    def tree(self, value, *, volatile_now: bool = False):
        if isinstance(value, Num):
            return value
        if isinstance(value, str):
            return self.text(value, volatile_now=volatile_now)
        if isinstance(value, list):
            return [self.tree(v, volatile_now=volatile_now) for v in value]
        if isinstance(value, dict):
            return {
                self.text(k, volatile_now=volatile_now): self.tree(v, volatile_now=volatile_now)
                for k, v in value.items()
            }
        return value

    def body(self, resp: Response):
        """Normalized response body: parsed JSON when it is JSON, otherwise normalized text."""
        if not resp.body:
            return None
        try:
            return self.tree(resp.json())
        except (ValueError, UnicodeDecodeError):
            return self.text(resp.body.decode("utf-8", errors="replace"))


def tree_diff(before, after, path: str = "") -> list[dict]:
    """Deterministic structural diff (object keys by name, arrays by index)."""
    if isinstance(before, dict) and isinstance(after, dict):
        out: list[dict] = []
        for key in before:
            if key in after:
                out += tree_diff(before[key], after[key], f"{path}/{key}")
            else:
                out.append({"op": "removed", "path": f"{path}/{key}", "before": _scalar(before[key])})
        out += [{"op": "added", "path": f"{path}/{k}", "after": _scalar(after[k])} for k in after if k not in before]
        return out
    if isinstance(before, list) and isinstance(after, list):
        out = []
        for index in range(max(len(before), len(after))):
            if index >= len(after):
                out.append({"op": "removed", "path": f"{path}/{index}", "before": _scalar(before[index])})
            elif index >= len(before):
                out.append({"op": "added", "path": f"{path}/{index}", "after": _scalar(after[index])})
            else:
                out += tree_diff(before[index], after[index], f"{path}/{index}")
        return out
    if compact(before) == compact(after) and type(before) is type(after):
        return []
    return [{"op": "changed", "path": path or "/", "before": _scalar(before), "after": _scalar(after)}]


def _scalar(value):
    return value if not isinstance(value, (dict, list)) else f"<{type(value).__name__} {len(value)}>"


# --------------------------------------------------------------------------------------------
# CNF inventory: every file in both vendored CNF folders gets an explicit disposition.
# --------------------------------------------------------------------------------------------

QUERY_COMPOSITIONS = "openehr-cnf-compositions/query/data_load/compositions/"
QUERY_EHRS = "openehr-cnf-compositions/query/data_load/ehrs/"
UPDATE_SOURCE = "openehr-cnf-compositions/compositions/valid/minimal_evaluation_1.composition.json"
METADATA_FILES = {".gitattributes", ".gitignore", "LICENSE", "LICENSE-Apache-2.0.txt", "SOURCE.md"}


@dataclass(frozen=True)
class SourceFile:
    source: str  # "<cnf-root>/<relative posix path>"
    path: Path

    @property
    def raw(self) -> bytes:
        return self.path.read_bytes()

    @property
    def sha256(self) -> str:
        return hashlib.sha256(self.raw).hexdigest()


@dataclass(frozen=True)
class Disposition:
    kind: str
    uses: tuple[str, ...] = ()
    excluded: str | None = None
    template_id: str | None = None


def _xml_root(raw: bytes) -> str | None:
    text = re.sub(rb"<\?xml.*?\?>|<!--.*?-->", b"", raw, flags=re.S)
    match = re.search(rb"<([A-Za-z_][\w.:-]*)", text)
    return match.group(1).decode() if match else None


def _xml_template_id(raw: bytes) -> str | None:
    match = re.search(rb"<template_id>\s*<value>([^<]*)</value>", raw)
    return match.group(1).decode("utf-8") if match else None


def classify(file: SourceFile) -> Disposition:
    name = file.path.name
    rel = file.source.split("/", 1)[1]
    ext = file.path.suffix.lower()
    if "/" not in rel and name in METADATA_FILES:
        return Disposition("vendor-metadata", excluded="vendoring provenance/licensing metadata, not a fixture")
    if rel.startswith("invalid_templates/"):
        return Disposition(
            "negative-template-fixture",
            excluded="CNF invalid_templates corpus (negative tests); the oracle captures accepted behaviour only",
        )
    if ext == ".opt":
        return Disposition("OPT", ("template-upload", "web-template"), template_id=_xml_template_id(file.raw))
    if ext == ".adl":
        return Disposition("ADL", excluded="ADL 1.4 archetype source; EHRbase ingests the flattened OPT instead")
    if ext == ".oet":
        return Disposition("OET", excluded="Ocean template design source; the OPT is the uploadable artifact")
    if ext not in (".xml", ".json"):
        raise OracleError(f"no disposition rule for {file.source}")
    if ".invalid." in name or "__invalid_" in name:
        return Disposition("COMPOSITION", excluded="CNF names this fixture invalid (negative test)")
    if "optdoesntexist" in name:
        return Disposition(
            "COMPOSITION", excluded="references a template_id that is absent by design (negative test)"
        )
    if ext == ".xml":
        root, template_id = _xml_root(file.raw), _xml_template_id(file.raw)
        if root == "version":
            return Disposition(
                "ORIGINAL_VERSION (XML)",
                excluded="VERSION wrapper for versioning/contribution conformance, not a standalone COMPOSITION",
                template_id=template_id,
            )
        if root == "composition":
            return Disposition("COMPOSITION (XML)", ("format-capture",), template_id=template_id)
        raise OracleError(f"unexpected XML root {root!r} in {file.source}")
    doc = parse_json(file.raw)
    rm_type = doc.get("_type")
    if rm_type == "CONTRIBUTION":
        return Disposition("CONTRIBUTION", excluded="CONTRIBUTION document; the contribution API is outside m1-12a")
    if rm_type == "EHR_STATUS":
        if file.source.startswith(QUERY_EHRS):
            return Disposition("EHR_STATUS", ("aql-seed-ehr",))
        return Disposition(
            "EHR_STATUS", excluded="EHR_STATUS fixture; EHR creation is exercised only to seed the AQL corpus"
        )
    if rm_type == "COMPOSITION" or doc.get("@type") == "COMPOSITION":
        uses = ["format-capture"]
        if file.source.startswith(QUERY_COMPOSITIONS):
            uses.append("aql-seed")
        if file.source == UPDATE_SOURCE:
            uses.append("aql-version-update")
        template_id = (doc.get("archetype_details") or {}).get("template_id", {}).get("value")
        kind = "COMPOSITION (JSON)" if rm_type else "COMPOSITION (legacy `@type` JSON)"
        return Disposition(kind, tuple(uses), template_id=template_id)
    raise OracleError(f"unexpected JSON _type {rm_type!r} in {file.source}")


def inventory() -> list[tuple[SourceFile, Disposition]]:
    out = []
    for root in CNF_ROOTS:
        base = VENDOR / root
        for path in sorted(p for p in base.rglob("*") if p.is_file()):
            file = SourceFile(f"{root}/{path.relative_to(base).as_posix()}", path)
            out.append((file, classify(file)))
    return sorted(out, key=lambda item: item[0].source)


def source_uuids(files: list[tuple[SourceFile, Disposition]]) -> frozenset[str]:
    found: set[str] = set()
    for file, _ in files:
        found.update(m.lower() for m in UUID_RE.findall(file.raw.decode("utf-8", errors="replace")))
    return frozenset(found)


def media_type(file: SourceFile) -> str:
    return "application/xml" if file.path.suffix.lower() == ".xml" else "application/json"


# --------------------------------------------------------------------------------------------
# Capture writer.
# --------------------------------------------------------------------------------------------


# Committed as vendor/ehrbase-oracle/captures/<rel> (31 characters of prefix), every repository-relative
# path stays within 140 characters, which keeps Windows checkouts of long worktree roots under MAX_PATH.
MAX_CAPTURE_PATH = 109
# A capture path segment must be portable: no '.'/'..', no Windows-reserved device names, no trailing
# dot or space (Windows strips them), no control characters, ':' (drive or alternate stream) or '\'.
_RESERVED_SEGMENT = re.compile(r"(?i)(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?")


def _is_link(path: Path) -> bool:
    return path.is_symlink() or getattr(path, "is_junction", lambda: False)()


class Captures:
    """Owns the output tree; every file written is recorded for the manifest.

    Every write lands on a regular, singly-linked file strictly inside `root`: a relative path that
    is not portable or escapes the root, or an existing symlink, junction or hard link anywhere on
    the way, raises OracleError before anything is created.
    """

    def __init__(self, root: Path):
        self.root = root
        self.provenance: dict[str, dict] = {}

    def _target(self, rel: str) -> Path:
        if not isinstance(rel, str) or not rel or rel.startswith("/") or any(
                c in rel for c in "\\:") or any(ord(c) < 32 for c in rel):
            raise OracleError(f"capture path is not a portable relative POSIX path: {rel!r}")
        parts = rel.split("/")
        for part in parts:
            if part in ("", ".", "..") or part != part.rstrip(" .") or _RESERVED_SEGMENT.fullmatch(part):
                raise OracleError(f"capture path has an unsafe segment {part!r}: {rel!r}")
        if len(rel) > MAX_CAPTURE_PATH:
            raise OracleError(f"capture path exceeds {MAX_CAPTURE_PATH} characters ({len(rel)}): {rel}")
        path = self.root
        for part in parts:  # before mkdir, which would otherwise create directories through a link
            path = path / part
            if _is_link(path):
                raise OracleError(f"refusing to write {rel}: {path} is a symlink or junction")
        return path

    def write(self, rel: str, content, provenance: dict) -> str:
        path = self._target(rel)
        text = content if isinstance(content, str) else to_json(content)
        if "\r" in text:
            text = text.replace("\r\n", "\n")
        path.parent.mkdir(parents=True, exist_ok=True)
        if not path.parent.resolve().is_relative_to(self.root.resolve()):
            raise OracleError(f"refusing to write {rel}: it resolves outside {self.root}")
        if path.exists() and (not path.is_file() or path.stat().st_nlink != 1):
            raise OracleError(f"refusing to write {rel}: the existing entry is not a singly-linked regular file")
        path.write_bytes(text.encode("utf-8"))
        self.provenance[rel] = provenance
        return rel

    def write_manifest(self, header: dict) -> None:
        files = []
        for rel in sorted(self.provenance):
            data = (self.root / rel).read_bytes()
            files.append({"path": rel, "sha256": hashlib.sha256(data).hexdigest(), "bytes": len(data), **self.provenance[rel]})
        self.write("manifest.json", {**header, "files": files}, {})


def safe_segment(text: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "_", text)


def case_id(source: str) -> str:
    """Short, stable folder name for a fixture: its file name (at most 40 characters) plus the first
    8 hex digits of the sha256 of its full source path, because CNF file names repeat across
    directories. The full source path is recorded next to the case id in stages.json, summary.json
    and inventory.json."""
    name = safe_segment(source.rsplit("/", 1)[-1])[:40]
    return f"{name}-{hashlib.sha256(source.encode('utf-8')).hexdigest()[:8]}"


# --------------------------------------------------------------------------------------------
# Stage A1: templates (all valid OPTs, duplicate template_ids snapshotted independently).
# --------------------------------------------------------------------------------------------

TEMPLATE_PATH = OPENEHR + "/definition/template/adl1.4"


def web_template_file(file: SourceFile) -> str:
    return "templates/web-templates/" + file.source.split("valid_templates/", 1)[1] + ".webtemplate.json"


def capture_templates(client: Client, norm: Normalizer, out: Captures, opts: list[tuple[SourceFile, Disposition]]):
    """POST every OPT in source-path order. The first OPT per template_id is the primary; a later
    OPT with the same id (HTTP 409) is installed through the admin API, snapshotted, and the
    primary is reinstated and re-verified before anything else runs.

    Returns ({template_id: primary OPT}, {template_id: [variant OPTs]})."""

    def snapshot(template_id: str) -> tuple[Response, Response]:
        quoted = urllib.parse.quote(template_id, safe="")
        web = client.call("GET", f"{TEMPLATE_PATH}/{quoted}", accept="application/openehr.wt+json")
        opt = client.call("GET", f"{TEMPLATE_PATH}/{quoted}", accept="application/xml")
        return web, opt

    def record_snapshot(file: SourceFile, web: Response, opt: Response, step: dict) -> None:
        step["web_template"] = {"status": web.status, "content_type": web.content_type}
        step["opt_readback"] = {"status": opt.status, "sha256": hashlib.sha256(opt.body).hexdigest()}
        if web.status == 200:
            step["web_template"]["file"] = out.write(
                web_template_file(file), norm.body(web),
                {"stage": "templates", "source": file.source,
                 "request": "GET definition/template/adl1.4/{template_id} Accept: application/openehr.wt+json"},
            )
        else:
            step["web_template"]["body"] = norm.body(web)

    primaries: dict[str, tuple[SourceFile, bytes, bytes]] = {}
    log = []
    for file, disp in opts:
        entry = {"source": file.source, "sha256": file.sha256, "template_id": disp.template_id}
        post = client.call("POST", TEMPLATE_PATH, body=file.raw, content_type="application/xml", accept="*/*")
        entry["post"] = {"status": post.status, "body": norm.body(post)}
        if post.status in (200, 201):
            entry["role"] = "primary"
            web, opt = snapshot(disp.template_id)
            record_snapshot(file, web, opt, entry)
            primaries[disp.template_id] = (file, web.body, opt.body)
        elif post.status == 409 and disp.template_id in primaries:
            primary, primary_web, primary_opt = primaries[disp.template_id]
            entry["role"] = f"variant of {primary.source}"
            admin_path = "/rest/admin/template/" + urllib.parse.quote(disp.template_id, safe="")
            put = client.call("PUT", admin_path, body=file.raw, content_type="application/xml",
                              accept="application/xml", admin=True)
            entry["admin_put"] = {"status": put.status, "body": norm.body(put)}
            if put.status == 200:
                web, opt = snapshot(disp.template_id)
                record_snapshot(file, web, opt, entry)
                entry["web_template"]["identical_to_primary"] = web.body == primary_web
                entry["opt_readback"]["identical_to_primary"] = opt.body == primary_opt
            restore = client.call("PUT", admin_path, body=primary.raw, content_type="application/xml",
                                  accept="application/xml", admin=True)
            web, opt = snapshot(disp.template_id)
            restored = restore.status == 200 and web.body == primary_web and opt.body == primary_opt
            entry["primary_restored"] = {"status": restore.status, "verified_identical": restored}
            if not restored:
                raise OracleError(f"could not reinstate primary OPT {primary.source}")
        else:
            entry["role"] = "rejected"
        log.append(entry)
    out.write("templates/uploads.json", {"stack": "A (format captures)", "uploads": log},
              {"stage": "templates", "sources": "all valid_templates/**/*.opt"})
    variants: dict[str, list[SourceFile]] = {}
    for (file, disp), entry in zip(opts, log):
        if entry["role"].startswith("variant of "):
            variants.setdefault(disp.template_id, []).append(file)
    return {tid: file for tid, (file, _, _) in primaries.items()}, variants


# --------------------------------------------------------------------------------------------
# Stage A2: canonical / FLAT / STRUCTURED captures with re-ingest.
# --------------------------------------------------------------------------------------------


def _strip_uid(value, uid: str):
    """Remove `_uid` members that carry the composition's own version uid (FLAT and STRUCTURED)."""
    if isinstance(value, dict):
        kept = {}
        for key, val in value.items():
            if (key == "_uid" or key.endswith("/_uid")) and val in (uid, [uid]):
                continue
            kept[key] = _strip_uid(val, uid)
        return kept
    if isinstance(value, list):
        return [_strip_uid(v, uid) for v in value]
    return value


def create_ehr(client: Client, norm: Normalizer, key: str, status_body: bytes | None = None) -> tuple[str, Response]:
    resp = client.call("POST", OPENEHR + "/ehr", body=status_body,
                       content_type="application/json" if status_body else None, prefer="return=representation")
    if resp.status != 201:
        raise OracleError(f"EHR creation for {key} failed with HTTP {resp.status}: {resp.body[:300]!r}")
    ehr = resp.json()
    norm.name_uuid(ehr["ehr_id"]["value"], f"EHR:{key}")
    norm.name_uuid(ehr["ehr_status"]["id"]["value"], f"EHR_STATUS:{key}")
    norm.name_instant(ehr["time_created"]["value"], f"TIME:{key}:ehr_created")
    return ehr["ehr_id"]["value"], resp


# FLAT keys that EHRbase 2.39.0 emits for EVENT_CONTEXT / participations under `<tree>/`. On input the
# openEHR SDK (FlatJsonUnmarshaller; openEHR_SDK v2.36.0 = 0c0f6de7, the SDK version EHRbase 2.39.0
# reports) does not consume them there; it reads the same data from the `ctx/` default-value keys
# instead. Measured: the raw stage answers 400 "Could not consume Parts".
CTX_MEMBERS = ("start_time", "setting", "_participation", "_end_time", "_location", "_health_care_facility")
CTX_PARTICIPATION_ATTRS = ("name", "function", "mode", "id", "id_scheme", "id_namespace")


def flat_tree_id(flat: dict) -> str:
    return next(iter(flat)).split("/", 1)[0]


def flat_to_ctx(flat: dict) -> tuple[dict, dict, list[str], list[str]]:
    """Key-preserving compatibility transform for FLAT re-ingest.

    Moves each emitted context key to its SDK `ctx/` default-value key without changing its value.
    `setting|value` / `setting|terminology` are dropped only when the terminology is `openehr` (the
    SDK derives both from the openehr code); every key with no `ctx/` form is kept unchanged so that
    the server's answer to it is measured rather than assumed.

    Returns (payload, {emitted key: ctx key}, implied (dropped) keys, unmapped (kept) keys).
    """
    tree = flat_tree_id(flat)
    openehr_setting = flat.get(f"{tree}/setting|terminology") == "openehr"
    out: dict = {}
    key_map: dict[str, str] = {}
    implied: list[str] = []
    unmapped: list[str] = []
    for key, value in flat.items():
        rest = key[len(tree) + 1:] if key.startswith(tree + "/") else None
        member = None if rest is None else next(
            (m for m in CTX_MEMBERS if rest == m or rest.startswith((m + "|", m + ":", m + "/"))), None)
        if member is None:
            out[key] = value
            continue
        target = None
        if rest == "start_time":
            target = "ctx/time"
        elif rest == "_end_time":
            target = "ctx/end_time"
        elif rest == "_location":
            target = "ctx/location"
        elif rest == "setting|code" and openehr_setting:
            target = "ctx/setting"
        elif rest in ("setting|value", "setting|terminology") and openehr_setting:
            implied.append(key)
            continue
        elif rest.startswith("_participation:"):
            index, _, attr = rest[len("_participation:"):].partition("|")
            if index.isdigit() and attr in CTX_PARTICIPATION_ATTRS:
                target = f"ctx/participation_{attr}:{index}"
        if target is None:
            unmapped.append(key)
            out[key] = value
        else:
            key_map[key] = target
            out[target] = value
    return out, key_map, implied, unmapped


def flat_lossy_diagnostic(ctx_payload: dict, unmapped: list[str], tree: str) -> tuple[dict, dict[str, str]]:
    """The ctx payload minus every key EHRbase refused or cannot represent. NOT a round trip: it
    exists only to expose what the server does with the remaining content, and every dropped key is
    returned with the reason."""
    dropped: dict[str, str] = {}
    for key in unmapped:
        dropped[key] = ("no ctx/ default-value form; refused as an unconsumed FLAT path "
                        "(stage reingest:FLAT:ctx-adapted, HTTP 400)")
    for attr in ("id", "id_namespace", "id_scheme"):
        key = f"{tree}/composer|{attr}"
        if key in ctx_payload:
            dropped[key] = ("composer external_ref: the SDK's PartyIdentifiedRMUnmarshaller (openEHR_SDK v2.36.0, 0c0f6de7) "
                            "always builds PARTY_REF(type PARTY, GENERIC_ID) and the source HIER_OBJECT_ID has no "
                            "scheme, so the reference is refused (stage reingest:FLAT:ctx-adapted, HTTP 422) or lost")
    return {k: v for k, v in ctx_payload.items() if k not in dropped}, dropped


def _reingest(client: Client, norm: Normalizer, out: Captures, *, comp_path: str, readback: str, prov: dict,
              canonical, payload: dict, fmt: str, template_id: str, label: str) -> dict:
    """POST a simplified-format payload, read the result back as canonical JSON (written to the
    capture path `readback`) and diff it."""
    params = {"format": fmt, "templateId": template_id}
    resp = client.call("POST", comp_path, body=to_json(payload).encode("utf-8"),
                       content_type="application/json", params=params, prefer="return=minimal")
    stage = {"request": f"POST ehr/{{ehr_id}}/composition?format={fmt}&templateId={{template_id}} "
                        "Content-Type: application/json",
             "status": resp.status}
    if resp.status not in (201, 204):
        stage["rejection"] = norm.body(resp)
        return stage
    re_uid = version_uid(resp)
    norm.name_uuid(re_uid, f"COMPOSITION:{label}")
    read = client.call("GET", f"{comp_path}/{re_uid}", accept="application/json")
    stage["readback_status"] = read.status
    if read.status != 200:
        stage["readback_rejection"] = norm.body(read)
        return stage
    doc = read.json()
    if canonical is not None and "context" not in canonical and isinstance(doc.get("context"), dict):
        # The SDK adds a default EVENT_CONTEXT (start_time = now) when the input carries none.
        norm.name_instant(doc["context"]["start_time"]["value"], f"TIME:{label}:sdk_default_context_start_time")
    tree = norm.tree(doc)
    stage["readback_file"] = out.write(readback, tree,
                                       {**prov, "request": stage["request"] + " then GET canonical JSON"})
    if canonical is not None:
        # The re-ingested version necessarily has a new uid; every other difference is reported.
        stage["canonical_roundtrip_diff"] = [d for d in tree_diff(canonical, tree) if d["path"] != "/uid/value"]
    return stage


def _leaves(node, path: str = ""):
    if isinstance(node, dict):
        for key, value in node.items():
            yield from _leaves(value, f"{path}/{key}")
    elif isinstance(node, list):
        for index, value in enumerate(node):
            yield from _leaves(value, f"{path}/{index}")
    else:
        yield path, node


def _value_form(value) -> str:
    """Comparable form of a scalar: numbers compare by value (10 == 10.0), everything else verbatim."""
    if isinstance(value, bool) or value is None:
        return json.dumps(value)
    if isinstance(value, (int, float)):
        return repr(float(value))
    return value


def _field_key(path: str) -> str:
    """The last three attribute names of a canonical path, e.g. `mode/defining_code/code_string`."""
    return "/".join([s for s in path.split("/") if s and not s.isdigit()][-3:])


def emitter_field_report(cases: list[dict]) -> dict:
    """Measure, per canonical leaf, whether the FLAT and STRUCTURED emitters carried its value and
    what the lossy FLAT re-ingest did with it.

    `cases` items: case, canonical, flat, structured (normalized trees; flat/structured may be None),
    lossy_input (the posted lossy payload, or None) and lossy_diff (tree_diff of canonical vs the
    lossy readback, or None when there was no readback). Leaves named `_type` (implied by both
    emitters) and `/uid/value` (a re-ingest is a new version by construction) are not measured.

    A value is "absent" from an emitter document when no scalar of that document has the same value
    anywhere; that is direct evidence the emitter did not carry it verbatim. "Present" is weaker (the
    same value may occur elsewhere), so the counts are lower bounds on omissions. A readback
    difference is attributed per differing subtree (the `removed`/`changed` diff entry covering the
    leaf): the subtree counts as dropped by the diagnostic when any of its values is in flat.json but
    not in the posted lossy input; otherwise its emitted values count as altered by the parser.
    Classes, only for cases with a lossy readback:
      flat_omitted_lost        absent from flat.json and changed/removed in the readback
      flat_omitted_restored    absent from flat.json yet equal in the readback (server re-derived it)
      diagnostic_dropped_lost  in flat.json, in a differing subtree the lossy diagnostic dropped from
      parser_altered           in flat.json, in a differing subtree whose values were all posted
    """
    rows: dict[str, dict] = {}
    added: dict[str, dict] = {}
    for case in cases:
        canonical = case["canonical"]
        leaves = [(path, _value_form(value), value) for path, value in _leaves(canonical)
                  if not path.endswith("/_type") and path != "/uid/value"]
        emitted = {fmt: None if case[fmt] is None else {_value_form(v) for _, v in _leaves(case[fmt])}
                   for fmt in ("flat", "structured")}
        lossy_diff = case["lossy_diff"]
        dropped_subtree: dict[str, bool] = {}
        if lossy_diff is not None:
            posted = {_value_form(v) for _, v in _leaves(case["lossy_input"])}
            for d in lossy_diff:
                if d["op"] in ("removed", "changed"):
                    root = d["path"]
                    dropped_subtree[root] = any(
                        form in emitted["flat"] and form not in posted
                        for path, form, _ in leaves if path == root or path.startswith(root + "/"))
        for path, form, value in leaves:
            counts = {}
            for fmt, values in emitted.items():
                if values is not None and form not in values:
                    counts[f"absent_from_{fmt}"] = 1
            if lossy_diff is not None:
                root = next((r for r in dropped_subtree if path == r or path.startswith(r + "/")), None)
                if form not in emitted["flat"]:
                    counts["flat_omitted_restored" if root is None else "flat_omitted_lost"] = 1
                elif root is not None:
                    counts["diagnostic_dropped_lost" if dropped_subtree[root] else "parser_altered"] = 1
            if not counts:
                continue
            key = _field_key(path)
            row = rows.setdefault(key, {"field": key, "leaves": 0, "cases": set(), "example": None})
            row["leaves"] += 1
            row["cases"].add(case["case"])
            row["example"] = row["example"] or {"case": case["case"], "path": path, "canonical_value": value}
            for name, n in counts.items():
                row[name] = row.get(name, 0) + n
        for d in lossy_diff or []:
            if d["op"] == "added":
                key = re.sub(r"/\d+(?=/|$)", "/#", d["path"])
                entry = added.setdefault(key, {"path": key, "count": 0, "example_case": case["case"]})
                entry["count"] += 1
    measured = sorted(rows.values(), key=lambda r: r["field"])
    for row in measured:
        row["cases"] = len(row["cases"])
    return {
        "cases": len(cases),
        "cases_with_lossy_readback": sum(1 for c in cases if c["lossy_diff"] is not None),
        "fields": measured,
        "lossy_readback_added": sorted(added.values(), key=lambda a: a["path"]),
    }


def capture_formats(client: Client, base: Normalizer, out: Captures, fixtures: list[tuple[SourceFile, Disposition]],
                    *, root: str = "compositions", stack: str = "A (format captures)",
                    template_opts: dict[str, str] | None = None):
    """Captures go to `<root>/<case id>/`; the lossy FLAT diagnostic (never an expectation) goes only
    to `diagnostics/<first segment of root>/<case id>/`, linked from stages.json."""
    diag_root = f"diagnostics/{root.split('/', 1)[0]}"
    summary = []
    field_cases = []
    for file, disp in fixtures:
        norm = base.scoped()
        case = case_id(file.source)
        folder = f"{root}/{case}"
        diag = f"{diag_root}/{case}"
        prov = {"stage": "formats", "source": file.source}
        ehr_id, _ = create_ehr(client, norm, "fixture")
        comp_path = f"{OPENEHR}/ehr/{ehr_id}/composition"
        stages: dict[str, dict] = {}
        record = {"case": case, "source": file.source, "sha256": file.sha256, "template_id": disp.template_id,
                  **({"template_opt": template_opts[disp.template_id]} if template_opts else {}),
                  "source_media_type": media_type(file), "stages": stages}
        diff_counts: dict[str, int] = {}
        create = client.call("POST", comp_path, body=file.raw, content_type=media_type(file), prefer="return=minimal")
        stages["create"] = {"request": f"POST ehr/{{ehr_id}}/composition Content-Type: {media_type(file)}",
                            "status": create.status}
        if create.status not in (201, 204):
            stages["create"]["rejection"] = norm.body(create)
        else:
            uid = version_uid(create)
            norm.name_uuid(uid, "COMPOSITION:canonical")
            stages["create"]["version_uid"] = norm.text(uid)
            reads = [("canonical.json", "JSON", "application/json")]
            if media_type(file) == "application/xml":
                reads.append(("canonical.xml", "XML", "application/xml"))
            reads += [("flat.json", "FLAT", "application/json"), ("structured.json", "STRUCTURED", "application/json")]
            raw: dict[str, Response] = {}
            for name, fmt, accept in reads:
                params = {"format": fmt} if fmt in ("FLAT", "STRUCTURED") else None
                resp = client.call("GET", f"{comp_path}/{uid}", accept=accept, params=params)
                stage = {"request": "GET ehr/{ehr_id}/composition/{version_uid}"
                                    + (f"?format={fmt}" if params else "") + f" Accept: {accept}",
                         "status": resp.status, "content_type": resp.content_type}
                if resp.status == 200:
                    content = norm.body(resp) if fmt != "XML" else norm.text(resp.body.decode("utf-8")) + "\n"
                    stage["file"] = out.write(f"{folder}/{name}", content, {**prov, "request": stage["request"]})
                    raw[fmt] = resp
                else:
                    stage["rejection"] = norm.body(resp)
                stages[f"read:{fmt}"] = stage
            canonical = norm.tree(raw["JSON"].json()) if "JSON" in raw else None
            common = dict(comp_path=comp_path, prov=prov, canonical=canonical, template_id=disp.template_id)
            flat_payload = None
            for fmt in ("FLAT", "STRUCTURED"):
                if fmt not in raw:
                    continue
                payload = _strip_uid(raw[fmt].json(), uid)
                if fmt == "FLAT":
                    flat_payload = payload
                stage = _reingest(client, norm, out, payload=payload, fmt=fmt, label=f"{fmt.lower()}-reingest",
                                  readback=f"{folder}/reingest-{fmt.lower()}.json", **common)
                stages[f"reingest:{fmt}"] = {
                    "kind": "exact: the server's own output, only its `_uid` removed",
                    "input": f"{fmt.lower()}.json with the composition's own `_uid` removed "
                             "(EHRbase honours a client uid on create and would answer 409 for a duplicate)",
                    "input_removed": tree_diff(norm.tree(raw[fmt].json()), norm.tree(payload)),
                    **stage,
                }
            lossy = None
            if flat_payload:
                ctx_payload, key_map, implied, unmapped = flat_to_ctx(flat_payload)
                stage = _reingest(client, norm, out, payload=ctx_payload, fmt="FLAT", label="flat-ctx-adapted-reingest",
                                  readback=f"{folder}/reingest-flat-ctx.json", **common)
                stages["reingest:FLAT:ctx-adapted"] = {
                    "kind": "adapted, value-preserving: emitted context keys renamed to SDK ctx/ keys",
                    "key_map": norm.tree(key_map), "implied_dropped": norm.tree(implied),
                    "unmapped_kept": norm.tree(unmapped), **stage,
                }
                lossy_payload, dropped = flat_lossy_diagnostic(ctx_payload, unmapped, flat_tree_id(flat_payload))
                lossy_input = out.write(f"{diag}/flat-lossy-input.json", norm.tree(lossy_payload),
                                        {**prov, "request": "lossy FLAT diagnostic payload (not a server response)"})
                lossy = _reingest(client, norm, out, payload=lossy_payload, fmt="FLAT",
                                  label="flat-lossy-diagnostic-reingest",
                                  readback=f"{diag}/flat-lossy-readback.json", **common)
                lossy = {"kind": "LOSSY diagnostic, never an expectation: ctx-adapted input with the keys below "
                                 "removed", "input_file": lossy_input, "dropped": norm.tree(dropped), **lossy}
                lossy_log = out.write(f"{diag}/flat-lossy-stage.json", {"case": case, "source": file.source, **lossy},
                                      {**prov, "request": "lossy FLAT diagnostic stage log"})
                stages["reingest:FLAT:lossy-diagnostic"] = {
                    "kind": "LOSSY diagnostic, never an expectation; details only under diagnostics/",
                    "status": lossy["status"], "diagnostic_log": lossy_log,
                }
            for name, stage in [*stages.items(), *([("reingest:FLAT:lossy-diagnostic", lossy)] if lossy else [])]:
                if "canonical_roundtrip_diff" in stage:
                    diff_counts[f"{name}:roundtrip_diffs"] = len(stage["canonical_roundtrip_diff"])
            if canonical is not None:
                field_cases.append({
                    "case": case, "canonical": canonical,
                    "flat": norm.tree(raw["FLAT"].json()) if "FLAT" in raw else None,
                    "structured": norm.tree(raw["STRUCTURED"].json()) if "STRUCTURED" in raw else None,
                    "lossy_input": norm.tree(lossy_payload) if lossy else None,
                    "lossy_diff": lossy.get("canonical_roundtrip_diff") if lossy else None,
                })
        out.write(f"{folder}/stages.json", record, {**prov, "request": "stage log"})
        summary.append({
            "case": case,
            "source": file.source,
            "template_id": disp.template_id,
            **({"template_opt": template_opts[disp.template_id]} if template_opts else {}),
            **{name: stage["status"] for name, stage in stages.items()},
            **diff_counts,
        })
        print(f"  {file.source}: " + ", ".join(f"{n}={s['status']}" for n, s in stages.items()))
    out.write(f"{root}/summary.json", {"stack": stack, "fixtures": summary},
              {"stage": "formats", "request": f"summary of {root}/*/stages.json"})
    out.write(f"{diag_root}/emitter-fields.json", {
        "stack": stack,
        "description": "Diagnostic only, never an expectation. Per canonical field: values absent from the FLAT and "
                       "STRUCTURED emitter output, and the lossy FLAT re-ingest outcome. See emitter_field_report "
                       "in tools/generate_oracle.py for the exact method and its limits.",
        **emitter_field_report(field_cases),
    }, {"stage": "formats", "request": f"derived from {root}/*/canonical.json, flat.json, structured.json "
                                       f"and {diag_root}/*/flat-lossy-*.json"})


# --------------------------------------------------------------------------------------------
# Stage C: variant OPTs as the sole holder of their template_id on a fresh stack.
# --------------------------------------------------------------------------------------------


def capture_variants(client: Client, norm: Normalizer, out: Captures, variants: dict[str, list[SourceFile]],
                     fixtures: list[tuple[SourceFile, Disposition]]) -> None:
    """On stack A a variant OPT is only ever installed over its primary (admin PUT) and the primary
    is reinstated, so no fixture is ever validated against a variant. Here each variant is the first
    and only OPT POSTed for its template_id, and every format-capture fixture of that template_id is
    replayed against it: the selection is by template_id, not by outcome."""
    for template_id, files in variants.items():
        if len(files) != 1:
            raise OracleError(f"template_id {template_id} has {len(files)} variants; stack C holds one per id")
    uploads = []
    held: dict[str, str] = {}
    for template_id in sorted(variants):
        file = variants[template_id][0]
        post = client.call("POST", TEMPLATE_PATH, body=file.raw, content_type="application/xml", accept="*/*")
        entry = {"template_id": template_id, "source": file.source, "sha256": file.sha256,
                 "post": {"status": post.status, "body": norm.body(post)}}
        if post.status in (200, 201):
            held[template_id] = file.source
            quoted = urllib.parse.quote(template_id, safe="")
            web = client.call("GET", f"{TEMPLATE_PATH}/{quoted}", accept="application/openehr.wt+json")
            entry["web_template"] = {"status": web.status}
            if web.status == 200:
                content = to_json(norm.body(web))
                stack_a = out.root / web_template_file(file)
                same = stack_a.is_file() and stack_a.read_text(encoding="utf-8") == content
                entry["web_template"]["identical_to_stack_a_admin_put_snapshot"] = same
                if not same:
                    entry["web_template"]["file"] = out.write(
                        f"variants/web-templates/{web_template_file(file).split('/', 2)[2]}", content,
                        {"stage": "variants", "source": file.source,
                         "request": "GET definition/template/adl1.4/{template_id} Accept: application/openehr.wt+json"})
        uploads.append(entry)
    out.write("variants/uploads.json", {"stack": "C (variant OPTs as sole template holders)", "uploads": uploads},
              {"stage": "variants", "sources": "valid_templates OPTs whose template_id was taken on stack A"})
    selected = [(f, d) for f, d in fixtures if d.template_id in held]
    capture_formats(client, norm, out, selected, root="variants/compositions",
                    stack="C (variant OPTs as sole template holders)", template_opts=held)


# --------------------------------------------------------------------------------------------
# Stage B: AQL corpus over seeded CNF query data.
# --------------------------------------------------------------------------------------------


def _source(files: dict[str, SourceFile], source: str) -> SourceFile:
    if source not in files:
        raise OracleError(f"seed source {source} not found")
    return files[source]


def register_version(client: Client, norm: Normalizer, ehr_id: str, uid: str, key: str, version: int) -> None:
    vo = uid.split("::")[0]
    resp = client.call("GET", f"{OPENEHR}/ehr/{ehr_id}/versioned_composition/{vo}/version/{uid}")
    if resp.status != 200:
        raise OracleError(f"version lookup for {key} v{version} failed with HTTP {resp.status}")
    doc = resp.json()
    norm.name_uuid(doc["contribution"]["id"]["value"], f"CONTRIBUTION:{key}:v{version}")
    norm.name_instant(doc["commit_audit"]["time_committed"]["value"], f"TIME:{key}:v{version}:committed")


def seed_aql(client: Client, norm: Normalizer, files: dict[str, SourceFile], template_files: dict[str, SourceFile]):
    seed = {"stack": "B (AQL corpus)", "templates": [], "ehrs": [], "compositions": []}
    for template_id in sorted(template_files):
        file = template_files[template_id]
        resp = client.call("POST", TEMPLATE_PATH, body=file.raw, content_type="application/xml", accept="*/*")
        seed["templates"].append({"template_id": template_id, "source": file.source, "status": resp.status})
        if resp.status != 201:
            raise OracleError(f"AQL stack template upload {file.source} failed: HTTP {resp.status}")
    plan: dict[str, list[str]] = {}
    for n in range(1, 11):
        key = f"EHR{n:02d}"
        if n <= 9:
            plan[key] = [
                f"minimal_action2_{(n - 1) % 3 + 1}", f"minimal_admin_{(n - 1) % 3 + 1}",
                f"minimal_evaluation_{(n - 1) % 4 + 1}", f"minimal_instruction_{(n - 1) % 4 + 1}",
                f"minimal_observation_{(n - 1) % 4 + 1}",
            ]
        else:
            plan[key] = []
    plan["EHR01"].append("all_types")
    plan["EHR02"].append("all_types_v2")
    updates = {"EHR01/minimal_evaluation_1": [UPDATE_SOURCE, QUERY_COMPOSITIONS + "minimal_evaluation_1.composition.json"]}
    for key, names in plan.items():
        status_file = _source(files, f"{QUERY_EHRS}ehr_status_{key[3:]}.json")
        ehr_id, resp = create_ehr(client, norm, key, status_file.raw)
        status_uid = resp.json()["ehr_status"]["id"]["value"]
        status_version = client.call("GET", f"{OPENEHR}/ehr/{ehr_id}/versioned_ehr_status/version/{status_uid}")
        if status_version.status != 200:
            raise OracleError(f"EHR_STATUS version lookup for {key} failed: HTTP {status_version.status}")
        doc = status_version.json()
        norm.name_uuid(doc["contribution"]["id"]["value"], f"CONTRIBUTION:{key}:ehr_status:v1")
        norm.name_instant(doc["commit_audit"]["time_committed"]["value"], f"TIME:{key}:ehr_status:v1:committed")
        seed["ehrs"].append({"key": key, "source": status_file.source, "status": resp.status})
        for name in names:
            file = _source(files, f"{QUERY_COMPOSITIONS}{name}.composition.json")
            ckey = f"{key}/{name}"
            resp = client.call("POST", f"{OPENEHR}/ehr/{ehr_id}/composition", body=file.raw,
                               content_type="application/json", prefer="return=minimal")
            if resp.status not in (201, 204):
                # Recorded, not fatal: the rejection is itself oracle evidence (e.g. all_types fails
                # EHRbase's DV_DATE pattern validation) and the corpus results show what is absent.
                seed["compositions"].append({"key": ckey, "ehr": key, "versions": [
                    {"version": 1, "source": file.source, "status": resp.status, "rejection": norm.body(resp)}]})
                continue
            uid = version_uid(resp)
            norm.name_uuid(uid, f"COMPOSITION:{ckey}")
            register_version(client, norm, ehr_id, uid, ckey, 1)
            versions = [{"version": 1, "source": file.source, "status": resp.status}]
            for number, source in enumerate(updates.get(ckey, []), start=2):
                update = client.call("PUT", f"{OPENEHR}/ehr/{ehr_id}/composition/{uid.split('::')[0]}",
                                     body=_source(files, source).raw, content_type="application/json",
                                     prefer="return=minimal", if_match=uid)
                if update.status not in (200, 204):
                    raise OracleError(f"update of {ckey} to v{number} failed: HTTP {update.status}")
                uid = version_uid(update)
                register_version(client, norm, ehr_id, uid, ckey, number)
                versions.append({"version": number, "source": source, "status": update.status})
            seed["compositions"].append({"key": ckey, "ehr": key, "versions": versions})
    return seed


def corpus_request(query: dict, norm: "Normalizer") -> dict:
    """The ITS-REST ad-hoc query body for one corpus entry, with `{{NAME}}` placeholders resolved.

    `query_parameters` (optional) binds `$name` operands; EHRbase reads it from the body key of the
    same name (OpenehrQueryController, v2.39.0). Every bound name must occur as `$name` in `q`, so a
    misspelt binding fails the run instead of silently producing an unbound-parameter refusal.
    """
    body: dict = {"q": norm.resolve(query["q"])}
    params = query.get("query_parameters")
    if params is None:
        return body
    if not isinstance(params, dict) or not params:
        raise OracleError(f"query {query['id']}: query_parameters must be a non-empty object")
    for name in params:
        if not re.search(r"\$" + re.escape(name) + r"\b", query["q"]):
            raise OracleError(f"query {query['id']}: query_parameters binds ${name}, which q does not use")
    body["query_parameters"] = {k: norm.resolve(v) if isinstance(v, str) else v for k, v in params.items()}
    return body


CORPUS_ID = re.compile(r"[a-z0-9][a-z0-9-]*")


def load_corpus() -> list[dict]:
    """The corpus queries, with every id checked before it is used as a file name."""
    queries = json.loads(CORPUS_FILE.read_text(encoding="utf-8"))["queries"]
    ids = [q.get("id") for q in queries]
    if bad := [i for i in ids if not isinstance(i, str) or not CORPUS_ID.fullmatch(i)]:
        raise OracleError(f"aql_corpus.json: corpus id must match ^{CORPUS_ID.pattern}$: {bad[:5]!r}")
    if len(ids) != len(set(ids)):
        raise OracleError("aql_corpus.json: duplicate corpus ids")
    return queries


def run_corpus(client: Client, norm: Normalizer, out: Captures) -> None:
    summary = []
    for query in load_corpus():
        resp = client.call("POST", OPENEHR + "/query/aql",
                           body=json.dumps(corpus_request(query, norm)).encode("utf-8"),
                           content_type="application/json")
        volatile = bool(query.get("volatile_now"))
        result = {key: query[key] for key in ("id", "title", "features", "q", "query_parameters", "ordered")
                  if key in query}
        result["status"] = resp.status
        if resp.status == 200:
            body = resp.json()
            meta = dict(body.get("meta", {}))
            if "_created" in meta:
                meta["_created"] = "{{AQL_RESULT_CREATED}}"
            rows = [norm.tree(row, volatile_now=volatile) for row in body.get("rows", [])]
            if not query["ordered"]:
                rows.sort(key=compact)
            result["outcome"] = "result" if rows else "empty"
            result["response"] = {"meta": norm.tree(meta), "columns": norm.tree(body.get("columns")), "rows": rows}
        else:
            result["outcome"] = "refused" if resp.status < 500 else "server_error"
            result["response"] = norm.body(resp)
        out.write(f"aql/results/{query['id']}.json", result,
                  {"stage": "aql", "request": "POST query/aql", "corpus_id": query["id"]})
        summary.append({"id": query["id"], "features": query["features"], "status": resp.status,
                        "outcome": result["outcome"], "rows": len(result["response"]["rows"])
                        if resp.status == 200 else 0})
    by_outcome: dict[str, int] = {}
    for item in summary:
        by_outcome[item["outcome"]] = by_outcome.get(item["outcome"], 0) + 1
    out.write("aql/summary.json", {"stack": "B (AQL corpus)", "queries": len(summary), "outcomes": by_outcome,
                                   "results": summary}, {"stage": "aql", "request": "summary of aql/results"})


# --------------------------------------------------------------------------------------------
# Orchestration.
# --------------------------------------------------------------------------------------------


def validate_capture(root: Path) -> dict[str, bytes]:
    """Return the files of a complete capture tree written by this generator, or raise.

    A tree is valid only when its manifest names this generator, lists at least one file, and the
    directory holds exactly the listed files plus `manifest.json`, each with the recorded sha256.
    This is what makes a tree safe to replace and meaningful to compare.
    """
    if not root.is_dir():
        raise OracleError(f"{root} is not a capture directory")
    manifest_path = root / "manifest.json"
    if not manifest_path.is_file():
        raise OracleError(f"{root} has no manifest.json; not a capture tree")
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise OracleError(f"{manifest_path} is not valid JSON: {exc}") from exc
    if not isinstance(manifest, dict) or manifest.get("generator") != GENERATOR_MARKER:
        raise OracleError(f"{manifest_path} was not written by {GENERATOR_MARKER}")
    entries = manifest.get("files")
    if not isinstance(entries, list) or not entries:
        raise OracleError(f"{manifest_path} lists no captured files")
    on_disk = {p.relative_to(root).as_posix(): p for p in root.rglob("*") if p.is_file()}
    listed = {e.get("path"): e.get("sha256") for e in entries if isinstance(e, dict)}
    expected = set(listed) | {"manifest.json"}
    if len(listed) != len(entries) or set(on_disk) != expected:
        raise OracleError(f"{root} does not match its manifest: missing {sorted(expected - set(on_disk))[:5]}, "
                          f"unlisted {sorted(set(on_disk) - expected)[:5]}")
    files = {rel: path.read_bytes() for rel, path in on_disk.items()}
    if bad := sorted(rel for rel, digest in listed.items() if hashlib.sha256(files[rel]).hexdigest() != digest):
        raise OracleError(f"{root}: sha256 differs from manifest for {bad[:5]}")
    return files


def tree_fingerprint(files: dict[str, bytes]) -> str:
    """Identity of a validated capture tree: every relative path with the sha256 of its bytes."""
    listing = "".join(f"{rel}\0{hashlib.sha256(files[rel]).hexdigest()}\n" for rel in sorted(files))
    return hashlib.sha256(listing.encode("utf-8")).hexdigest()


def _install(staging: Path, out_dir: Path, approved: str | None) -> None:
    """Move a finished staging tree to out_dir, replacing only the tree approved at start.

    `approved` is the `tree_fingerprint` of the capture `--replace` accepted when the run began, or
    None if out_dir was absent or empty then. The destination is re-checked here, immediately before
    it is touched: an absent/empty destination must still be absent/empty, and an approved tree is
    first moved aside and must still have exactly the approved files and bytes, or it is moved back.
    A link in place of out_dir is never followed. On refusal staging is kept for inspection.
    """
    if _is_link(out_dir):
        raise OracleError(f"{out_dir} became a symlink or junction during the run; nothing was replaced")
    occupied = out_dir.exists() and (not out_dir.is_dir() or any(out_dir.iterdir()))
    if approved is None:
        if occupied:
            raise OracleError(f"{out_dir} was absent or empty when the run started and is not now; "
                              f"nothing was replaced (the new capture is in {staging})")
        if out_dir.exists():
            out_dir.rmdir()
        staging.rename(out_dir)
        return
    if not occupied:
        raise OracleError(f"{out_dir} no longer holds the capture approved for --replace; nothing was replaced "
                          f"(the new capture is in {staging})")
    retired = out_dir.with_name(f".{out_dir.name}.retired")
    if retired.exists():
        raise OracleError(f"{retired} exists from an earlier replace; inspect and remove it")
    out_dir.rename(retired)
    try:
        if tree_fingerprint(validate_capture(retired)) != approved:
            raise OracleError(f"{out_dir} changed after it was approved for --replace; nothing was replaced "
                              f"(the new capture is in {staging})")
        staging.rename(out_dir)
    except BaseException:
        retired.rename(out_dir)
        raise
    shutil.rmtree(retired)


def check_output_root(out_dir: Path) -> None:
    """Refuse destinations whose replacement could destroy sources or tooling.

    The output must not be (or contain) the repository, the tool directory or a vendored CNF source,
    and must not lie inside the tool directory or a CNF source.
    """
    sources = [TOOLS, REPO / ".git", *(VENDOR / name for name in CNF_ROOTS)]
    for root in (REPO, *sources):
        if root.is_relative_to(out_dir):
            raise OracleError(f"refusing output directory {out_dir}: it is or contains protected path {root}")
    for root in sources:
        if out_dir.is_relative_to(root):
            raise OracleError(f"refusing output directory {out_dir}: it lies inside protected path {root}")
    if out_dir.exists() and not out_dir.is_dir():
        raise OracleError(f"{out_dir} is not a directory")


def run(out_dir: Path, replace: bool) -> None:
    # Output checks come first: nothing (docker, .env, files) is touched for a refused destination.
    check_output_root(out_dir)
    approved = None
    if out_dir.is_dir() and any(out_dir.iterdir()):
        if not replace:
            raise OracleError(f"{out_dir} is not empty (pass --replace to overwrite a previous capture tree)")
        # --replace applies only to this intact capture tree; _install re-checks it before replacing.
        approved = tree_fingerprint(validate_capture(out_dir))
    staging = out_dir.with_name(f".{out_dir.name}.staging")
    if staging.exists():
        raise OracleError(f"{staging} exists (output of an unfinished run); inspect and remove it")
    load_corpus()  # fail fast: stack B would otherwise reject a bad corpus only after stacks A and C
    env = ensure_env()
    client = Client(env)
    window = RunWindow(dt.datetime.now(dt.timezone.utc))
    files = inventory()
    norm = Normalizer(source_uuids(files), window)
    out = Captures(staging)
    by_source = {f.source: f for f, _ in files}

    out.write("inventory.json", {
        "description": "Every file of vendor/openehr-cnf-templates and vendor/openehr-cnf-compositions with its use "
                       "by this oracle or the reason it is excluded.",
        "files": [
            {"source": f.source, "sha256": f.sha256, "kind": d.kind,
             **({"template_id": d.template_id} if d.template_id else {}),
             **({"case": case_id(f.source)} if "format-capture" in d.uses else {}),
             **({"uses": list(d.uses)} if d.uses else {"excluded": d.excluded})}
            for f, d in files
        ],
    }, {"stage": "inventory"})
    opts = [(f, d) for f, d in files if d.kind == "OPT"]
    fixtures = [(f, d) for f, d in files if "format-capture" in d.uses]

    print("stack A: templates and format captures")
    with owned_stack(client):
        status = client.call("GET", "/rest/status")
        info = status.json()
        info["os_version"] = "{{HOST_OS}}"  # Docker host kernel; not a property of the pinned images
        out.write("server/status.json", info, {"stage": "server", "request": "GET /rest/status"})
        primaries, variants = capture_templates(client, norm.scoped(), out, opts)
        capture_formats(client, norm, out, fixtures)

    print("stack C: variant OPTs as sole template holders")
    with owned_stack(client):
        capture_variants(client, norm.scoped(), out, variants, fixtures)

    print("stack B: AQL corpus")
    with owned_stack(client):
        aql_norm = norm.scoped()
        seed = seed_aql(client, aql_norm, by_source, primaries)
        out.write("aql/seed.json", seed, {"stage": "aql", "request": "seed log"})
        run_corpus(client, aql_norm, out)
    window.end = dt.datetime.now(dt.timezone.utc)
    out.write_manifest({
        "generator": GENERATOR_MARKER,
        "ehrbase": "2.39.0 (see SOURCE.md for image digests and upstream commit)",
        "compose_file_sha256": hashlib.sha256(COMPOSE_FILE.read_bytes()).hexdigest(),
        "aql_corpus_sha256": hashlib.sha256(CORPUS_FILE.read_bytes()).hexdigest(),
        "generator_sha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
    })
    validate_capture(staging)
    _install(staging, out_dir, approved)
    print(f"wrote {len(out.provenance)} files to {out_dir}")


def compare(a: Path, b: Path) -> int:
    left, right = validate_capture(a), validate_capture(b)
    only_left, only_right = sorted(set(left) - set(right)), sorted(set(right) - set(left))
    differing = sorted(k for k in set(left) & set(right) if left[k] != right[k])
    for label, items in (("only in A", only_left), ("only in B", only_right), ("bytes differ", differing)):
        for item in items:
            print(f"{label}: {item}")
    print(f"compared {len(left)} vs {len(right)} files: "
          f"{'IDENTICAL' if not (only_left or only_right or differing) else 'DIFFERENT'}")
    return 0 if not (only_left or only_right or differing) else 1


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    run_cmd = sub.add_parser("run")
    run_cmd.add_argument("--out", type=Path, required=True)
    run_cmd.add_argument("--replace", action="store_true")
    cmp_cmd = sub.add_parser("compare")
    cmp_cmd.add_argument("a", type=Path)
    cmp_cmd.add_argument("b", type=Path)
    sub.add_parser("down")
    args = parser.parse_args(argv)
    try:
        if args.command == "run":
            run(args.out.resolve(), args.replace)
            return 0
        if args.command == "compare":
            return compare(args.a.resolve(), args.b.resolve())
        ensure_env()
        stack_down()
        return 0
    except OracleError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
