// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// <see cref="GetWebTemplateQuery"/> generates the web template of the tenant's current revision of a template on every
/// request: tenants never see each other's templates, a replacement, deletion or re-addition is reflected at once, and a
/// template that cannot be expressed is a fixed <see cref="OpenEhrProblem.Unprocessable"/>.
/// </summary>
public sealed class GetWebTemplateHandlerTests
{
    private const string TemplateId = "ignixa_webtemplate.en.v1";
    private const string Persistent = "431";
    private const string Event = "433";
    private const string NotExpressible = "The template cannot be expressed as a web template.";

    private static readonly TenantId TenantA = ApplicationHarness.TenantA;
    private static readonly TenantId TenantB = ApplicationHarness.TenantB;

    // The test template constrains the composition category to event (433); the variants differ only in that code, which a
    // web template lists as its only coded input.
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Revised = OptText.ReplaceFirst(Original, $"<code_list>{Event}</code_list>", $"<code_list>{Persistent}</code_list>");

    private readonly ApplicationHarness _app = new();
    private readonly GetWebTemplateHandler _handler;

    public GetWebTemplateHandlerTests()
    {
        _handler = new GetWebTemplateHandler(_app.Templates);
    }

    [Fact]
    public async Task GivenAProvisionedTemplate_WhenItsWebTemplateIsRequested_ThenTheDocumentIsItsWebTemplateJson()
    {
        await UploadAsync(TenantA, Original);

        WebTemplateDocument document = (await QueryAsync(TenantA, TemplateId)).Value;

        document.MediaType.ShouldBe("application/openehr.wt+json");
        string expected = WebTemplateJson.Serialize(WebTemplateGenerator.Generate(TemplateCatalog.Parse(Original)));
        Encoding.UTF8.GetString(document.Content.Span).ShouldBe(expected);
        document.Content.Span[0].ShouldBe((byte)'{');
        Encoding.UTF8.GetString(document.Content.Span).ShouldContain($"\"templateId\":\"{TemplateId}\"");
        document.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateWhoseWebTemplateHasWarnings_WhenItIsRequested_ThenTheWarningsAreCountedByCodeWithoutTheirTextOrPaths()
    {
        await UploadAsync(TenantA, OptText.TemplateWithWarnings(TemplateId, 3));

        WebTemplateDocument document = (await QueryAsync(TenantA, TemplateId)).Value;

        document.Warnings.ShouldBe([new SdtWarningCount("unaddressable-children", 3)]);
    }

    [Fact]
    public async Task GivenATemplateWithMoreWarningsThanTheGeneratorRecords_WhenItIsRequested_ThenTheCountsAreThoseRecordedAndTheTruncationIsCounted()
    {
        // The generator's own warning for the missing language, then the parser's most warnings, each copied to the web
        // template: one more than the generator records, so its last recorded warning is the truncation's.
        string withWarnings = OptText.TemplateWithWarnings(TemplateId, 1_024);
        int languageStart = withWarnings.IndexOf("<language>", StringComparison.Ordinal);
        int languageEnd = withWarnings.IndexOf("</language>", StringComparison.Ordinal) + "</language>".Length;
        string withoutLanguage = string.Concat(withWarnings.AsSpan(0, languageStart), withWarnings.AsSpan(languageEnd));
        await UploadAsync(TenantA, withoutLanguage);

        WebTemplateDocument document = (await QueryAsync(TenantA, TemplateId)).Value;

        document.Warnings.ShouldBe(
            [
                new SdtWarningCount("unaddressable-children", 1_023),
                new SdtWarningCount("no-template-language", 1),
                new SdtWarningCount("diagnostic-limit", 1),
            ]);
    }

    [Fact]
    public void GivenWebTemplateWarningsOfKnownAndUnknownCodes_WhenCounted_ThenEachKnownCodeIsCountedInItsOrderAndTheRestAsOther()
    {
        WebTemplateIssue[] issues =
        [
            new("/secret/path", "secret-parser-code", "secret message"),
            new("/a", "unrepresented-constraint", "m"),
            new("/b", "missing-term", "m"),
            new("/c", "unrepresented-constraint", "m"),
            new("/", "another-parser-code", "m"),
            new("/", "unaddressable-children", "m"),
            new("/", "unapplied-template-constraint", "m"),
            new("/", "no-template-language", "m"),
            new("/d", "duplicate-term-binding", "m"),
            new("/e", "unrecognised-code-reference", "m"),
            new("/", "diagnostic-limit", "m"),
        ];

        SdtWarningCount.OfWebTemplate(issues).ShouldBe(
            [
                new SdtWarningCount("unaddressable-children", 1),
                new SdtWarningCount("unapplied-template-constraint", 1),
                new SdtWarningCount("no-template-language", 1),
                new SdtWarningCount("missing-term", 1),
                new SdtWarningCount("duplicate-term-binding", 1),
                new SdtWarningCount("unrecognised-code-reference", 1),
                new SdtWarningCount("unrepresented-constraint", 2),
                new SdtWarningCount("diagnostic-limit", 1),
                new SdtWarningCount(SdtWarningCount.Other, 2),
            ]);
        SdtWarningCount.WebTemplateCodes.Length.ShouldBe(8);
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenantsWithDifferentText_WhenEachRequestsIt_ThenEachGetsItsOwn()
    {
        await UploadAsync(TenantA, Original);
        await UploadAsync(TenantB, Revised);

        string inA = TextOf((await QueryAsync(TenantA, TemplateId)).Value);
        string inB = TextOf((await QueryAsync(TenantB, TemplateId)).Value);

        inA.ShouldContain($"\"{Event}\"");
        inA.ShouldNotContain($"\"{Persistent}\"");
        inB.ShouldContain($"\"{Persistent}\"");
        inB.ShouldNotContain($"\"{Event}\"");
    }

    [Fact]
    public async Task GivenATemplateOnlyOneTenantHas_WhenTheOtherRequestsIt_ThenItIsNotFound()
    {
        await UploadAsync(TenantA, Original);
        (await QueryAsync(TenantA, TemplateId)).IsSuccess.ShouldBeTrue();

        (await QueryAsync(TenantB, TemplateId)).Problem.ShouldBe(new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate));
    }

    [Theory]
    [InlineData("no_such_template.en.v1")]
    [InlineData("IGNIXA_WEBTEMPLATE.EN.V1")]
    [InlineData("ignixa_webtemplate.en.v1 ")]
    [InlineData("ignixa_webtemplate")]
    [InlineData("")]
    public async Task GivenATemplateIdThatIsNotExactlyAProvisionedOne_WhenItsWebTemplateIsRequested_ThenItIsNotFoundWithoutRepeatingTheId(string templateId)
    {
        await UploadAsync(TenantA, Original);

        OpenEhrResult<WebTemplateDocument> result = await QueryAsync(TenantA, templateId);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The tenant has no template with this template id."));
    }

    [Fact]
    public async Task GivenAReplacedTemplate_WhenItsWebTemplateIsRequestedAgain_ThenItReflectsTheNewRevision()
    {
        await UploadAsync(TenantA, Original);
        TextOf((await QueryAsync(TenantA, TemplateId)).Value).ShouldContain($"\"{Event}\"");

        (await ReplaceHandler().HandleAsync(new ReplaceTemplateCommand(TenantA, TemplateId, Revised), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        string after = TextOf((await QueryAsync(TenantA, TemplateId)).Value);
        after.ShouldContain($"\"{Persistent}\"");
        after.ShouldNotContain($"\"{Event}\"");
    }

    [Fact]
    public async Task GivenADeletedTemplate_WhenItsWebTemplateIsRequested_ThenItIsNotFoundAndWhenReAddedItIsFoundAgain()
    {
        await UploadAsync(TenantA, Original);
        (await QueryAsync(TenantA, TemplateId)).IsSuccess.ShouldBeTrue();

        (await DeleteHandler().HandleAsync(new DeleteTemplateCommand(TenantA, TemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await QueryAsync(TenantA, TemplateId)).Problem.ShouldBe(new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate));

        await UploadAsync(TenantA, Revised);
        string readded = TextOf((await QueryAsync(TenantA, TemplateId)).Value);
        readded.ShouldContain($"\"{Persistent}\"");
        readded.ShouldNotContain($"\"{Event}\"");
    }

    [Fact]
    public async Task GivenATemplateThatCannotBeExpressed_WhenItsWebTemplateIsRequested_ThenItIsUnprocessableWithAFixedMessage()
    {
        await UploadAsync(TenantA, NodeIdThatIsNoPathPredicate(TemplateId));

        OpenEhrResult<WebTemplateDocument> result = await QueryAsync(TenantA, TemplateId);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotExpressible]);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenItsWebTemplateIsRequested_ThenItIsCanceled()
    {
        await UploadAsync(TenantA, Original);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(new GetWebTemplateQuery(TenantA, TemplateId), source.Token));
    }

    [Fact]
    public async Task GivenATokenCanceledJustAfterTheTemplateIsFound_WhenItsWebTemplateIsRequested_ThenItIsCanceledNotSucceeded()
    {
        await UploadAsync(TenantA, Original);

        await Should.ThrowAsync<OperationCanceledException>(() => RequestWithTokenCanceledAfterLookupAsync());
    }

    [Fact]
    public async Task GivenATokenCanceledJustAfterTheTemplateIsFound_WhenItCannotBeExpressed_ThenItIsCanceledNotUnprocessable()
    {
        await UploadAsync(TenantA, NodeIdThatIsNoPathPredicate(TemplateId));

        await Should.ThrowAsync<OperationCanceledException>(() => RequestWithTokenCanceledAfterLookupAsync());
    }

    // The store read is held until the handler is awaiting the lookup, so the lookup cannot finish first. The handler then
    // resumes through the caller's synchronization context, which cancels the token as it is resumed: after the lookup
    // and before anything is generated.
    private async Task<OpenEhrResult<WebTemplateDocument>> RequestWithTokenCanceledAfterLookupAsync()
    {
        using var source = new CancellationTokenSource();
        var readMayFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new CountingTemplateStore(_app.Store);
        store.HoldReads(TenantA, readMayFinish.Task);
        var handler = new GetWebTemplateHandler(new TemplateCatalog(store, _app.Options));
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new CancelingSynchronizationContext(source));
        Task<OpenEhrResult<WebTemplateDocument>> pending;
        try
        {
            // The handler returns here only once it is suspended on the lookup, which cannot be complete while the read is
            // held, so its continuation is registered with the context above before the read is let go.
            pending = handler.HandleAsync(new GetWebTemplateQuery(TenantA, TemplateId), source.Token);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        pending.IsCompleted.ShouldBeFalse();
        readMayFinish.SetResult();
        return await pending;
    }

    private sealed class CancelingSynchronizationContext(CancellationTokenSource source) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            source.Cancel();
            d(state);
        }
    }

