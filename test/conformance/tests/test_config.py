"""Runner configuration: loading, CLI overrides, and the server environment derived from it."""

import json
from pathlib import Path

import pytest

from conformance_config import (
    RunnerConfig,
    apply_overrides,
    build_server_environment,
    load_config,
    parse_compat_overrides,
)
from errors import ConformanceError


def config_document(**overrides) -> dict:
    document = {
        "schemaVersion": "1.0",
        "cnfRepository": "https://github.com/openEHR/specifications-CNF",
        "cnfCommit": "239dfb4ed2c634ca713aee95df074604a6f5ab56",
        "profile": "CORE",
        "vendorRoot": "vendor/openehr-cnf-robot",
        "overlays": ["vendor/openehr-cnf-templates", "vendor/openehr-cnf-compositions"],
        "suites": [
            {"id": "I_DEFINITION_ADL14", "title": "Definition (ADL 1.4 templates)"},
            {"id": "I_EHR_SERVICE", "title": "EHR"},
        ],
        "layoutShim": {"allowedSuites": ["I_DEFINITION_ADL14"]},
        "webProject": "src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj",
        "port": 8090,
        "systemId": "ignixa-openehr-cnf",
        "storage": "InMemory",
        "compatibility": {},
        "basePathTemplate": "/tenant/{tenantId}/openehr/v1",
        "namedExceptions": "test/conformance/named-exceptions.json",
        "readyTimeoutSeconds": 120,
        "report": {"json": "docs/conformance-report.json", "markdown": "docs/conformance-report.md"},
    }
    document.update(overrides)
    return document


def write(tmp_path: Path, document: dict) -> Path:
    path = tmp_path / "conformance.json"
    path.write_text(json.dumps(document), encoding="utf-8")
    return path


def load(tmp_path: Path, **overrides) -> RunnerConfig:
    return load_config(write(tmp_path, config_document(**overrides)))


def test_given_numeric_overlay_entry_when_loaded_then_error_names_the_key(tmp_path):
    with pytest.raises(ConformanceError, match="overlays"):
        load(tmp_path, overlays=["vendor/a", 5])


def test_given_numeric_allowed_suite_when_loaded_then_error_names_the_key(tmp_path):
    with pytest.raises(ConformanceError, match="allowedSuites"):
        load(tmp_path, layoutShim={"allowedSuites": [7]})


@pytest.mark.parametrize(
    ("key", "value"),
    [
        ("port", "8090"),
        ("port", True),
        ("readyTimeoutSeconds", "120"),
        ("systemId", 5),
        ("storage", ["InMemory"]),
        ("suites", {"id": "x"}),
        ("suites", [{"id": 1, "title": "t"}]),
        ("suites", ["I_EHR_SERVICE"]),
        ("layoutShim", ["I_EHR_SERVICE"]),
        ("compatibility", {"Api:X": 1}),
        ("report", {"json": 1, "markdown": "m"}),
        ("overlays", "vendor/a"),
    ],
)
def test_given_a_value_of_the_wrong_type_when_loaded_then_error_names_the_key(tmp_path, key, value):
    with pytest.raises(ConformanceError, match=key.split(".")[0]):
        load(tmp_path, **{key: value})


def test_given_non_object_top_level_when_loaded_then_error(tmp_path):
    path = tmp_path / "conformance.json"
    path.write_text("[1, 2]", encoding="utf-8")

    with pytest.raises(ConformanceError, match="schemaVersion"):
        load_config(path)


def test_given_valid_config_when_loaded_then_overlays_are_a_tuple_of_strings(tmp_path):
    assert load(tmp_path).overlays == ("vendor/openehr-cnf-templates", "vendor/openehr-cnf-compositions")
    config = load(tmp_path)

    assert config.port == 8090
    assert [s.id for s in config.suites] == ["I_DEFINITION_ADL14", "I_EHR_SERVICE"]
    assert config.layout_shim_allowed_suites == frozenset({"I_DEFINITION_ADL14"})
    assert config.report_json == "docs/conformance-report.json"
    assert config.compatibility == {}


def test_given_missing_key_when_loaded_then_error_names_the_key(tmp_path):
    document = config_document()
    del document["port"]

    with pytest.raises(ConformanceError, match="port"):
        load_config(write(tmp_path, document))


def test_given_unknown_storage_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="storage"):
        load(tmp_path, storage="Postgres")


def test_given_bad_commit_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="cnfCommit"):
        load(tmp_path, cnfCommit="main")


def test_given_duplicate_suite_ids_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="Duplicate suite"):
        load(tmp_path, suites=[{"id": "A", "title": "a"}, {"id": "A", "title": "b"}])


def test_given_shim_allowing_unknown_suite_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="layoutShim"):
        load(tmp_path, layoutShim={"allowedSuites": ["NOT_A_SUITE"]})


