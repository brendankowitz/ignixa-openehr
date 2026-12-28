"""Runner configuration (conformance.json), CLI overrides, and the environment the server under test is started with."""

import json
import re
from dataclasses import dataclass, replace
from pathlib import Path

from errors import ConformanceError
from layout_shim import check_allowed_suites

SCHEMA_VERSION = "1.0"
STORAGE_PROVIDERS = ("InMemory", "SqlServer")
TENANT_PLACEHOLDER = "{tenantId}"
_COMMIT = re.compile(r"^[0-9a-f]{40}$")
# Settings the runner owns, in lower case: a compatibility key must not reach them (first segment, or prefix).
_RUNNER_OWNED_ROOTS = frozenset({"storage", "authentication", "tenancy", "kestrel", "urls"})
_RUNNER_OWNED_PREFIXES = ("application:defaultsystemid", "application:tenantsystemids")
# AQL is controlled only by --enable-aql / aqlEnabled, so the report's server.aqlEnabled is what the server ran with.
_AQL_SECTION = "api:aql"
_COMPAT_KEY = re.compile(r"^[A-Za-z][A-Za-z0-9_]*(:[A-Za-z0-9_]+)*$")


@dataclass(frozen=True)
class SuiteConfig:
    id: str
    title: str


@dataclass(frozen=True)
class RunnerConfig:
    cnf_repository: str
    cnf_commit: str
    profile: str
    vendor_root: str
    overlays: tuple[str, ...]
    suites: tuple[SuiteConfig, ...]
    layout_shim_allowed_suites: frozenset[str]
    web_project: str
    port: int
    system_id: str
    storage: str
    compatibility: dict[str, str]
    base_path_template: str
    named_exceptions: str
    ready_timeout_seconds: int
    report_json: str
    report_markdown: str
    aql_enabled: bool = False
    supplementary: bool = False


def load_config(path: Path) -> RunnerConfig:
    try:
        document = json.loads(path.read_text(encoding="utf-8"))
    except OSError as error:
        raise ConformanceError(f"Cannot read configuration {path}: {error}") from error
    except json.JSONDecodeError as error:
        raise ConformanceError(f"{path} is not valid JSON: {error}") from error
    if not isinstance(document, dict) or document.get("schemaVersion") != SCHEMA_VERSION:
        raise ConformanceError(f"{path}: an object with schemaVersion {SCHEMA_VERSION!r} is required.")

    suites = _suite_configs(document)
    _check_suites(suites)
    shim_allowed = frozenset(_string_list(_object(document, "layoutShim"), "allowedSuites", "layoutShim.allowedSuites"))
    unknown = shim_allowed - {suite.id for suite in suites}
    if unknown:
        raise ConformanceError(f"layoutShim.allowedSuites names unknown suites: {sorted(unknown)}.")
    check_allowed_suites(shim_allowed)
    report = _object(document, "report")
    config = RunnerConfig(
        cnf_repository=_text(document, "cnfRepository"),
        cnf_commit=_text(document, "cnfCommit"),
        profile=_text(document, "profile"),
        vendor_root=_text(document, "vendorRoot"),
        overlays=tuple(_string_list(document, "overlays")),
        suites=suites,
        layout_shim_allowed_suites=shim_allowed,
        web_project=_text(document, "webProject"),
        port=_integer(document, "port"),
        system_id=_text(document, "systemId"),
        storage=_text(document, "storage"),
        compatibility=_string_map(_object(document, "compatibility"), "compatibility"),
        base_path_template=_text(document, "basePathTemplate"),
        named_exceptions=_text(document, "namedExceptions"),
        ready_timeout_seconds=_integer(document, "readyTimeoutSeconds"),
        report_json=_text(report, "json", "report.json"),
        report_markdown=_text(report, "markdown", "report.markdown"),
        aql_enabled=_optional_boolean(document, "aqlEnabled", default=False),
        supplementary=_optional_boolean(document, "supplementary", default=False),
    )
    _validate(config)
    return config


def parse_compat_overrides(items: list[str]) -> dict[str, str]:
    """Parse repeated `--compat Key=Value` options; the key is a configuration path under `OpenEhr:`."""
    parsed: dict[str, str] = {}
    for item in items:
        key, separator, value = item.partition("=")
        if not separator or not key.strip():
            raise ConformanceError(f"--compat expects Key=Value, got {item!r}.")
        parsed[key.strip()] = value
    return parsed


def apply_overrides(
    config: RunnerConfig,
    port: int | None = None,
    storage: str | None = None,
    compatibility: dict[str, str] | None = None,
    aql_enabled: bool | None = None,
) -> RunnerConfig:
    """Return the config with CLI overrides applied; compatibility overrides are merged over the file's."""
    merged = {**config.compatibility, **(compatibility or {})}
    result = replace(
        config,
        port=config.port if port is None else port,
        storage=config.storage if storage is None else storage,
        compatibility=merged,
        aql_enabled=config.aql_enabled if aql_enabled is None else aql_enabled,
    )
    _validate(result)
    return result


def compatibility_env_name(key: str) -> str:
    return "OpenEhr__" + key.replace(":", "__")


