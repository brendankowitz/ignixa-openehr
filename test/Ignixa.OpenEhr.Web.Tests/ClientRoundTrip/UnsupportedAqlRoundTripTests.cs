// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// A refused AQL query through the client: <see cref="OpenEhrApiException.UnsupportedFeature"/> is the feature the executor
/// made public, and null for any other refusal, including a result above the store's limit.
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAnExecutorThatNamesAPublicFeature_WhenTheQueryIsExecuted_ThenTheClientReportsIt(bool stored)
    {
        OpenEhrApiException refused = await RefusedAsync(
            new AqlExecutionResult.NotSupported("This reason is not for callers.") { Feature = AqlFeature.OrderBy, IsFeaturePublic = true }, stored);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        refused.Errors.Select(error => error.Message).ShouldBe(["The AQL query uses a construct, value or result size this server cannot execute."]);
        refused.UnsupportedFeature.ShouldBe("OrderBy");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAResultAboveTheStoresLimit_WhenTheQueryIsExecuted_ThenTheClientReportsTheLimitSentence(bool stored)
    {
        OpenEhrApiException refused = await RefusedAsync(
            new AqlExecutionResult.NotSupported("This reason is not for callers.") { IsResultLimit = true }, stored);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        refused.Errors.Select(error => error.Message).ShouldBe(
            ["The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch."]);
        refused.UnsupportedFeature.ShouldBeNull();
    }

    private static async Task<OpenEhrApiException> RefusedAsync(AqlExecutionResult result, bool stored)
    {
        const string Query = "SELECT e/ehr_id/value FROM EHR e";
        await using WebFactory factory = ClientHosts.WithAql(new FixedAqlExecutor(result));
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        if (!stored)
        {
            return await Should.ThrowAsync<OpenEhrApiException>(() => client.ExecuteAqlAsync(new OpenEhrAqlQuery(Query)));
        }

        await client.StoreQueryAsync("org.example::refused", Query, "1.0.0");
        return await Should.ThrowAsync<OpenEhrApiException>(
            () => client.ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("org.example::refused") { Version = "1.0.0" }));
    }
}