@pytest.mark.parametrize("allowed", [["I_EHR_SERVICE"], ["I_DEFINITION_ADL14", "I_EHR_SERVICE"]])
def test_given_shim_allowing_a_configured_suite_beyond_the_ra4_ceiling_when_loaded_then_error(tmp_path, allowed):
    with pytest.raises(ConformanceError, match="I_DEFINITION_ADL14"):
        load(tmp_path, layoutShim={"allowedSuites": allowed})


@pytest.mark.parametrize("allowed", [["I_DEFINITION_ADL14"], []])
def test_given_shim_allowing_a_subset_of_the_ra4_ceiling_when_loaded_then_it_is_accepted(tmp_path, allowed):
    assert load(tmp_path, layoutShim={"allowedSuites": allowed}).layout_shim_allowed_suites == frozenset(allowed)


def test_given_a_configuration_beyond_the_ra4_ceiling_when_the_runner_starts_then_exit_two_before_anything_runs(
    tmp_path, monkeypatch, capsys
):
    import run_cnf

    path = write(tmp_path, config_document(layoutShim={"allowedSuites": ["I_EHR_SERVICE"]}))
    monkeypatch.setattr(run_cnf, "ensure_environment", lambda: None)
    monkeypatch.setattr("runner._run", lambda *_: pytest.fail("nothing may run"))

    assert run_cnf.main(["--config", str(path), "--no-build"]) == 2
    assert "I_DEFINITION_ADL14" in capsys.readouterr().err


def test_given_tenant_zero_base_path_template_missing_placeholder_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="basePathTemplate"):
        load(tmp_path, basePathTemplate="/openehr/v1")


def test_given_compat_overrides_when_parsed_then_keys_and_values_are_split_on_first_equals():
    parsed = parse_compat_overrides(["Api:Compatibility:EmbedEhrStatusInEhr=true", "Api:Compatibility:X=a=b"])

    assert parsed == {"Api:Compatibility:EmbedEhrStatusInEhr": "true", "Api:Compatibility:X": "a=b"}


def test_given_compat_override_without_equals_when_parsed_then_error():
    with pytest.raises(ConformanceError, match="Key=Value"):
        parse_compat_overrides(["nonsense"])


def test_given_cli_overrides_when_applied_then_they_win_and_compat_is_merged(tmp_path):
    base = load(tmp_path, compatibility={"Api:Compatibility:A": "1", "Api:Compatibility:B": "2"})

    result = apply_overrides(base, port=9100, storage="SqlServer", compatibility={"Api:Compatibility:B": "3"})

    assert result.port == 9100
    assert result.storage == "SqlServer"
    assert result.compatibility == {"Api:Compatibility:A": "1", "Api:Compatibility:B": "3"}


def test_given_runner_owned_setting_as_compat_when_applied_then_error(tmp_path):
    base = load(tmp_path)

    with pytest.raises(ConformanceError, match="Tenancy:Mode"):
        apply_overrides(base, compatibility={"Tenancy:Mode": "SingleTenant"})


def test_given_connection_string_as_compat_when_applied_then_error(tmp_path):
    base = load(tmp_path)

    with pytest.raises(ConformanceError, match="ConnectionString"):
        apply_overrides(base, compatibility={"Storage:SqlServer:ConnectionString": "x"})


@pytest.mark.parametrize(
    "key",
    [
        "storage:sqlserver:connectionstring",  # runner-owned and secret, in lower case
        "STORAGE__X",  # double underscore is the environment separator, not a key separator
        "Api__Compatibility__X",
        "Api.Compatibility.X",
        "Api/Compatibility/X",
        "tenancy:mode",
        "AUTHENTICATION:Mode",
        "kestrel:endpoints",
        "Urls",
        "urls:x",
        "application:defaultsystemid",
        "Application:TenantSystemIds:2",
        "openehr:Api:X",
        "Api:Compat ibility",
        "",
    ],
)
def test_given_unsafe_compat_key_when_applied_then_error(tmp_path, key):
    with pytest.raises(ConformanceError):
        apply_overrides(load(tmp_path), compatibility={key: "x"})


def test_given_keys_differing_only_in_case_when_applied_then_error(tmp_path):
    base = load(tmp_path, compatibility={"Api:Compatibility:X": "1"})

    with pytest.raises(ConformanceError, match="case"):
        apply_overrides(base, compatibility={"api:compatibility:x": "2"})


def test_given_safe_compat_key_when_applied_then_it_is_accepted(tmp_path):
    result = apply_overrides(load(tmp_path), compatibility={"Api:Compatibility:EmbedEhrStatusInEhr": "true"})

    assert result.compatibility == {"Api:Compatibility:EmbedEhrStatusInEhr": "true"}


def test_given_default_config_when_environment_built_then_aql_is_explicitly_disabled(tmp_path):
    config = load(tmp_path)

    env = build_server_environment(config, tenant_ids=[1], sqlserver_connection=None)

    assert config.aql_enabled is False
    assert env["OpenEhr__Api__Aql__Enabled"] == "false"


def test_given_aql_override_when_environment_built_then_the_aql_endpoints_are_enabled(tmp_path):
    config = apply_overrides(load(tmp_path), aql_enabled=True)

    env = build_server_environment(config, tenant_ids=[1], sqlserver_connection=None)

    assert config.aql_enabled is True
    assert env["OpenEhr__Api__Aql__Enabled"] == "true"


