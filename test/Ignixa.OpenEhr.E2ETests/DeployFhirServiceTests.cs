// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The Ignixa FHIR service of <c>deploy/compose.yaml</c> and its wiring to the openEHR server's FHIR integration and
/// sync job. These read the committed files and need no stack, so they are not E2E tests and run in CI. Each check reads
/// one service block, without comments (<see cref="ComposeCredentialHandoff.ServiceLines"/>).
/// </summary>
public sealed partial class DeployFhirServiceTests
{
    private const string NetService = "net";
    private const string FhirService = "fhir";
    private const string OpenEhrService = "openehr";
    private const string NameRule = "name_re='^[A-Za-z][A-Za-z0-9_]{0,63}$$'";

    [GeneratedRegex(@"^\s*image:\s*ghcr\.io/brendankowitz/ignixa-fhir@sha256:[0-9a-f]{64}\s*$")]
    private static partial Regex DigestPinnedFhirImage();

    [GeneratedRegex(@"^\s*ASPNETCORE_URLS:\s*""?http://\+:(?<port>[0-9]+)""?\s*$")]
    private static partial Regex FhirListenUrl();

    [Fact]
    public void GivenCompose_WhenReadFhirServiceImage_ThenItIsTheIgnixaFhirImagePinnedByDigest()
    {
        IReadOnlyList<string> fhir = Service(FhirService);

        fhir.Where(line => line.TrimStart().StartsWith("image:", StringComparison.Ordinal))
            .ShouldHaveSingleItem()
            .ShouldMatch(DigestPinnedFhirImage().ToString(), "a tag can move under the stack; pin the digest");
    }

    [Fact]
    public void GivenCompose_WhenReadOpenEhrVolumes_ThenEveryMountIsAReadOnlyBindOfAVendoredFileUnderTheBootstrapPath()
    {
        IReadOnlyList<string> openEhr = Service(OpenEhrService);
        string bootstrapPath = Value(openEhr, "OpenEhr__FhirIntegration__BootstrapPath");
        IReadOnlyList<IReadOnlyDictionary<string, string>> mounts = Entries(openEhr, "volumes");

        mounts.ShouldNotBeEmpty();
        foreach (IReadOnlyDictionary<string, string> mount in mounts)
        {
            mount.GetValueOrDefault("type").ShouldBe("bind");
            mount.GetValueOrDefault("read_only").ShouldBe("true", "the bootstrap tree is operator configuration the server must not write");
            string source = mount.GetValueOrDefault("source").ShouldNotBeNull();
            source.ShouldStartWith("../vendor/", customMessage: "vendored files are mounted from vendor/, never copied");
            Path.Exists(RepoFile(["deploy", .. source.Split('/')])).ShouldBeTrue($"the mounted source {source} does not exist");
            mount.GetValueOrDefault("target").ShouldNotBeNull().ShouldStartWith(bootstrapPath + "/");
        }

        mounts.Select(mount => mount["target"]).ShouldBe(
            [bootstrapPath + "/1/templates/Blood Pressure.opt", bootstrapPath + "/1/mappings"],
            ignoreOrder: true);
    }

