// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class StoredQueryE2ETests
{
    private const string CompositionUidByEhr = "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr";

    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenStoredQuery_WhenReadAndExecutedForAnEhr_ThenReturnsTheDefinitionAndThatEhrsCompositionUid()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();

        // Stored queries are tenant-wide and outlive the run, so each run stores under its own name.
        string name = "org.ignixa.e2e::q" + Guid.NewGuid().ToString("N");
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        string otherEhrId = await E2EStack.CreateEhrAsync();
        string otherVersionUid = await E2EStack.CreateCompositionAsync(otherEhrId);

        OpenEhrResponse<OpenEhrStoredQueryVersion> stored = await Client.StoreQueryAsync(name, CompositionUidByEhr, "1.0.0", timeout.Token);
        OpenEhrResponse<OpenEhrStoredQuery> definition = await Client.GetStoredQueryAsync(name, "1.0.0", timeout.Token);
        OpenEhrResponse<OpenEhrResultSet> result = await Client.ExecuteStoredQueryAsync(
            new OpenEhrStoredQueryRequest(name) { Version = "1.0.0", Fetch = 10, Parameters = new Dictionary<string, object> { ["ehr"] = ehrId } },
            timeout.Token);

        stored.StatusCode.ShouldBe(HttpStatusCode.OK);
        stored.Value.Name.ShouldBe(name);
        stored.Value.Version.ShouldBe("1.0.0");
        definition.Value.Name.ShouldBe(name);
        definition.Value.Version.ShouldBe("1.0.0");
        definition.Value.Query.ShouldBe(CompositionUidByEhr);
        List<string?> row = Cells(result.Value).ShouldHaveSingleItem();
        row.ShouldNotContain(otherVersionUid);
        row.ShouldBe([versionUid]);
    }

    private static List<List<string?>> Cells(OpenEhrResultSet resultSet)
        => [.. resultSet.Rows.Select(row => row.Select(cell => cell.GetString()).ToList())];
}
