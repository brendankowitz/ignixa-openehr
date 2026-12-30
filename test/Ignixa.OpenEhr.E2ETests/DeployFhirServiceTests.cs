// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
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

    private static readonly string[] HealthcheckTimings = ["start_period", "retries", "interval", "timeout"];

    [GeneratedRegex(@"^\s*image:\s*ghcr\.io/brendankowitz/ignixa-fhir@sha256:[0-9a-f]{64}\s*$")]
    private static partial Regex DigestPinnedFhirImage();

    [GeneratedRegex(@"^\s*ASPNETCORE_URLS:\s*""?http://\+:(?<port>[0-9]+)""?\s*$")]
    private static partial Regex FhirListenUrl();

    [GeneratedRegex(@"--(?<key>interval|timeout|start-period|retries)=(?<value>\S+)")]
    private static partial Regex DockerfileHealthcheckOption();

    // A call of db-init's sqlcmd wrapper (not its definition, `sql() {`).
    [GeneratedRegex(@"^(if )?sql ")]
    private static partial Regex SqlcmdCall();

    [GeneratedRegex(@"^sql\(\) \{ \S*/sqlcmd .*-l (?<n>[0-9]+) ")]
    private static partial Regex SqlcmdLoginTimeout();

    [GeneratedRegex(@"^sql -t (?<n>[0-9]+) -Q ""IF DB_ID\(")]
    private static partial Regex BoundedCreate();

    [GeneratedRegex(@"^for _ in \$\$\(seq 1 (?<n>[0-9]+)\); do$")]
    private static partial Regex OnlineAttempts();

    [GeneratedRegex(@"^if sql -t (?<n>[0-9]+) -d ")]
    private static partial Regex BoundedOnlineProbe();

    [GeneratedRegex(@"^sleep (?<n>[0-9]+)$")]
    private static partial Regex OnlinePause();

    [GeneratedRegex(@"^for db in (?<databases>.+); do$")]
    private static partial Regex DbInitDatabases();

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
        healthcheck.ShouldNotContain(
            line => line.TrimStart().StartsWith("start_interval:", StringComparison.Ordinal),
            "start_interval needs Docker Engine 25 or later, and the stack must start on older engines");
        foreach (string service in new[] { FhirService, OpenEhrService })
        {
            DependsOn(Service(service))[NetService].ShouldBe("service_started", $"{service} waiting for net to be healthy would be circular");
        }
    }

    // net starts with the stack, but its first probe can pass only once sqlserver, db-init, fhir and openehr are all up,
    // one after another. Docker marks a container healthy at the first passing probe, so a long start period costs a
    // normal start nothing; it only delays noticing a stranded namespace after net restarts (start_period + retries x
    // interval). So net's start period must cover the chain's worst case, derived here from the files: any dependency's
    // bounds raised without raising net's fails this test.
    [Fact]
    public void GivenCompose_WhenSumTheStartupChainsWorstCase_ThenNetsStartPeriodCoversIt()
    {
        int sqlServer = WorstCaseToHealthy(HealthcheckTiming("sqlserver", image: null));
        int dbInit = DbInitWorstCase(Service("db-init"));
        int fhir = WorstCaseToHealthy(HealthcheckTiming(FhirService, image: null));
        int openEhr = WorstCaseToHealthy(HealthcheckTiming(OpenEhrService, DockerfileHealthcheckTiming()));

        Seconds(Value([.. Section(Service(NetService), "healthcheck")], "start_period")).ShouldBeGreaterThanOrEqualTo(
            sqlServer + dbInit + fhir + openEhr,
            $"net's start period must cover sqlserver ({sqlServer} s) + db-init ({dbInit} s) + fhir ({fhir} s) + openehr ({openEhr} s)");
    }

    // FhirSyncE2ETests' idempotence proof needs the run that commits the marker to read the first Observation again. A
    // run's window starts Overlap before the checkpoint, which is at most a few runs (Interval apart, each ending Skew
    // before now) past the first Observation; so Overlap must be pinned, not left to a default, and longer than
    // Interval + Skew, the minimum asserted here (the stack's 5 minutes leave a wide margin).
    [Fact]
    public void GivenCompose_WhenReadSyncTimings_ThenOverlapIsSetAndLongerThanIntervalPlusSkew()
    {
        IReadOnlyList<string> openEhr = Service(OpenEhrService);
        TimeSpan interval = Duration(Value(openEhr, "OpenEhr__FhirSync__Tenants__0__Interval"));
        TimeSpan skew = Duration(Value(openEhr, "OpenEhr__FhirSync__Tenants__0__Skew"));

        TimeSpan overlap = Duration(Value(openEhr, "OpenEhr__FhirSync__Tenants__0__Overlap"));

        overlap.ShouldBeGreaterThan(interval + skew, "each run must re-read what the previous run committed");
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

    // The worst case to healthy: probes in the start period do not count, and after it `retries` consecutive failures,
    // each up to interval + timeout after the last, mark the container unhealthy instead.
    private static int WorstCaseToHealthy(IReadOnlyDictionary<string, string> timing)
        => Seconds(timing["start_period"]) + Count(timing["retries"]) * (Seconds(timing["interval"]) + Seconds(timing["timeout"]));

    // A service's healthcheck timing; a setting compose does not override comes from the image's HEALTHCHECK, if given.
    private static Dictionary<string, string> HealthcheckTiming(string service, IReadOnlyDictionary<string, string>? image)
    {
        string[] healthcheck = [.. Section(Service(service), "healthcheck")];
        healthcheck.ShouldNotBeEmpty($"{service} has no healthcheck");
        var timing = new Dictionary<string, string>();
        foreach (string key in HealthcheckTimings)
        {
            string? value = healthcheck.Any(line => line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal))
                ? Value(healthcheck, key)
                : image?.GetValueOrDefault(key);
            timing[key] = value.ShouldNotBeNull($"neither {service}'s healthcheck nor its image sets {key}");
        }

        return timing;
    }

    // The options of deploy/Dockerfile's HEALTHCHECK (before its CMD), keyed as compose names them (start_period).
    private static Dictionary<string, string> DockerfileHealthcheckTiming()
    {
        string healthcheck = DockerfileInstructions.Parse(File.ReadAllText(RepoFile("deploy", "Dockerfile")))
            .Where(instruction => instruction.StartsWith("HEALTHCHECK ", StringComparison.Ordinal))
            .ShouldHaveSingleItem("deploy/Dockerfile must have one HEALTHCHECK");
        int command = healthcheck.IndexOf(" CMD ", StringComparison.Ordinal);
        command.ShouldBeGreaterThan(0, "the HEALTHCHECK must name its CMD");
        return DockerfileHealthcheckOption().Matches(healthcheck[..command])
            .ToDictionary(option => option.Groups["key"].Value.Replace('-', '_'), option => option.Groups["value"].Value, StringComparer.Ordinal);
    }

    // db-init creates each database, then waits for it to accept logins; every sqlcmd attempt is bounded by its login
    // timeout (-l, on the wrapper) plus its query timeout (-t), and the wait pauses after each failed attempt.
    private static int DbInitWorstCase(IReadOnlyList<string> dbInit)
    {
        string[] script = [.. dbInit.Select(line => line.Trim())];
        script.Where(line => SqlcmdCall().IsMatch(line)).ShouldNotBeEmpty();
        script.Where(line => SqlcmdCall().IsMatch(line)).ShouldAllBe(
            line => line.Contains(" -t ", StringComparison.Ordinal),
            "every sqlcmd db-init runs needs a query timeout, or its wait has no bound");
        int login = Capture(script, SqlcmdLoginTimeout(), "the sqlcmd wrapper must set a login timeout (-l)");
        int create = Capture(script, BoundedCreate(), "CREATE DATABASE must set a query timeout (-t)");
        int attempts = Capture(script, OnlineAttempts(), "the online wait must loop a fixed number of times");
        int probe = Capture(script, BoundedOnlineProbe(), "the online probe must set a query timeout (-t)");
        int pause = Capture(script, OnlinePause(), "the online wait must sleep a fixed time between attempts");
        int databases = script.Select(line => DbInitDatabases().Match(line)).Where(match => match.Success)
            .ShouldHaveSingleItem("db-init must loop over its databases once")
            .Groups["databases"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return databases * (login + create + (attempts * (login + probe + pause)));
    }

    private static int Capture(IEnumerable<string> lines, Regex pattern, string missing)
        => Count(lines.Select(line => pattern.Match(line)).Where(match => match.Success).ShouldHaveSingleItem("db-init: " + missing).Groups["n"].Value);

    private static int Count(string number)
    {
        number.ShouldMatch("^[0-9]+$");
        return int.Parse(number, CultureInfo.InvariantCulture);
    }

    // A TimeSpan setting as the host binds it, such as 00:00:05.
    private static TimeSpan Duration(string value) => TimeSpan.ParseExact(value, "c", CultureInfo.InvariantCulture);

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
                if (!item.Contains(':', StringComparison.Ordinal) || item.StartsWith('"', StringComparison.Ordinal))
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
            if (item.EndsWith(':', StringComparison.Ordinal))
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
        return int.Parse(duration[..^1], CultureInfo.InvariantCulture);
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
