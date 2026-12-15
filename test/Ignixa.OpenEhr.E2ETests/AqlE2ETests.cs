// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class AqlE2ETests
{
    private const string CompositionUidByEhr = "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr";

    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenCommittedComposition_WhenQueryCompositionUidsOfEhr_ThenReturnsExactlyThatUid()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);

        OpenEhrResponse<OpenEhrResultSet> result = await Client.ExecuteAqlAsync(Query(CompositionUidByEhr, ehrId));

        Cells(result.Value).ShouldBe([[versionUid]]);
    }

    [E2EFact]
    public async Task GivenEhrWithoutCompositions_WhenQueryCompositionUidsOfEhr_ThenReturnsNoRows()
    {
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrResponse<OpenEhrResultSet> result = await Client.ExecuteAqlAsync(Query(CompositionUidByEhr, ehrId));

        result.Value.Rows.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task GivenCompositionWithInstruction_WhenQueryByArchetypePredicate_ThenReturnsTheInstruction()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        await E2EStack.CreateCompositionAsync(ehrId);
        var query = new OpenEhrAqlQuery(
            "SELECT i/archetype_node_id FROM EHR e CONTAINS COMPOSITION c CONTAINS INSTRUCTION i[" + E2EData.InstructionArchetypeId + "] WHERE e/ehr_id/value = $ehr")
        {
            Parameters = new Dictionary<string, object> { ["ehr"] = ehrId },
        };

        OpenEhrResponse<OpenEhrResultSet> result = await Client.ExecuteAqlAsync(query);

        Cells(result.Value).ShouldBe([[E2EData.InstructionArchetypeId]]);
    }

    [E2EFact]
    public async Task GivenCommittedComposition_WhenQueryWithEhrIdHeader_ThenIsScopedToThatEhr()
    {
        string ehrId = await E2EStack.CreateEhrAsync();
        string versionUid = await E2EStack.CreateCompositionAsync(ehrId);
        await E2EStack.CreateCompositionAsync(await E2EStack.CreateEhrAsync());

        OpenEhrResponse<OpenEhrResultSet> result = await Client.ExecuteAqlAsync(
            new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c") { EhrId = ehrId });

        Cells(result.Value).ShouldBe([[versionUid]]);
    }

    private static OpenEhrAqlQuery Query(string aql, string ehrId)
        => new(aql) { Parameters = new Dictionary<string, object> { ["ehr"] = ehrId } };

    private static List<List<string?>> Cells(OpenEhrResultSet resultSet)
        => [.. resultSet.Rows.Select(row => row.Select(cell => cell.GetString()).ToList())];
}
