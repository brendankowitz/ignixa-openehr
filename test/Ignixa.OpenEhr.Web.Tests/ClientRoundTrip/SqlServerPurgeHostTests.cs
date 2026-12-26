// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Physical delete on the shipped Web host over SQL Server, with the store and the purge keys selected by configuration
/// alone: no test registers a store, a digester or a key provider. Each restart is a new host on the same database.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class SqlServerPurgeHostTests : IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    // The rows of an EHR holding only its EHR_STATUS, once the one ingested composition is purged.
    private static readonly Dictionary<string, int> EhrWithoutComposition = new()
    {
        ["Ehr"] = 1,
        ["SubjectLink"] = 1,
        ["VersionedObject"] = 1,
        ["ObjectVersion"] = 1,
        ["Contribution"] = 1,
        ["ContributionSource"] = 0,
        ["CompositionTemplateReference"] = 0,
        ["Node"] = 0,
        ["NumericFact"] = 0,
        ["ItemTag"] = 0,
        ["IngestionReceipt"] = 0,
        ["IngestionAssociation"] = 0,
        ["PurgeTombstone"] = 1,
        ["PurgedObject"] = 1,
        ["PurgeDigest"] = 2,
    };

    private readonly BootstrapFolder _folder = new();
    private readonly string _database = $"purge_host_{Guid.NewGuid():N}";
    private readonly string _token = ClientTokens.AttributableTenantAdmin(1);

    [SqlServerFact]
    public async Task GivenAPurgedIngestedComposition_WhenTheHostRestartsWithTheSameRotatedOrMissingKeys_ThenItsSourceStaysRefusedOrIngestionFailsClosed()
    {
        await using (WebFactory original = Host(ClientHosts.MultiTenantJwtWithPurgeKey()))
        {
            using HttpClient http = await ReadyClientAsync(original);
            OpenEhrClient admin = ClientHosts.TenantClient(http, original, tenantId: 1, _token);
            (string ehrId, string compositionId) = await IngestAsync(http);
            (await admin.GetCompositionAsync(ehrId, compositionId)).Value.ShouldNotBeNull();
            AssertIngested(await RowsAsync());

            (await admin.PurgeCompositionAsync(ehrId, compositionId)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

            OpenEhrApiException gone = await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetCompositionAsync(ehrId, compositionId));
            gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await admin.GetEhrAsync(ehrId)).Value.EhrId!.Value.ShouldBe(ehrId);
            (await RowsAsync()).ShouldBe(EhrWithoutComposition, ignoreOrder: true);
            (await TombstoneAsync()).ShouldBe($"ehr={ehrId} composition={compositionId} actor=client-test-admin reason=1");
            (await DigestsAsync()).ShouldBe($"kind=1 key={ClientHosts.PurgeKeyId}, kind=2 key={ClientHosts.PurgeKeyId}");
            await AssertSourceRefusedAsync(http);
        }

        await using (WebFactory restarted = Host(ClientHosts.MultiTenantJwtWithPurgeKey()))
        {
            using HttpClient http = await ReadyClientAsync(restarted);
            await AssertSourceRefusedAsync(http);
        }

        await using (WebFactory rotated = Host(PurgeKeyRotationTests.Rotated(ClientHosts.MultiTenantJwtWithPurgeKey(), "1")))
        {
            using HttpClient http = await ReadyClientAsync(rotated);
            rotated.Services.GetRequiredService<IPurgeKeyProvider>().GetCurrentKey(new TenantId(1)).ShouldNotBeNull()
                .KeyId.ShouldBe(PurgeKeyRotationTests.NewKeyId);
            await AssertSourceRefusedAsync(http);
        }

        await using (WebFactory missing = Host(PurgeKeyRotationTests.Rotated(ClientHosts.MultiTenantJwt(), "0")))
        {
            using HttpClient http = await ReadyClientAsync(missing);
            using HttpResponseMessage failed = await PurgeKeyRotationTests.CommitAsync(http, _token);
            failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
            missing.Logs.Entries.ShouldContain(entry => entry.State.Any(pair =>
                pair.Key == "ExceptionTypes" && pair.Value!.Contains(nameof(PurgeKeyUnavailableException), StringComparison.Ordinal)));
            (await RowsAsync()).ShouldBe(EhrWithoutComposition, ignoreOrder: true);
        }

        async Task AssertSourceRefusedAsync(HttpClient http)
        {
            using HttpResponseMessage refused = await PurgeKeyRotationTests.CommitAsync(http, _token);
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.Content.ReadAsStringAsync()).ShouldContain(PurgeKeyRotationTests.SourcePurged);
            (await RowsAsync()).ShouldBe(EhrWithoutComposition, ignoreOrder: true);
        }
    }

    [SqlServerFact]
    public async Task GivenAnIngestedEhr_WhenAnAdminPurgesIt_Then204NothingOfItIsLeftAndItsSourceIsRefused()
    {
        await using WebFactory factory = Host(ClientHosts.MultiTenantJwtWithPurgeKey());
        using HttpClient http = await ReadyClientAsync(factory);
        OpenEhrClient admin = ClientHosts.TenantClient(http, factory, tenantId: 1, _token);
        (string ehrId, string compositionId) = await IngestAsync(http);
        AssertIngested(await RowsAsync());

        (await admin.PurgeEhrAsync(ehrId)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetEhrAsync(ehrId))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Should.ThrowAsync<OpenEhrApiException>(() => admin.GetCompositionAsync(ehrId, compositionId)))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using HttpResponseMessage refused = await PurgeKeyRotationTests.CommitAsync(http, _token);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await RowsAsync()).Where(row => row.Value != 0).ToDictionary().ShouldBe(
            new Dictionary<string, int>
            {
                ["PurgeTombstone"] = 1,
                ["PurgedObject"] = 2,
                // The Observation's resource and version digests, and the Patient's resource digest.
                ["PurgeDigest"] = 3,
            },
            ignoreOrder: true);
        (await TombstoneAsync()).ShouldBe($"ehr={ehrId} composition= actor=client-test-admin reason=1");
    }

    [SqlServerFact]
    public async Task GivenNoPurgeKeysSection_WhenAnAdminPurges_Then501AndNothingChanges()
    {
        await using WebFactory factory = Host(ClientHosts.MultiTenantJwt());
        using HttpClient http = await ReadyClientAsync(factory);
        OpenEhrClient admin = ClientHosts.TenantClient(http, factory, tenantId: 1, _token);
        (string ehrId, string compositionId) = await IngestAsync(http);
        Dictionary<string, int> before = await RowsAsync();
        AssertIngested(before);

        (await Should.ThrowAsync<OpenEhrApiException>(() => admin.PurgeCompositionAsync(ehrId, compositionId)))
            .StatusCode.ShouldBe(HttpStatusCode.NotImplemented);
        (await Should.ThrowAsync<OpenEhrApiException>(() => admin.PurgeEhrAsync(ehrId)))
            .StatusCode.ShouldBe(HttpStatusCode.NotImplemented);

        (await RowsAsync()).ShouldBe(before, ignoreOrder: true);
        (await admin.GetCompositionAsync(ehrId, compositionId)).Value.ShouldNotBeNull();
    }

    public async Task InitializeAsync()
    {
        if (SqlServerFactAttribute.ServerConnection is { } server)
        {
            await ScalarAsync(
                """
                DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name);
                EXEC sys.sp_executesql @sql;
                SELECT N'';
                """, server);
            _folder.CopyBloodPressure(1);
        }
    }

    public async Task DisposeAsync()
    {
        if (SqlServerFactAttribute.ServerConnection is { } server)
        {
            await ScalarAsync(
                """
                IF DB_ID(@name) IS NOT NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name)
                        + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name);
                    EXEC sys.sp_executesql @sql;
                END
                SELECT N'';
                """, server);
        }
    }

    public void Dispose() => _folder.Dispose();

    private string DatabaseConnection =>
        new SqlConnectionStringBuilder(SqlServerFactAttribute.ServerConnection) { InitialCatalog = _database }.ConnectionString;

    private WebFactory Host(WebFactory factory) =>
        _folder.ConfigureFhirIntegration(factory, withBootstrapPath: true, 1)
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", DatabaseConnection)
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");

    // The SQL host refuses requests until it has the template authority, which the previous host releases when disposed.
    private static async Task<HttpClient> ReadyClientAsync(WebFactory factory)
    {
        HttpClient client = factory.CreateClient();
        using var deadline = new CancellationTokenSource(Deadline);
        while (true)
        {
            using HttpResponseMessage ready = await client.GetAsync("/health/ready", deadline.Token);
            if (ready.IsSuccessStatusCode)
            {
                return client;
            }

            await Task.Delay(100, deadline.Token);
        }
    }

    private async Task<(string EhrId, string CompositionId)> IngestAsync(HttpClient http)
    {
        using HttpResponseMessage created = await PurgeKeyRotationTests.CommitAsync(http, _token);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        string[] location = created.Headers.Location!.OriginalString.Split('/');
        return (location[^3], ClientFixtures.ObjectIdOf(location[^1]));
    }

    // Every table the purge is later expected to empty holds rows first, so their absence means something.
    private static void AssertIngested(Dictionary<string, int> rows)
    {
        rows["Ehr"].ShouldBe(1);
        rows["SubjectLink"].ShouldBe(1);
        rows["VersionedObject"].ShouldBe(2);
        rows["ObjectVersion"].ShouldBe(2);
        rows["CompositionTemplateReference"].ShouldBe(1);
        rows["Node"].ShouldBeGreaterThan(0);
        rows["NumericFact"].ShouldBeGreaterThan(0);
        rows["IngestionReceipt"].ShouldBe(1);
        rows["IngestionAssociation"].ShouldBe(1);
        rows["PurgeTombstone"].ShouldBe(0);
    }

    private Task<string> TombstoneAsync() => ScalarAsync(
        """
        SELECT CONCAT(N'ehr=', LOWER(CONVERT(nvarchar(36), EhrId)), N' composition=', LOWER(CONVERT(nvarchar(36), CompositionUid)),
            N' actor=', ActorId, N' reason=', Reason)
        FROM dbo.PurgeTombstone WHERE TenantId = 1;
        """, DatabaseConnection);

    private Task<string> DigestsAsync() => ScalarAsync(
        """
        SELECT STRING_AGG(CONCAT(N'kind=', Kind, N' key=', KeyId), N', ') WITHIN GROUP (ORDER BY Kind)
        FROM dbo.PurgeDigest WHERE TenantId = 1;
        """, DatabaseConnection);

    private async Task<Dictionary<string, int>> RowsAsync()
    {
        await using var connection = new SqlConnection(DatabaseConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            """
            SELECT N'Ehr', COUNT(*) FROM dbo.Ehr WHERE TenantId = 1
            UNION ALL SELECT N'SubjectLink', COUNT(*) FROM dbo.SubjectLink WHERE TenantId = 1
            UNION ALL SELECT N'VersionedObject', COUNT(*) FROM dbo.VersionedObject WHERE TenantId = 1
            UNION ALL SELECT N'ObjectVersion', COUNT(*) FROM dbo.ObjectVersion WHERE TenantId = 1
            UNION ALL SELECT N'Contribution', COUNT(*) FROM dbo.Contribution WHERE TenantId = 1
            UNION ALL SELECT N'ContributionSource', COUNT(*) FROM dbo.ContributionSource WHERE TenantId = 1
            UNION ALL SELECT N'CompositionTemplateReference', COUNT(*) FROM dbo.CompositionTemplateReference WHERE TenantId = 1
            UNION ALL SELECT N'Node', COUNT(*) FROM dbo.Node WHERE TenantId = 1
            UNION ALL SELECT N'NumericFact', COUNT(*) FROM dbo.NumericFact WHERE TenantId = 1
            UNION ALL SELECT N'ItemTag', COUNT(*) FROM dbo.ItemTag WHERE TenantId = 1
            UNION ALL SELECT N'IngestionReceipt', COUNT(*) FROM dbo.IngestionReceipt WHERE TenantId = 1
            UNION ALL SELECT N'IngestionAssociation', COUNT(*) FROM dbo.IngestionAssociation WHERE TenantId = 1
            UNION ALL SELECT N'PurgeTombstone', COUNT(*) FROM dbo.PurgeTombstone WHERE TenantId = 1
            UNION ALL SELECT N'PurgedObject', COUNT(*) FROM dbo.PurgedObject WHERE TenantId = 1
            UNION ALL SELECT N'PurgeDigest', COUNT(*) FROM dbo.PurgeDigest WHERE TenantId = 1;
            """, connection);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        var rows = new Dictionary<string, int>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0), reader.GetInt32(1));
        }

        return rows;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass only constant SQL and bind all data.")]
    private async Task<string> ScalarAsync(string sql, string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = _database });
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
