// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>Whole-object cells from the executor to the client, by the ad hoc and the stored query, which share one writer.</summary>
public sealed class WholeObjectAqlRoundTripTests
{
    private const string Query = "SELECT c FROM EHR e CONTAINS COMPOSITION c";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenWholeObjects_WhenTheQueryIsExecuted_ThenTheClientReceivesTheirExactText(bool stored)
    {
        string[] cells =
        [
            "{ \"_type\":\"COMPOSITION\",\"n\":[1.50e+02,-0,1E400,0.10],\"s\":\"\\u0061\\/<\u00e9\ud83d\ude00\",\"a\":1,\"a\":2 }",
            "{\"large\":\"" + new string('v', 200_000) + "\"}",
        ];
        var rows = new AqlExecutionResult.Rows(
            [new AqlResultColumn("c", null)],
            [.. cells.Select(cell => (IReadOnlyList<object?>)[AqlJsonObject.Create(Encoding.UTF8.GetBytes(cell))]), [null]]);
        await using WebFactory factory = ClientHosts.WithAql(new FixedAqlExecutor(rows));
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);

        OpenEhrResponse<OpenEhrResultSet> result = await ExecuteAsync(client, stored);

        result.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] received = [.. result.Value.Rows.Select(row => row.ShouldHaveSingleItem())];
        received[..2].Select(cell => cell.GetRawText()).ShouldBe(cells);
        received[2].ValueKind.ShouldBe(JsonValueKind.Null);
    }

    private static async Task<OpenEhrResponse<OpenEhrResultSet>> ExecuteAsync(OpenEhrClient client, bool stored)
    {
        if (!stored)
        {
            return await client.ExecuteAqlAsync(new OpenEhrAqlQuery(Query));
        }

        await client.StoreQueryAsync("org.example::whole", Query, "1.0.0");
        return await client.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("org.example::whole") { Version = "1.0.0" });
    }
}
