// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The purge overlay (<c>deploy/compose.purge.yaml</c>) is development-only and signs tokens for anyone, so what it
/// exposes and where its server keeps data are fixed here. These read the committed file and need no stack, so they are
/// not E2E tests and run in CI.
/// </summary>
public sealed partial class DeployPurgeOverlayTests
{
    private const string PurgeDatabase = "IgnixaOpenEhrPurge";

    [Theory]
    [InlineData("oidc")]
    [InlineData("openehr-purge")]
    public void GivenPurgeOverlay_WhenReadPublishedPorts_ThenEachIsBoundToLoopbackOnly(string service)
    {
        IReadOnlyList<string> lines = Service(service);
        int ports = IndexOf(lines, "ports:");

        string[] published = [.. lines.Skip(ports + 1).TakeWhile(line => line.TrimStart().StartsWith('-', StringComparison.Ordinal)).Select(line => line.Trim())];

        published.ShouldHaveSingleItem().ShouldStartWith("- \"127.0.0.1:");
    }

    [Fact]
    public void GivenPurgeOverlay_WhenReadIssuerImage_ThenItIsPinnedByDigest()
        => Service("oidc").ShouldContain(line => PinnedIssuerImage().IsMatch(line));

    [Fact]
    public void GivenPurgeOverlay_WhenReadDatabaseInit_ThenItHandsTheSqlPasswordOverByEnvironment()
        => ComposeCredentialHandoff.CheckDbInit(Overlay(), "purge-db-init").ShouldBeNull();

    // The server must use the database purge-db-init creates, never the stack's own: two SQL hosts on one database
    // leave the second never ready, and the purge tests delete data physically.
    [Fact]
    public void GivenPurgeOverlay_WhenReadDatabases_ThenTheServerUsesTheOneTheInitCreates()
    {
        Service("purge-db-init").ShouldContain(line => line.Trim() == "db=" + PurgeDatabase);
        Service("openehr-purge").ShouldContain(line => line.Contains("ConnectionString:", StringComparison.Ordinal) && line.Contains("Database=" + PurgeDatabase + ";", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenPurgeOverlay_WhenReadPurgeKeyRing_ThenItsCurrentKeyIsItsOnlyKey()
    {
        IReadOnlyList<string> lines = Service("openehr-purge");

        string current = Value(lines, "OpenEhr__PurgeKeys__CurrentKeyId:");

        Value(lines, "OpenEhr__PurgeKeys__Keys__0__Id:").ShouldBe(current);
        lines.ShouldNotContain(line => line.Contains("OpenEhr__PurgeKeys__Keys__1__", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^\s*image:\s*ghcr\.io/navikt/mock-oauth2-server@sha256:[0-9a-f]{64}\s*$")]
    private static partial Regex PinnedIssuerImage();

    private static string Value(IReadOnlyList<string> lines, string key)
        => lines[IndexOf(lines, key)].Trim()[key.Length..].Trim().Trim('"');

    private static int IndexOf(IReadOnlyList<string> lines, string key)
    {
        int index = lines.ToList().FindIndex(line => line.TrimStart().StartsWith(key, StringComparison.Ordinal));
        index.ShouldBeGreaterThanOrEqualTo(0, $"`{key}` was not found");
        return index;
    }

    private static IReadOnlyList<string> Service(string name)
    {
        IReadOnlyList<string> lines = ComposeCredentialHandoff.ServiceLines(Overlay(), name);
        lines.ShouldNotBeEmpty($"the {name} service was not found");
        return lines;
    }

    private static string Overlay() => File.ReadAllText(RepoFile("deploy", "compose.purge.yaml"));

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