def test_given_aql_enabled_in_the_configuration_file_when_loaded_then_the_environment_enables_aql(tmp_path):
    config = load(tmp_path, aqlEnabled=True)

    env = build_server_environment(config, tenant_ids=[1], sqlserver_connection=None)

    assert config.aql_enabled is True
    assert env["OpenEhr__Api__Aql__Enabled"] == "true"


def test_given_a_non_boolean_aql_enabled_when_loaded_then_error_names_the_key(tmp_path):
    with pytest.raises(ConformanceError, match="aqlEnabled"):
        load(tmp_path, aqlEnabled="false")


@pytest.mark.parametrize(
    "key",
    ["Api:Aql:Enabled", "api:aql:enabled", "API:AQL:ENABLED", "Api:Aql", "Api:Aql:MaxQueryLength"],
)
def test_given_an_aql_setting_as_compat_when_applied_then_error_because_only_enable_aql_controls_it(tmp_path, key):
    # `--compat Api:Aql:Enabled=false --enable-aql` would make the report say AQL was on while the server had it off.
    with pytest.raises(ConformanceError, match="enable-aql"):
        apply_overrides(load(tmp_path), compatibility={key: "false"}, aql_enabled=True)


def test_given_an_aql_setting_in_the_configuration_file_compatibility_when_loaded_then_error(tmp_path):
    with pytest.raises(ConformanceError, match="enable-aql"):
        load(tmp_path, compatibility={"Api:Aql:Enabled": "true"})


def test_given_a_key_that_only_starts_with_the_aql_letters_when_applied_then_it_is_not_protected(tmp_path):
    result = apply_overrides(load(tmp_path), compatibility={"Api:AqlCompat:X": "1"})

    assert result.compatibility == {"Api:AqlCompat:X": "1"}


def test_given_the_shipped_configuration_when_loaded_then_it_embeds_ehr_status_and_pins_duplicate_template_rejection():
    shipped = load_config(Path(__file__).resolve().parent.parent / "conformance.json")

    assert shipped.compatibility == {
        "Api:Compatibility:EmbedEhrStatusInEhr": "true",
        "Application:TemplateUpload:Reupload": "Reject",
    }
    env = build_server_environment(shipped, tenant_ids=[1], sqlserver_connection=None)
    assert env["OpenEhr__Api__Compatibility__EmbedEhrStatusInEhr"] == "true"


def test_given_in_memory_config_when_environment_built_then_runner_owned_settings_are_set(tmp_path):
    config = load(tmp_path, compatibility={"Api:Compatibility:EmbedEhrStatusInEhr": "true"})

    env = build_server_environment(config, tenant_ids=[1, 2, 3], sqlserver_connection=None)

    assert env["ASPNETCORE_ENVIRONMENT"] == "Development"
    assert env["ASPNETCORE_URLS"] == "http://127.0.0.1:8090"
    assert env["OpenEhr__Authentication__Mode"] == "LocalDemo"
    assert env["OpenEhr__Tenancy__Mode"] == "MultiTenant"
    assert [env[f"OpenEhr__Tenancy__Tenants__{i}__TenantId"] for i in range(3)] == ["1", "2", "3"]
    assert "OpenEhr__Tenancy__Tenants__3__TenantId" not in env
    assert env["OpenEhr__Application__DefaultSystemId"] == "ignixa-openehr-cnf"
    assert env["OpenEhr__Storage__Provider"] == "InMemory"
    assert env["OpenEhr__Api__Compatibility__EmbedEhrStatusInEhr"] == "true"
    assert not any("SqlServer" in key for key in env)


def test_given_sqlserver_when_environment_built_then_connection_string_and_schema_flag_are_set(tmp_path):
    config = apply_overrides(load(tmp_path), storage="SqlServer")

    env = build_server_environment(config, tenant_ids=[1], sqlserver_connection="Server=(localdb)\\x;Database=d")

    assert env["OpenEhr__Storage__Provider"] == "SqlServer"
    assert env["OpenEhr__Storage__SqlServer__ConnectionString"] == "Server=(localdb)\\x;Database=d"
    assert env["OpenEhr__Storage__SqlServer__ApplySchemaOnStartup"] == "true"


def test_given_sqlserver_without_connection_string_when_environment_built_then_error(tmp_path):
    config = apply_overrides(load(tmp_path), storage="SqlServer")

    with pytest.raises(ConformanceError, match="SqlServer"):
        build_server_environment(config, tenant_ids=[1], sqlserver_connection=None)


def test_given_non_consecutive_start_when_environment_built_then_tenants_use_the_given_ids(tmp_path):
    config = load(tmp_path)

    env = build_server_environment(config, tenant_ids=[5001, 5002], sqlserver_connection=None)

    assert env["OpenEhr__Tenancy__Tenants__0__TenantId"] == "5001"
    assert env["OpenEhr__Tenancy__Tenants__1__TenantId"] == "5002"