    [Fact]
    public async Task GivenAColdLoadStillReading_WhenTheTokenIsCanceled_ThenTheRequestIsCanceledAndALaterOneStillSucceeds()
    {
        var gate = new TaskCompletionSource();
        await UploadAsync(TenantA, Original);
        var counting = new CountingTemplateStore(_app.Store);
        counting.HoldReads(TenantA, gate.Task);
        var handler = new GetWebTemplateHandler(new TemplateCatalog(counting, _app.Options));
        using var source = new CancellationTokenSource();

        Task<OpenEhrResult<WebTemplateDocument>> canceled = handler.HandleAsync(new GetWebTemplateQuery(TenantA, TemplateId), source.Token);
        await source.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => canceled);
        gate.SetResult();

        OpenEhrResult<WebTemplateDocument> later = await handler.HandleAsync(new GetWebTemplateQuery(TenantA, TemplateId), CancellationToken.None);

        TextOf(later.Value).ShouldContain($"\"{Event}\"");
    }

    [Fact]
    public async Task GivenAColdCatalog_WhenManyRequestsRunConcurrently_ThenEveryOneGetsTheSameDocumentFromOneStoreRead()
    {
        await UploadAsync(TenantA, Original);
        var counting = new CountingTemplateStore(_app.Store);
        var handler = new GetWebTemplateHandler(new TemplateCatalog(counting, _app.Options));

        OpenEhrResult<WebTemplateDocument>[] results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ =>
            Task.Run(() => handler.HandleAsync(new GetWebTemplateQuery(TenantA, TemplateId), CancellationToken.None))));

        string[] texts = [.. results.Select(r => TextOf(r.Value))];
        texts.Distinct().Count().ShouldBe(1);
        texts[0].ShouldContain($"\"{Event}\"");
        counting.ReadsOf(TemplateId).ShouldBe(1);
    }

    [Fact]
    public async Task GivenTwoRequestsForOneTemplate_WhenBothAreServed_ThenEachHasItsOwnBuffer()
    {
        await UploadAsync(TenantA, Original);

        WebTemplateDocument first = (await QueryAsync(TenantA, TemplateId)).Value;
        WebTemplateDocument second = (await QueryAsync(TenantA, TemplateId)).Value;

        first.ShouldNotBeSameAs(second);
        first.Content.Span.SequenceEqual(second.Content.Span).ShouldBeTrue();
        first.Content.Equals(second.Content).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenADefaultTenant_WhenItsWebTemplateIsRequested_ThenItIsAProgrammerErrorBeforeAnythingIsRead()
    {
        var counting = new CountingTemplateStore(_app.Store);
        var handler = new GetWebTemplateHandler(new TemplateCatalog(counting, _app.Options));

        await Should.ThrowAsync<ArgumentException>(() => handler.HandleAsync(new GetWebTemplateQuery(default, TemplateId), CancellationToken.None));

        counting.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoTemplateId_WhenItsWebTemplateIsRequested_ThenItIsAProgrammerError()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(new GetWebTemplateQuery(TenantA, null!), CancellationToken.None));
    }

    private static string TextOf(WebTemplateDocument document) => Encoding.UTF8.GetString(document.Content.Span);

    // A COMPOSITION content SECTION whose node id cannot be written as an aqlPath predicate: the generator refuses it.
    private static string NodeIdThatIsNoPathPredicate(string templateId) =>
        OptText.TestTemplate(
            templateId,
            $"<attributes xsi:type=\"C_MULTIPLE_ATTRIBUTE\"><rm_attribute_name>content</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence>"
            + $"<cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique><interval>{OptText.Interval(0, 1)}</interval></cardinality>"
            + $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>SECTION</rm_type_name><occurrences>{OptText.Interval(0, 1)}</occurrences>"
            + "<node_id>at0009]/x[</node_id></children></attributes>");

    private Task<OpenEhrResult<WebTemplateDocument>> QueryAsync(TenantId tenantId, string templateId) =>
        _handler.HandleAsync(new GetWebTemplateQuery(tenantId, templateId), CancellationToken.None);

    private async Task UploadAsync(TenantId tenantId, string optXml) =>
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(tenantId, optXml), CancellationToken.None)).IsSuccess.ShouldBeTrue();

    private ReplaceTemplateHandler ReplaceHandler() => new(_app.Store, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options);

    private DeleteTemplateHandler DeleteHandler() => new(_app.Store, _app.UnitOfWork, _app.Templates);
}
