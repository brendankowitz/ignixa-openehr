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

    // The client reads a result set to the default JSON depth of 64, three levels of which are the result set's own.
    private const int DeepestReadableObject = 61;
    private const string UnpairedSurrogate = "{\"s\":\"\\ud800\"}";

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTheDeepestObjectTheClientReads_WhenTheQueryIsExecuted_ThenItIsReturnedExactly(bool stored)
    {
        string cell = Nested(DeepestReadableObject);
        await using WebFactory factory = ClientHosts.WithAql(Returning(cell));
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);

        OpenEhrResponse<OpenEhrResultSet> result = await ExecuteAsync(client, stored);

        result.Value.Rows.ShouldHaveSingleItem().ShouldHaveSingleItem().GetRawText().ShouldBe(cell);
    }

    public static TheoryData<string, bool> CellsOnlyTheServerAccepts => new()
    {
        { Nested(DeepestReadableObject + 1), false },
        { Nested(DeepestReadableObject + 1), true },
        { UnpairedSurrogate, false },
        { UnpairedSurrogate, true },
    };

    [Theory]
    [MemberData(nameof(CellsOnlyTheServerAccepts))]
    public async Task GivenAnObjectTheClientCannotRead_WhenTheQueryIsExecuted_ThenTheServerAnswers200AndTheClientFailsWithoutRows(string unreadable, bool stored)
    {
        const string Readable = "{\"a\":1}";
        await using WebFactory factory = ClientHosts.WithAql(Returning(Readable, unreadable));
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);

        OpenEhrResponse<OpenEhrResultSet>? result = null;
        OpenEhrApiException failure = await Should.ThrowAsync<OpenEhrApiException>(async () => result = await ExecuteAsync(client, stored));

        // The client drops the JsonException behind this reason, because its message can quote the server's text.
        failure.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        failure.StatusCode.ShouldBe(HttpStatusCode.OK);
        result.ShouldBeNull();

        // The same request without the client: ExecuteAsync has stored the query by now.
        string path = stored ? "org.example::whole/1.0.0" : "aql?q=" + Uri.EscapeDataString(Query);
        using HttpResponseMessage response = await http.GetAsync(new Uri("/openehr/v1/query/" + path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = JsonDocument.Parse(
            await response.Content.ReadAsByteArrayAsync(), new JsonDocumentOptions { MaxDepth = 256 });
        body.RootElement.GetProperty("rows").EnumerateArray().Select(row => row.EnumerateArray().ShouldHaveSingleItem().GetRawText())
            .ShouldBe([Readable, unreadable]);
    }

    private static FixedAqlExecutor Returning(params string[] cells) => new(new AqlExecutionResult.Rows(
        [new AqlResultColumn("c", null)],
        [.. cells.Select(cell => (IReadOnlyList<object?>)[AqlJsonObject.Create(Encoding.UTF8.GetBytes(cell))])]));

    private static string Nested(int levels) =>
        string.Concat(Enumerable.Repeat("{\"a\":", levels - 1)) + "{}" + new string('}', levels - 1);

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
