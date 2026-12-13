// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application.Templates;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// F84: <c>GET /definition/template/adl1.4/{template_id}</c> refuses a template id longer than
/// <c>OpenEhr:Application:TemplateIdMaxUtf8Bytes</c> (default 256) UTF-8 bytes before it reaches Medino, the same bound
/// template upload enforces. The budget is counted in bytes, not characters.
/// </summary>
public sealed class TemplateIdBudgetTests
{
    private const string Base = "/openehr/v1";
    private const string Exceeded = "template_id exceeds 256 UTF-8 bytes.";
    private const string ConfiguredBound = "40";
    private const string ConfiguredExceeded = "template_id exceeds 40 UTF-8 bytes.";
    private const string UploadTooLong = "The template id is longer than the server accepts.";
    private const string Evaluation = "minimal_evaluation.opt";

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

    // Ids at and one byte over the configured 40-byte bound, in one-byte and two-byte characters.
    public static TheoryData<string> AtConfiguredBound => new()
    {
        new string('t', 40),
        new string('\u00e9', 20),
    };

    public static TheoryData<string> OverConfiguredBound => new()
    {
        new string('t', 41),
        new string('\u00e9', 20) + "a",
    };

    public static TheoryData<string, string> AtAndOverConfiguredBound => new()
    {
        { new string('t', 40), new string('t', 41) },
        { new string('\u00e9', 20), new string('\u00e9', 20) + "a" },
    };

    [Theory]
    [MemberData(nameof(OverConfiguredBound))]
    public async Task GivenAConfiguredTemplateIdBound_WhenReadWithAnIdOverIt_Then400NamingTheBoundAndNothingIsSent(string templateId)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = ConfiguredFactory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync(Base, templateId);

        string body = await response.Content.ReadAsStringAsync();
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([ConfiguredExceeded]);
        body.ShouldNotContain(templateId[..8]);
        requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(AtConfiguredBound))]
    public async Task GivenAConfiguredTemplateIdBound_WhenReadWithAnIdAtIt_ThenTheQueryIsSentAndAnUnknownIdIs404(string templateId)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = ConfiguredFactory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync(Base, templateId);

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldNotBeNullOrEmpty();
        requests.ShouldHaveSingleItem().ShouldBeOfType<GetTemplateQuery>().TemplateId.ShouldBe(templateId);
    }

    // Upload and read share the one configured bound, so a template upload accepts is readable and one it refuses
    // cannot be asked for either.
    [Theory]
    [MemberData(nameof(AtAndOverConfiguredBound))]
    public async Task GivenAConfiguredTemplateIdBound_WhenTemplatesAtAndOverItAreUploadedAndRead_ThenUploadAndReadAgree(string atBound, string overBound)
    {
        await using OpenEhrFactory factory = ConfiguredFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage uploadAt = await client.UploadAsync(Base, OptWithTemplateId(atBound));
        using HttpResponseMessage readAt = await client.GetTemplateAsync(Base, atBound);
        using HttpResponseMessage uploadOver = await client.UploadAsync(Base, OptWithTemplateId(overBound));
        using HttpResponseMessage readOver = await client.GetTemplateAsync(Base, overBound);

        uploadAt.StatusCode.ShouldBe(System.Net.HttpStatusCode.Created);
        readAt.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        (string uploadMessage, IReadOnlyList<string> uploadErrors) = await uploadOver.ShouldBeOpenEhrErrorWithItemsAsync(400);
        uploadMessage.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        uploadErrors.ShouldBe([UploadTooLong]);
        (string readMessage, IReadOnlyList<string> readErrors) = await readOver.ShouldBeOpenEhrErrorWithItemsAsync(400);
        readMessage.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        readErrors.ShouldBe([ConfiguredExceeded]);
    }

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

    private static OpenEhrFactory ConfiguredFactory() =>
        OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Application:TemplateIdMaxUtf8Bytes", ConfiguredBound);

    // The vendored minimal evaluation OPT with its template id (the OPT's and its definition's) replaced.
    private static byte[] OptWithTemplateId(string templateId) =>
        Encoding.UTF8.GetBytes(Templates.Text(Evaluation).Replace(Templates.MinimalEvaluationId, templateId, StringComparison.Ordinal));
}
