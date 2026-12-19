// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// A refused AQL query through the client. The server's only refusal path today, an executor that cannot run one query, names
/// no unsupported feature, so <see cref="OpenEhrApiException.UnsupportedFeature"/> is null on the real 400.
/// </summary>
public sealed class UnsupportedAqlRoundTripTests
{
    [Fact]
    public async Task GivenAnExecutorThatRefusesTheQuery_WhenAdHocAqlIsExecuted_Then400IsRejectedWithNoUnsupportedFeature()
    {
        FixedAqlExecutor executor = new(new AqlExecutionResult.NotSupported("This reason is not for callers."));
        await using WebFactory factory = ClientHosts.WithAql(executor);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e/ehr_id/value FROM EHR e")));

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        refused.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        refused.ServerMessage.ShouldBe("The request is not valid.");
        refused.Errors.Select(error => error.Message).ShouldBe(["The AQL query uses a construct, value or result size this server cannot execute."]);
        refused.UnsupportedFeature.ShouldBeNull();
        executor.Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAnExecutorThatRefusesTheQuery_WhenAStoredQueryIsExecuted_Then400IsRejectedWithNoUnsupportedFeature()
    {
        FixedAqlExecutor executor = new(new AqlExecutionResult.NotSupported("This reason is not for callers."));
        await using WebFactory factory = ClientHosts.WithAql(executor);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.StoreQueryAsync("org.example::refused", "SELECT e/ehr_id/value FROM EHR e", "1.0.0");

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("org.example::refused") { Version = "1.0.0" }));

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        refused.UnsupportedFeature.ShouldBeNull();
    }
}