    [Fact]
    public void GivenCompose_WhenReadNetwork_ThenFhirAndOpenEhrShareTheNetNamespaceWhichPublishesBothPortsOnLoopback()
    {
        IReadOnlyList<string> net = Service(NetService);
        IReadOnlyList<string> fhir = Service(FhirService);
        IReadOnlyList<string> openEhr = Service(OpenEhrService);
        string port = fhir.Select(line => FhirListenUrl().Match(line)).Where(match => match.Success).ShouldHaveSingleItem().Groups["port"].Value;

        foreach ((string name, IReadOnlyList<string> block) in new[] { (FhirService, fhir), (OpenEhrService, openEhr) })
        {
            Value(block, "network_mode").ShouldBe("service:" + NetService, $"{name} must join the long-lived namespace, so restarting the other server leaves it reachable");
            block.ShouldNotContain(line => line.TrimStart().StartsWith("ports:", StringComparison.Ordinal), $"{name} is in another service's namespace, so it publishes no ports");
        }

        net.ShouldNotContain(line => line.TrimStart().StartsWith("network_mode:", StringComparison.Ordinal), "net joins the default network, where sqlserver resolves");
        Section(net, "ports").Select(line => line.Trim()).ShouldBe(
            ["- \"127.0.0.1:${OPENEHR_HTTP_PORT:-18080}:8080\"", $"- \"127.0.0.1:${{FHIR_HTTP_PORT:-18081}}:{port}\""],
            ignoreOrder: true);
        port.ShouldNotBe("8080", "openehr listens on 8080 in the shared namespace");
        Value(openEhr, "OpenEhr__FhirIntegration__Tenants__0__SourceBaseUrl").ShouldBe($"http://localhost:{port}/tenant/1");
        fhir.ShouldContain(line => line.TrimStart().StartsWith("test:", StringComparison.Ordinal) && line.Contains($"/dev/tcp/127.0.0.1/{port}", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenCompose_WhenReadNetService_ThenItReusesTheSqlServerImageAndOnlyHoldsTheNamespaceUntilTerm()
    {
        IReadOnlyList<string> net = Service(NetService);

        Value(net, "image").ShouldBe(Value(Service("sqlserver"), "image"), "reuse an image the stack already pulls");
        Value(net, "entrypoint").ShouldBe("""["/bin/bash", "-c", "trap 'exit 0' TERM; sleep infinity & wait"]""", "it must exit at once on `down`/`stop`");
        net.ShouldNotContain(line => line.TrimStart().StartsWith("command:", StringComparison.Ordinal));
        net.ShouldNotContain(line => line.TrimStart().StartsWith("depends_on:", StringComparison.Ordinal), "the namespace holder starts first and depends on nothing");
        Value(net, "restart").ShouldBe("unless-stopped");
    }

    // After net restarts, its new namespace is empty while fhir and openehr, stranded in the old one, still pass their
    // own loopback probes. Only a probe run in net's namespace sees that, so net's healthcheck probes both servers there
    // (and that sqlserver resolves), and `up --wait` cannot report an unreachable stack healthy.
    [Fact]
    public void GivenCompose_WhenReadNetHealthcheck_ThenItProbesBothServersAndSqlServerFromTheSharedNamespace()
    {
        IReadOnlyList<string> net = Service(NetService);
        IReadOnlyList<string> fhir = Service(FhirService);
        string fhirPort = fhir.Select(line => FhirListenUrl().Match(line)).Where(match => match.Success).ShouldHaveSingleItem().Groups["port"].Value;
        string[] healthcheck = [.. Section(net, "healthcheck")];

        Value(healthcheck, "test").ShouldBe(
            "[\"CMD\", \"bash\", \"-c\", \"probe() { exec 3<>/dev/tcp/127.0.0.1/$$1 && printf 'GET %s HTTP/1.0\\\\r\\\\nHost: localhost\\\\r\\\\n\\\\r\\\\n' \\\"$$2\\\" >&3 && read -r status <&3 && [[ $$status == *' 200 '* ]]; }; "
            + $"probe 8080 /health/live && probe {fhirPort} /tenant/1/metadata && getent hosts sqlserver >/dev/null\"]");
        Value(healthcheck, "interval").ShouldBe("10s");
        Value(healthcheck, "timeout").ShouldBe("5s");
        Value(healthcheck, "retries").ShouldBe("3");
        Value(healthcheck, "start_period").ShouldBe("180s");
        healthcheck.ShouldNotContain(
            line => line.TrimStart().StartsWith("start_interval:", StringComparison.Ordinal),
            "start_interval needs Docker Engine 25 or later, and the stack must start on older engines");
        Seconds(Value(healthcheck, "start_period")).ShouldBeGreaterThanOrEqualTo(
            Seconds(Value([.. Section(fhir, "healthcheck")], "start_period")) + Seconds(Value([.. Section(Service(OpenEhrService), "healthcheck")], "start_period")),
            "net turns healthy only once both servers are up, which comes after both servers' start periods");
        foreach (string service in new[] { FhirService, OpenEhrService })
        {
            DependsOn(Service(service))[NetService].ShouldBe("service_started", $"{service} waiting for net to be healthy would be circular");
        }
    }

    [Fact]
    public void GivenCompose_WhenReadStartupOrder_ThenFhirWaitsForDbInitAndOpenEhrWaitsForAHealthyFhirBothInTheNetNamespace()
    {
        DependsOn(Service(FhirService)).ShouldBe(new Dictionary<string, string> { ["db-init"] = "service_completed_successfully", [NetService] = "service_started" });
        DependsOn(Service(OpenEhrService)).ShouldBe(new Dictionary<string, string> { [FhirService] = "service_healthy", [NetService] = "service_started" });
    }

    [Fact]
    public void GivenCompose_WhenReadFhirService_ThenThePasswordReachesItOnlyThroughItsConnectionStringEnvironmentValue()
    {
        Service(FhirService).Where(line => line.Contains("MSSQL_SA_PASSWORD", StringComparison.Ordinal))
            .ShouldHaveSingleItem()
            .TrimStart().ShouldStartWith("Tenants__Configurations__1__Storage__ConnectionString:");
    }

    // The script's behaviour is tested by running it (DeployConfigCheckScriptTests); this structural check also holds
    // where there is no bash. Each refusal must be the whole `if <condition>; then echo ... >&2; exit 1; fi`, with the
    // condition exactly as written here, so an inverted, dropped or weakened condition fails.
    [Theory]
    [InlineData("if ! [[ \"$$OPENEHR_SQL_DATABASE\" =~ $$name_re ]]; then")]
    [InlineData("if ! [[ \"$$IGNIXA_FHIR_SQL_DATABASE\" =~ $$name_re ]]; then")]
    [InlineData("if [ \"$${OPENEHR_SQL_DATABASE,,}\" = \"$${IGNIXA_FHIR_SQL_DATABASE,,}\" ]; then")]
    public void GivenCompose_WhenReadConfigCheck_ThenEachDatabaseNameRuleRefusesWithoutEchoingTheValue(string condition)
    {
        IReadOnlyList<string> configCheck = Service("config-check");
        string[] trimmed = [.. configCheck.Select(line => line.Trim())];

        Value(configCheck, "IGNIXA_FHIR_SQL_DATABASE").ShouldBe("${IGNIXA_FHIR_SQL_DATABASE:-IgnixaFhir}");
        trimmed.ShouldContain(NameRule, $"the name rule must stay {NameRule}");
        int start = Array.IndexOf(trimmed, condition);
        start.ShouldBeGreaterThanOrEqualTo(0, $"config-check must test `{condition}`");
        string[] refusal = [.. trimmed.Skip(start + 1).Take(3)];
        refusal.Length.ShouldBe(3);
        refusal[0].ShouldMatch(@"^echo ""[^$]*"" >&2$", "the refusal message goes to stderr and expands no variable");
        refusal[1..].ShouldBe(["exit 1", "fi"]);
    }

    [Fact]
    public void GivenCompose_WhenReadDbInit_ThenItCreatesAndAwaitsTheFhirDatabaseAsWellAsTheOpenEhrOne()
    {
        IReadOnlyList<string> dbInit = Service("db-init");

        Value(dbInit, "IGNIXA_FHIR_SQL_DATABASE").ShouldBe("${IGNIXA_FHIR_SQL_DATABASE:-IgnixaFhir}");
        dbInit.ShouldContain(line => line.Trim() == "for db in \"$$OPENEHR_SQL_DATABASE\" \"$$IGNIXA_FHIR_SQL_DATABASE\"; do");
    }

    private static IReadOnlyList<string> Service(string name)
    {
        IReadOnlyList<string> lines = ComposeCredentialHandoff.ServiceLines(File.ReadAllText(RepoFile("deploy", "compose.yaml")), name);
        lines.ShouldNotBeEmpty($"the {name} service was not found");
        return lines;
    }

    // The value of the one `key: value` line of a block (an environment variable or a service setting), unquoted.
    private static string Value(IReadOnlyList<string> block, string key)
    {
        string line = block.Where(line => line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal)).ShouldHaveSingleItem($"{key} must be set once");
        return Unquote(line.TrimStart()[(key.Length + 1)..]);
    }

    // The long-syntax entries of a list setting (`- key: value` then `key: value` lines), each as its keys and unquoted
    // values; short-syntax entries (`- value`) are skipped.
    private static IReadOnlyList<IReadOnlyDictionary<string, string>> Entries(IReadOnlyList<string> block, string setting)
    {
        var entries = new List<Dictionary<string, string>>();
        foreach (string line in Section(block, setting))
        {
            string item = line.TrimStart();
            if (item.StartsWith("- ", StringComparison.Ordinal))
            {
                item = item[2..];
                if (!item.Contains(':', StringComparison.Ordinal) || item.StartsWith('"'))
                {
                    continue;
                }

                entries.Add([]);
            }

            int colon = item.IndexOf(':', StringComparison.Ordinal);
            entries[^1][item[..colon].Trim()] = Unquote(item[(colon + 1)..]);
        }

        return entries;
    }

    private static Dictionary<string, string> DependsOn(IReadOnlyList<string> block)
    {
        var dependencies = new Dictionary<string, string>();
        string? current = null;
        foreach (string line in Section(block, "depends_on"))
        {
            string item = line.Trim();
            if (item.EndsWith(':'))
            {
                current = item[..^1];
            }
            else if (current is not null && item.StartsWith("condition:", StringComparison.Ordinal))
            {
                dependencies[current] = item["condition:".Length..].Trim();
            }
        }

        return dependencies;
    }

    // The lines nested below the `setting:` line of a service block.
    private static IEnumerable<string> Section(IReadOnlyList<string> block, string setting)
    {
        int start = -1;
        for (int i = 0; i < block.Count; i++)
        {
            if (block[i].Trim() == setting + ":")
            {
                start = i;
                break;
            }
        }

        if (start < 0)
        {
            yield break;
        }

        int indent = Indent(block[start]);
        for (int i = start + 1; i < block.Count && Indent(block[i]) > indent; i++)
        {
            yield return block[i];
        }
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    // A compose duration of whole seconds, such as 60s.
    private static int Seconds(string duration)
    {
        duration.ShouldMatch("^[0-9]+s$", "durations here are written in whole seconds");
        return int.Parse(duration[..^1], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Unquote(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"' ? trimmed[1..^1] : trimmed;
    }

    private static string RepoFile(params string[] relativePath)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new InvalidOperationException("The repository root (All.slnx) was not found above the test output."), .. relativePath]);
    }
}
