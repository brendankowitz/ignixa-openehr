"""The server process environment: only what the runner sets plus a minimal allow-list, matched case-insensitively."""

from server import ALLOWED_INHERITED_VARIABLES, is_port_in_use, server_process_environment


def test_given_ambient_openehr_settings_in_any_case_when_environment_built_then_they_are_dropped():
    inherited = {
        "OpenEhr__Storage__Provider": "SqlServer",
        "OPENEHR__TENANCY__MODE": "SingleTenant",
        "openehr__api__x": "1",
        "PATH": "C:\\bin",
    }

    env = server_process_environment({"OpenEhr__Storage__Provider": "InMemory"}, inherited)

    assert env == {"PATH": "C:\\bin", "OpenEhr__Storage__Provider": "InMemory"}


def test_given_ambient_aspnetcore_and_dotnet_settings_in_any_case_when_environment_built_then_they_are_dropped():
    inherited = {
        "ASPNETCORE_ENVIRONMENT": "Production",
        "aspnetcore_urls": "http://0.0.0.0:80",
        "DOTNET_ENVIRONMENT": "Production",
        "dotnet_gcServer": "1",
        "DOTNET_STARTUP_HOOKS": "x.dll",
    }

    assert server_process_environment({}, inherited) == {}


def test_given_allow_listed_variables_in_windows_casing_when_environment_built_then_they_are_kept():
    inherited = {"Path": "C:\\bin", "SystemRoot": "C:\\Windows", "temp": "C:\\t", "DOTNET_ROOT": "C:\\dotnet"}

    assert server_process_environment({}, inherited) == inherited


def test_given_unrelated_variables_when_environment_built_then_they_are_not_inherited():
    inherited = {"AZURE_CLIENT_SECRET": "s", "IGNIXA_OPENEHR_CNF_SQLSERVER": "cs", "APPDATA": "x", "PATH": "p"}

    assert server_process_environment({}, inherited) == {"PATH": "p"}


def test_given_runner_settings_when_environment_built_then_they_are_added_with_their_own_casing():
    env = server_process_environment({"ASPNETCORE_URLS": "http://127.0.0.1:8090"}, {"aspnetcore_urls": "x"})

    assert env == {"ASPNETCORE_URLS": "http://127.0.0.1:8090"}


def test_given_the_allow_list_when_inspected_then_it_holds_only_names_needed_to_run_dotnet():
    assert {"PATH", "SYSTEMROOT", "TEMP", "TMP", "DOTNET_ROOT"} <= ALLOWED_INHERITED_VARIABLES
    assert not any(name.startswith(("OPENEHR", "ASPNETCORE")) for name in ALLOWED_INHERITED_VARIABLES)


def test_given_a_free_port_when_probed_then_it_is_not_in_use():
    import socket

    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]

    assert is_port_in_use(port) is False
