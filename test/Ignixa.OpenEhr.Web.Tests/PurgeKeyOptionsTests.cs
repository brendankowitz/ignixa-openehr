// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// Binding guard for the Web host's immutable purge key provider. Unlike the Application feature options checked
/// by <see cref="ApplicationFeatureOptionsTests"/>, the ring has no public setters or <c>IOptions</c> DTO to inspect.
/// Start the real host with <c>CurrentKeyId</c> and indexed <c>Keys</c> entries containing <c>Id</c> and <c>Material</c>,
/// then check the startup snapshot and reject missing or malformed fields. The rotation round trip exercises the
/// configured material in a real tombstone lookup without exposing key bytes to the tests through the provider.
/// </summary>
public sealed class PurgeKeyOptionsTests
{
    private const string Section = "OpenEhr:PurgeKeys";
    private const string Id = ClientHosts.PurgeKeyId;
    private const string CaseVariantId = "test:PURGE-v1";
    private const string Unknown = "q47-private-unknown-name";

    [Theory]
    [InlineData("empty-section", "CurrentKeyId")]
    [InlineData("empty-ring", "Keys")]
    [InlineData("missing-current", "CurrentKeyId")]
    [InlineData("invalid-current", "CurrentKeyId")]
    [InlineData("missing-ring", "Keys")]
    [InlineData("scalar-section", "structure")]
    [InlineData("scalar-ring", "Keys")]
    [InlineData("unknown-section-field", "structure")]
    [InlineData("invalid-index", "indexed")]
    [InlineData("scalar-entry", "entries")]
    [InlineData("unknown-entry-field", "entries")]
    [InlineData("nested-id", "entries")]
    [InlineData("nested-material", "entries")]
    [InlineData("missing-id", "key ID")]
    [InlineData("invalid-id", "key ID")]
    [InlineData("missing-material", "material")]
    [InlineData("invalid-base64", "material")]
    [InlineData("short-material", "material")]
    [InlineData("duplicate-id", "duplicate")]
    [InlineData("case-mismatch", "match")]
    public async Task GivenMalformedPurgeKeys_WhenTheHostStarts_ThenItFailsWithoutLeakingInput(string shape, string reason)
    {
        string marker = ClientHosts.PurgeMaterial;
        const string shortSecret = "q47-printable-short-marker";
        string shortMaterial = Convert.ToBase64String(Encoding.UTF8.GetBytes(shortSecret));
        await using WebFactory root = RecordAll(new WebFactory());
        await using WebApplicationFactory<Program> factory = root.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(Settings(shape, marker, shortMaterial))));

        Exception? error = Record.Exception(() => factory.CreateClient().Dispose());
        await factory.DisposeAsync();
        string startupOutput = error?.ToString() ?? string.Empty;
        AssertRedacted(startupOutput, root.Logs, marker, ClientHosts.PurgeSecret, shortMaterial, shortSecret, Id, CaseVariantId, Unknown);
        error.ShouldNotBeNull();
        startupOutput.ShouldContain(Section);
        startupOutput.ShouldContain(reason);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"CurrentKeyId\":\"test:purge-v1\",\"Keys\":[]}")]
    public async Task GivenAnEmptyJsonShape_WhenTheHostStarts_ThenItDoesNotSilentlyDisablePurgeKeys(string shape)
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes($"{{\"OpenEhr\":{{\"PurgeKeys\":{shape}}}}}"));
        await using WebFactory root = RecordAll(new WebFactory());
        await using WebApplicationFactory<Program> factory = root.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddJsonStream(json)));

        Exception? error = Record.Exception(() => factory.CreateClient().Dispose());
        await factory.DisposeAsync();
        string startupOutput = error?.ToString() ?? string.Empty;
        AssertRedacted(startupOutput, root.Logs, ClientHosts.PurgeMaterial, ClientHosts.PurgeSecret, Id);
        error.ShouldNotBeNull();
        startupOutput.ShouldContain(Section);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public async Task GivenPurgeKeyConfiguration_WhenTheHostStarts_ThenStatusAndCountAreLoggedButHealthAndLogsExposeNoKeys(
        bool configured, int count)
    {
        await using WebFactory factory = RecordAll(configured
            ? ClientHosts.MultiTenantJwtWithPurgeKey()
                .WithAppSetting($"{Section}:Keys:1:Id", CaseVariantId)
                .WithAppSetting($"{Section}:Keys:1:Material", ClientHosts.PurgeMaterial)
            : ClientHosts.MultiTenantJwt());
        using HttpClient client = factory.CreateClient();
        foreach (string path in new[] { "/health/live", "/health/ready" })
        {
            using HttpResponseMessage response = await client.GetAsync(path);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            AssertRedacted(await response.Content.ReadAsStringAsync(), factory.Logs, ClientHosts.PurgeMaterial, ClientHosts.PurgeSecret, Id, CaseVariantId);
        }

        if (configured)
        {
            // Both case variants exist, colon is part of the ID value, and changes after startup do not rebind the ring.
            var keys = factory.Services.GetRequiredService<IPurgeKeyProvider>();
            factory.Services.GetRequiredService<IConfiguration>()[$"{Section}:CurrentKeyId"] = CaseVariantId;
            keys.GetCurrentKey(new TenantId(1))?.KeyId.ShouldBe(Id);
            keys.GetCurrentKey(new TenantId(2))?.KeyId.ShouldBe(Id);
            keys.FindKey(new TenantId(2), CaseVariantId)?.KeyId.ShouldBe(CaseVariantId);
            keys.FindKey(new TenantId(1), "TEST:purge-v1").ShouldBeNull();
            factory.Services.GetRequiredService<IPurgeKeyProvider>().ShouldBeSameAs(keys);
        }

        await factory.DisposeAsync();
        AssertRedacted(string.Empty, factory.Logs, ClientHosts.PurgeMaterial, ClientHosts.PurgeSecret, Id, CaseVariantId);
        RecordedLogEntry posture = factory.Logs.Entries.Where(entry => entry.EventId.Name == "PurgeKeyPosture").ShouldHaveSingleItem();
        posture.Level.ShouldBe(LogLevel.Information);
        posture.State.ShouldContain(new KeyValuePair<string, string?>("Configured", configured.ToString()));
        posture.State.ShouldContain(new KeyValuePair<string, string?>("KeyCount", count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static WebFactory RecordAll(WebFactory factory) => factory.WithServices(services =>
        services.AddLogging(logging => logging.AddFilter<RecordingLoggerProvider>(null, LogLevel.Trace)));

    private static void AssertRedacted(string output, RecordingLoggerProvider logs, params string[] markers)
    {
        IEnumerable<string?> entries = logs.Entries.SelectMany(entry => new[] { entry.Category, entry.EventId.Name, entry.Message, entry.Exception }
            .Concat(entry.State.SelectMany(pair => new[] { pair.Key, pair.Value })));
        string captured = string.Join(Environment.NewLine, entries.Concat(logs.Scopes).Append(output));
        foreach (string marker in markers)
        {
            captured.Contains(marker, StringComparison.Ordinal).ShouldBeFalse("startup and health output must not echo purge configuration inputs");
        }
    }

    private static Dictionary<string, string?> Settings(string shape, string marker, string shortMaterial)
    {
        Dictionary<string, string?> settings = new()
        {
            [$"{Section}:CurrentKeyId"] = Id,
            [$"{Section}:Keys:0:Id"] = Id,
            [$"{Section}:Keys:0:Material"] = marker,
        };

        switch (shape)
        {
            case "empty-section": return new() { [Section] = null };
            case "empty-ring": return new() { [$"{Section}:CurrentKeyId"] = Id, [$"{Section}:Keys"] = null };
            case "missing-current": settings.Remove($"{Section}:CurrentKeyId"); break;
            case "invalid-current": settings[$"{Section}:CurrentKeyId"] = $"{Id} invalid"; break;
            case "missing-ring": return new() { [$"{Section}:CurrentKeyId"] = Id };
            case "scalar-section": settings[Section] = marker; break;
            case "scalar-ring": settings[$"{Section}:Keys"] = marker; break;
            case "unknown-section-field": settings[$"{Section}:{Unknown}"] = marker; break;
            case "invalid-index": settings[$"{Section}:Keys:{Unknown}:Material"] = marker; break;
            case "scalar-entry": settings[$"{Section}:Keys:0"] = marker; break;
            case "unknown-entry-field": settings[$"{Section}:Keys:0:{Unknown}"] = marker; break;
            case "nested-id": settings[$"{Section}:Keys:0:Id:{Unknown}"] = marker; break;
            case "nested-material": settings[$"{Section}:Keys:0:Material:{Unknown}"] = marker; break;
            case "missing-id": settings.Remove($"{Section}:Keys:0:Id"); break;
            case "invalid-id": settings[$"{Section}:Keys:0:Id"] = $"{Id} invalid"; break;
            case "missing-material": settings.Remove($"{Section}:Keys:0:Material"); break;
            case "invalid-base64": settings[$"{Section}:Keys:0:Material"] = marker + "!"; break;
            case "short-material": settings[$"{Section}:Keys:0:Material"] = shortMaterial; break;
            case "duplicate-id":
                settings[$"{Section}:Keys:1:Id"] = Id;
                settings[$"{Section}:Keys:1:Material"] = marker;
                break;
            case "case-mismatch": settings[$"{Section}:CurrentKeyId"] = CaseVariantId; break;
            default: throw new ArgumentOutOfRangeException(nameof(shape));
        }

        return settings;
    }
}
