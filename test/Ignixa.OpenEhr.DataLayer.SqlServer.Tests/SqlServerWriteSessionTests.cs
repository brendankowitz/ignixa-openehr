// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The session settings the store's write transactions run under.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerWriteSessionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    [SqlServerFact]
    public async Task GivenAStoreWrite_WhenItInsertsRows_ThenItRunsWithXactAbortOn()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        await XactAbortProbe.InstallAsync(database);
        await XactAbortProbe.RequireOnAsync(database, "dbo.Template");
        var store = new SqlServerOpenEhrStore(_ => database);
        var template = new TemplateRecord("vitals", "<template/>", null, null, new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero));

        bool added = await store.AddAsync(new TenantId(1), template, CancellationToken.None);

        added.ShouldBeTrue();
        (await store.GetAsync(new TenantId(1), "vitals", CancellationToken.None)).ShouldBe(template);
    }

    [SqlServerFact]
    public async Task GivenConnectionStringWithACommandTimeout_WhenTheStoreWrites_ThenEveryCommandIncludingSessionSetupUsesIt()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        string withTimeout = new SqlConnectionStringBuilder(database) { CommandTimeout = 7 }.ConnectionString;
        var store = new SqlServerOpenEhrStore(_ => withTimeout);
        var template = new TemplateRecord("vitals", "<template/>", null, null, new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero));
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(database);

        (await store.AddAsync(new TenantId(1), template, CancellationToken.None)).ShouldBeTrue();

        IReadOnlyList<(string Text, int Timeout)> commands = recorder.Commands;
        commands.ShouldContain(c => c.Text.Contains("XACT_ABORT", StringComparison.Ordinal));
        commands.Where(c => c.Timeout != 7).Select(c => c.Text).ShouldBeEmpty();
    }
}