def build_server_environment(
    config: RunnerConfig, tenant_ids: list[int], sqlserver_connection: str | None
) -> dict[str, str]:
    """Environment variables to add for the server process. Nothing is written to a file."""
    env = {
        "ASPNETCORE_ENVIRONMENT": "Development",  # LocalDemo authentication is allowed only in Development.
        "ASPNETCORE_URLS": f"http://127.0.0.1:{config.port}",
        "OpenEhr__Authentication__Mode": "LocalDemo",
        "OpenEhr__Tenancy__Mode": "MultiTenant",
        "OpenEhr__Application__DefaultSystemId": config.system_id,
        "OpenEhr__Storage__Provider": config.storage,
    }
    for index, tenant_id in enumerate(tenant_ids):
        env[f"OpenEhr__Tenancy__Tenants__{index}__TenantId"] = str(tenant_id)
    # Always explicit, so appsettings cannot make the server differ from the report's server.aqlEnabled.
    env["OpenEhr__Api__Aql__Enabled"] = "true" if config.aql_enabled else "false"
    if config.storage == "SqlServer":
        if not sqlserver_connection:
            raise ConformanceError("Storage SqlServer needs a connection string in the environment variable named by --sqlserver-env.")
        env["OpenEhr__Storage__SqlServer__ConnectionString"] = sqlserver_connection
        env["OpenEhr__Storage__SqlServer__ApplySchemaOnStartup"] = "true"
    for key, value in config.compatibility.items():
        env[compatibility_env_name(key)] = value
    return env


def _validate(config: RunnerConfig) -> None:
    if config.storage not in STORAGE_PROVIDERS:
        raise ConformanceError(f"storage must be one of {STORAGE_PROVIDERS}, got {config.storage!r}.")
    if not _COMMIT.match(config.cnf_commit):
        raise ConformanceError("cnfCommit must be a 40-character lowercase hex commit id.")
    if TENANT_PLACEHOLDER not in config.base_path_template:
        raise ConformanceError(f"basePathTemplate must contain {TENANT_PLACEHOLDER}.")
    if not 1 <= config.port <= 65535:
        raise ConformanceError(f"port out of range: {config.port}.")
    for key in config.compatibility:
        _validate_compat_key(key)
    lowered = [key.lower() for key in config.compatibility]
    if len(set(lowered)) != len(lowered):
        raise ConformanceError("Compatibility keys that differ only in case name the same setting; use one spelling.")


def _validate_compat_key(key: str) -> None:
    """Keys are `:`-separated configuration paths under OpenEhr:. They are compared case-insensitively, as the
    configuration system does, so a differently cased spelling cannot reach a setting the runner owns."""
    if not _COMPAT_KEY.match(key) or "__" in key:
        raise ConformanceError(
            f"Compatibility key {key!r} must be ':'-separated names of letters, digits and single underscores."
        )
    lowered = key.lower()
    if lowered.startswith("openehr:"):
        raise ConformanceError(f"Compatibility key {key!r} is relative to OpenEhr: and must not repeat it.")
    if "connectionstring" in lowered:
        raise ConformanceError(f"Compatibility key {key!r}: secrets are never taken from configuration or the command line.")
    if lowered.split(":", 1)[0] in _RUNNER_OWNED_ROOTS or lowered.startswith(_RUNNER_OWNED_PREFIXES):
        raise ConformanceError(f"Compatibility key {key!r} would override a setting the runner owns.")
    if lowered == _AQL_SECTION or lowered.startswith(_AQL_SECTION + ":"):
        raise ConformanceError(
            f"Compatibility key {key!r}: AQL is controlled only by --enable-aql (or aqlEnabled in the configuration)."
        )



def _check_suites(suites: tuple[SuiteConfig, ...]) -> None:
    ids = [suite.id for suite in suites]
    if not ids:
        raise ConformanceError("At least one suite is required.")
    if len(set(ids)) != len(ids):
        raise ConformanceError("Duplicate suite ids in configuration.")


def _object(source: dict, key: str) -> dict:
    value = source.get(key)
    if not isinstance(value, dict):
        raise ConformanceError(f"Configuration key {key!r} must be an object.")
    return value


def _list(source: dict, key: str) -> list:
    value = source.get(key)
    if not isinstance(value, list):
        raise ConformanceError(f"Configuration key {key!r} must be a list.")
    return value


def _text(source: dict, key: str, label: str | None = None) -> str:
    value = source.get(key) if isinstance(source, dict) else None
    if not isinstance(value, str) or not value.strip():
        raise ConformanceError(f"Configuration key {label or key!r} must be a non-empty string.")
    return value


def _string_list(source: dict, key: str, label: str | None = None) -> list[str]:
    values = _list(source, key)
    if not all(isinstance(value, str) and value.strip() for value in values):
        raise ConformanceError(f"Configuration key {label or key!r} must be a list of non-empty strings.")
    return values


def _suite_configs(document: dict) -> tuple[SuiteConfig, ...]:
    entries = _list(document, "suites")
    if not all(isinstance(entry, dict) for entry in entries):
        raise ConformanceError("Configuration key 'suites' must be a list of objects with 'id' and 'title'.")
    return tuple(SuiteConfig(_text(e, "id", "suites[].id"), _text(e, "title", "suites[].title")) for e in entries)


def _integer(source: dict, key: str) -> int:
    value = source.get(key)
    if not isinstance(value, int) or isinstance(value, bool):
        raise ConformanceError(f"Configuration key {key!r} must be an integer.")
    return value


def _optional_boolean(source: dict, key: str, default: bool) -> bool:
    value = source.get(key, default)
    if not isinstance(value, bool):
        raise ConformanceError(f"Configuration key {key!r} must be true or false.")
    return value


def _string_map(source: dict, name: str) -> dict[str, str]:
    if not all(isinstance(k, str) and isinstance(v, str) for k, v in source.items()):
        raise ConformanceError(f"Configuration '{name}' must map strings to strings.")
    return dict(source)
