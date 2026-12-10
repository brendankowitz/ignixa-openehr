// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application.Templates;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// F84: <c>GET /definition/template/adl1.4/{template_id}</c> refuses a template id longer than 256 UTF-8 bytes before it
/// reaches Medino. The budget is counted in bytes, not characters.
/// </summary>
public sealed class TemplateIdBudgetTests
{
    private const string Base = "/openehr/v1";
    private const string Exceeded = "template_id exceeds 256 UTF-8 bytes.";

    public static TheoryData<string> WithinBudget => new()
    {
        new string('t', 256),
        new string('\u00e9', 128),
        new string('\u20ac', 85) + "a",
    };

    public static TheoryData<string> OverBudget => new()
    {
        new string('t', 257),
        new string('\u00e9', 129),
        new string('\u20ac', 86),
    };

    [Theory]
    [MemberData(nameof(WithinBudget))]
    public async Task GivenATemplateIdOfAtMost256Utf8Bytes_WhenRead_ThenTheQueryIsSentAndAnUnknownIdIs404(string templateId)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync(Base, templateId);

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldNotBeNullOrEmpty();
        requests.ShouldHaveSingleItem().ShouldBeOfType<GetTemplateQuery>().TemplateId.ShouldBe(templateId);
    }

    [Theory]
    [MemberData(nameof(OverBudget))]
    public async Task GivenATemplateIdOfMoreThan256Utf8Bytes_WhenRead_Then400WithoutTheIdAndNothingIsSent(string templateId)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync(Base, templateId);

        string body = await response.Content.ReadAsStringAsync();
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([Exceeded]);
        body.ShouldNotContain(templateId[..8]);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUploadedTemplate_WhenReadByItsId_ThenTheBudgetDoesNotGetInTheWay()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await client.GetTemplateAsync(Base, Templates.MinimalEvaluationId);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
    }
}
