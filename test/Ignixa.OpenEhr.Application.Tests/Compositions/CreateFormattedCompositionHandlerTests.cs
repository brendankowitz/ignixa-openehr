// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// <see cref="CreateFormattedCompositionCommand"/>: a FLAT or STRUCTURED body is decoded against the web template of the
/// template the request names, committed as canonical RM like any composition, and the requested representation is
/// rendered from the committed copy, with its server-assigned uid, before the commit. Refusals are fixed sentences with an
/// allowlisted code, never the body's keys, values or the template id.
/// </summary>
public sealed class CreateFormattedCompositionHandlerTests
{
    private const string FlatMediaType = "application/openehr.wt.flat+json";
    private const string StructuredMediaType = "application/openehr.wt.structured+json";

    private readonly FormattedCompositionFixture _fixture = new();

    [Fact]
    public async Task GivenAFlatBody_WhenCreatedWithCanonicalJsonOutput_ThenVersionOneIsCommittedAndTheDocumentIsTheStoredComposition()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.CanonicalJson())).Value;

        view.Version.Uid.TrunkVersion.ShouldBe(1);
        Composition stored = await ReadStoredAsync(ehr, view.Version);
        stored.Uid.ShouldNotBeNull().Value.ShouldBe(view.Version.Uid.Value);
        stored.Name.ShouldNotBeNull().Value.ShouldBe("Test composition");
        stored.ArchetypeDetails!.TemplateId!.Value.ShouldBe(SdtTemplateId);
        stored.Context.ShouldNotBeNull().StartTime.ShouldNotBeNull().Value.ShouldBe(StartTime);
        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/json");
        Encoding.UTF8.GetString(document.Content.Span).ShouldBe(OpenEhrJson.Serialize(stored));
        view.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFlatBody_WhenCreatedWithFlatOutput_ThenTheDocumentIsTheCommittedCompositionInFlatWithItsUid()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat())).Value;

        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe(FlatMediaType);
        using JsonDocument flat = JsonDocument.Parse(document.Content);
        flat.RootElement.GetProperty($"{SdtTemplateId}/_uid").GetString().ShouldBe(view.Version.Uid.Value);
        flat.RootElement.GetProperty($"{SdtTemplateId}/_name").GetString().ShouldBe("Test composition");
        flat.RootElement.GetProperty($"{SdtTemplateId}/context/start_time").GetString().ShouldBe(StartTime);
    }

    [Fact]
    public async Task GivenAStructuredBody_WhenCreatedWithStructuredOutput_ThenTheDocumentIsTheCommittedCompositionInStructured()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, StructuredBody("Structured"), new CompositionOutput.Structured())).Value;

        (await ReadStoredAsync(ehr, view.Version)).Name.ShouldNotBeNull().Value.ShouldBe("Structured");
        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe(StructuredMediaType);
        using JsonDocument structured = JsonDocument.Parse(document.Content);
        JsonElement root = structured.RootElement.GetProperty(SdtTemplateId);
        root.GetProperty("_uid")[0].GetString().ShouldBe(view.Version.Uid.Value);
        root.GetProperty("_name")[0].GetString().ShouldBe("Structured");
    }

    [Fact]
    public async Task GivenAStructuredBody_WhenCreatedWithFlatOutput_ThenInputAndOutputShapesAreIndependent()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, StructuredBody(), new CompositionOutput.Flat())).Value;

        view.Document.ShouldNotBeNull().MediaType.ShouldBe(FlatMediaType);
        using JsonDocument flat = JsonDocument.Parse(view.Document.Content);
        flat.RootElement.GetProperty($"{SdtTemplateId}/_uid").GetString().ShouldBe(view.Version.Uid.Value);
    }

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V1)]
    [InlineData(OpenEhrXmlNamespace.V2)]
    public async Task GivenAFlatBody_WhenCreatedWithCanonicalXmlOutput_ThenTheDocumentIsTheStoredCompositionInThatNamespace(OpenEhrXmlNamespace ns)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.CanonicalXml(ns))).Value;

        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/xml");
        document.Content.ToArray().ShouldBe(OpenEhrXml.SerializeToUtf8Bytes(await ReadStoredAsync(ehr, view.Version), ns));
    }

    [Fact]
    public async Task GivenNoOutput_WhenCreated_ThenThereIsNoDocument()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        FormattedCompositionView view = (await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.None())).Value;

        view.Document.ShouldBeNull();
        view.Version.Data.ShouldBeOfType<Composition>().Uid!.Value.ShouldBe(view.Version.Uid.Value);
    }

    [Fact]
    public async Task GivenABodyCompletedFromTheContext_WhenCreated_ThenTheCodecClockIsOneReadOfTheInjectedClockAndTheWarningIsCounted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var clock = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero), TimeSpan.FromMinutes(1));
        CreateFormattedCompositionHandler handler = _fixture.CreateHandler(time: clock);

        FormattedCompositionView view = (await handler.HandleAsync(
            Command(ehr, FlatBody(MinimalFlatFields()), new CompositionOutput.None()), CancellationToken.None)).Value;

        Composition stored = await ReadStoredAsync(ehr, view.Version);
        stored.Category.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("433");
        EventContext context = stored.Context.ShouldNotBeNull();
        context.Setting.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("238");
        DateTimeOffset.Parse(context.StartTime.ShouldNotBeNull().Value.ShouldNotBeNull(), System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(clock.First);
        view.Version.TimeCommitted.ShouldBeGreaterThan(clock.First);
        view.Warnings.ShouldBe([new SdtWarningCount("defaulted-time", 1)]);
    }

    [Fact]
    public async Task GivenAnUnknownKey_WhenCreated_ThenInvalidWithAFixedSentenceThatQuotesNoKeyOrValueAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> fields = FlatFields();
        fields[$"{SdtTemplateId}/secret_key_text"] = "secret value text";
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, FlatBody(fields), new CompositionOutput.Flat());

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldEndWith("(unknown-key)");
        ShouldNotEcho(error, "secret_key_text", "secret value text", SdtTemplateId);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData("{\"ctx/language\":\"en\",\"ctx/language\":\"de\"}", "(duplicate-field)")]
    [InlineData("{\"secret_root/secret_key\":\"x\"}", "(unknown-root)")]
    [InlineData("[\"secret\"]", "(invalid-shape)")]
    [InlineData("{\"ctx/secret_context\":\"x\"}", "(unknown-context)")]
    public async Task GivenABodyTheFormatRefusesAsMalformed_WhenCreated_ThenInvalidWithItsCode(string json, string code)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, RawFlatBody(json), new CompositionOutput.None());

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem();
        error.ShouldEndWith(code);
        ShouldNotEcho(error, "secret", "\"de\"");
    }

    [Theory]
    [InlineData("{\"ctx/language\":")]
    [InlineData("")]
    [InlineData("{\"secret\":1} trailing")]
    public async Task GivenABodyThatIsNotWellFormedJson_WhenCreated_ThenInvalidWithAFixedSentence(string json)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, RawFlatBody(json), new CompositionOutput.None());

        result.Problem.ShouldBe(new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]), new InvalidComparer());
    }

    [Theory]
    [InlineData("composer|na~me", "Test composer")]
    [InlineData("_name", "Test~composition")]
    [InlineData("_name", "Test composition~")]
    public async Task GivenABodyThatIsNotValidUtf8InAFieldNameOrAValue_WhenCreated_ThenInvalidWithTheMalformedJsonSentence(string field, string value)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> fields = FlatFields();
        fields.Remove($"{SdtTemplateId}/{field.Replace("~", string.Empty, StringComparison.Ordinal)}");
        fields[$"{SdtTemplateId}/{field}"] = value;
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(fields);

        // The marker becomes a lone continuation byte, or (at the end of a value) a lead byte its string ends after.
        int marker = Array.IndexOf(utf8, (byte)'~');
        utf8[marker] = value.EndsWith('~', StringComparison.Ordinal) ? (byte)0xC3 : (byte)0x80;
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(
            ehr, new SdtBody(SdtTemplateId, SdtShape.Flat, utf8), new CompositionOutput.None());

        result.Problem.ShouldBe(new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]), new InvalidComparer());
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenABodyOverTheByteLimitAndACostlyAudit_WhenCreated_ThenMalformedBodyWithoutResolvingTheAudit()
    {
        // Resolving the audit copies its 1 Mi-character description through canonical JSON, several MiB; the body's size is
        // refused first, so the costly audit allocates no more than an empty one.
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var oversized = new SdtBody(SdtTemplateId, SdtShape.Flat, new byte[ParsedSdtBody.MaxBytes + 1]);
        CreateFormattedCompositionHandler handler = _fixture.CreateHandler();
        CreateFormattedCompositionCommand plain = Command(ehr, oversized, new CompositionOutput.None());
        CreateFormattedCompositionCommand costly = plain with { Audit = CostlyAudit(1024 * 1024) };
        _ = await handler.HandleAsync(plain, CancellationToken.None);

        (_, long plainBytes) = await AllocatedAsync(() => handler.HandleAsync(plain, CancellationToken.None));
        (OpenEhrResult<FormattedCompositionView> result, long costlyBytes) = await AllocatedAsync(() => handler.HandleAsync(costly, CancellationToken.None));

        result.Problem.ShouldBe(new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]), new InvalidComparer());
        (costlyBytes - plainBytes).ShouldBeLessThan(64 * 1024);
    }

    [Fact]
    public async Task GivenABodyNestedDeeperThanTheLimit_WhenCreated_ThenInvalidBeforeAnyTemplateIsRead()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        string json = string.Concat(Enumerable.Repeat("[", 129)) + string.Concat(Enumerable.Repeat("]", 129));

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, RawFlatBody(json, "no_such_template.en.v1"), new CompositionOutput.None());

        result.Problem.ShouldBe(new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]), new InvalidComparer());
    }

    [Fact]
    public async Task GivenABodyNestedExactlyToTheLimit_WhenCreated_ThenItIsParsedAndTheFormatJudgesIt()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        string json = string.Concat(Enumerable.Repeat("[", 128)) + string.Concat(Enumerable.Repeat("]", 128));

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, RawFlatBody(json), new CompositionOutput.None());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem().ShouldEndWith("(invalid-shape)");
    }

    [Fact]
    public async Task GivenAValueTheTemplateRefuses_WhenCreated_ThenUnprocessableWithItsCodeAndNoValue()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> fields = FlatFields();
        fields[$"{SdtTemplateId}/context/start_time"] = "secret not a time";

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, FlatBody(fields), new CompositionOutput.None());

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        error.ShouldEndWith("(invalid-value)");
        ShouldNotEcho(error, "secret", "start_time");
    }

    [Fact]
    public async Task GivenATemplateIdTheTenantDoesNotHave_WhenCreated_ThenUnprocessableWithoutTheId()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(
            ehr, FlatBody(FlatFields(), "secret_template.en.v1"), new CompositionOutput.None());

        result.Problem.ShouldBe(new OpenEhrProblem.Unprocessable([SdtRefusals.UnknownTemplate]), new UnprocessableComparer());
        ShouldNotEcho(SdtRefusals.UnknownTemplate, "secret_template");
    }

    [Fact]
    public async Task GivenACompositionItsTemplateRefuses_WhenCreated_ThenTheTemplateCheckFindingIsUnprocessable()
    {
        // The decoded composition has no uid, but this revision of the template prohibits the uid the commit assigns.
        string breaking = OptText.TestTemplate(
            SdtTemplateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{OptText.Interval(0, 0)}</existence></attributes>");
        EhrView ehr = await _fixture.ProvisionAsync(breaking);

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem().ShouldEndWith("(existence)");
    }

    [Fact]
    public async Task GivenACompositionTheRequestedFormatCannotWrite_WhenCreated_ThenNotAcceptableAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = _fixture.App.UnitOfWork.Commits.Count;
        var refusing = new RefusingWriteFlatFormat();

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(flat: refusing).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRenderable));
        refusing.Writes.ShouldBe(1);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenACompositionCanonicalXmlCannotCarry_WhenCreatedWithXmlOutput_ThenNotAcceptableAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        Dictionary<string, string> fields = FlatFields();
        fields[$"{SdtTemplateId}/composer|name"] = "Composer \u0001";
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, FlatBody(fields), new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2));

        result.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRenderable));
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenABodyThatDecodesToACompositionNamingAnotherTemplate_WhenCreated_ThenUnprocessableWithNoSecondLookupAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var store = new CountingTemplateStore(_fixture.App.Store);
        var templates = new TemplateCatalog(store, _fixture.App.Options);
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(
            flat: new RenamingTemplateFlatFormat("secret_other.en.v1"), templates: templates).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.Unprocessable([SdtRefusals.OtherTemplate]), new UnprocessableComparer());
        store.Reads.ShouldBe([(Tenant, SdtTemplateId)]);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
        ShouldNotEcho(SdtRefusals.OtherTemplate, "secret_other", SdtTemplateId);
    }

    [Fact]
    public async Task GivenABodyWhoseCompositionsCanonicalJsonExceedsTheOutputCeiling_WhenCreated_ThenTheFixedContentRefusalAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var inflating = new InflatingFlatFormat(new SdtFormatOptions().MaxOutputBytes);
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(flat: inflating).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.Unprocessable([CanonicalSnapshot.TooLarge]), new UnprocessableComparer());
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenACompositionWhoseRootUidAloneIsTheOutputCeiling_WhenCreated_ThenTheUidIsNotCountedAndTheServerAssignsItsOwn()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        string clientUid = new('1', new SdtFormatOptions().MaxOutputBytes);
        var stamping = new AlteringFlatFormat(composition => composition.Uid = new HierObjectId { Value = clientUid });

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(flat: stamping).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        VersionView version = result.Value.Version;
        version.Uid.TrunkVersion.ShouldBe(1);
        (await ReadStoredAsync(ehr, version)).Uid.ShouldNotBeNull().Value.ShouldBe(version.Uid.Value);
    }

    [Fact]
    public async Task GivenACompositionWhoseNestedUidAloneIsTheOutputCeiling_WhenCreated_ThenTheUidIsCountedAndTheFixedContentRefusal()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        string nestedUid = new('1', new SdtFormatOptions().MaxOutputBytes);
        var nesting = new AlteringFlatFormat(composition => composition.Content =
            [new Section { ArchetypeNodeId = "at0001", Name = new DvText { Value = "Section" }, Uid = new HierObjectId { Value = nestedUid } }]);
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(flat: nesting).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.Unprocessable([CanonicalSnapshot.TooLarge]), new UnprocessableComparer());
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExist_WhenCreated_ThenEhrNotFound()
    {
        _ = await _fixture.ProvisionAsync(OptXml);

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, Guid.NewGuid(), FlatBody(FlatFields()), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>();
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExistAndAWriterThatRefuses_WhenCreated_ThenEhrNotFoundAndNothingIsRendered()
    {
        _ = await _fixture.ProvisionAsync(OptXml);
        var refusing = new RefusingWriteFlatFormat();

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(flat: refusing).HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, Guid.NewGuid(), FlatBody(FlatFields()), AuditInput.Empty, new CompositionOutput.Flat()),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>();
        refusing.Writes.ShouldBe(0);
    }

    [Fact]
    public async Task GivenTheCallersBytesChangedAfterTheCommandWasBuilt_WhenCreated_ThenTheBodyAsGivenIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(FlatFields("Original"));
        var body = new SdtBody(SdtTemplateId, SdtShape.Flat, utf8);
        Array.Clear(utf8);

        FormattedCompositionView view = (await CreateAsync(ehr, body, new CompositionOutput.None())).Value;

        (await ReadStoredAsync(ehr, view.Version)).Name.ShouldNotBeNull().Value.ShouldBe("Original");
    }

    [Fact]
    public async Task GivenACanceledToken_WhenCreated_ThenCanceledAndNothingIsCommitted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.CreateHandler().HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), new CancellationToken(canceled: true)));

        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenTheRequestCanceledDuringTheDecode_WhenCreated_ThenCanceledBeforeTheCommit()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = _fixture.App.UnitOfWork.Commits.Count;
        using var cancellation = new CancellationTokenSource();
        var canceling = new CancelingReadFlatFormat(cancellation);

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.CreateHandler(flat: canceling).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), cancellation.Token));

        canceling.Reads.ShouldBe(1);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenTheRequestCanceledAsTheCommandsClockIsReadAndAMalformedBody_WhenCreated_ThenCanceledRatherThanTheBodysRefusal()
    {
        // The clock is read once, just before the body is parsed: the parse's refusal is not answered to a canceled request.
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        using var cancellation = new CancellationTokenSource();
        var canceling = new CancelingTimeProvider(cancellation, _fixture.App.Time.GetUtcNow());

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.CreateHandler(time: canceling).HandleAsync(
            Command(ehr, RawFlatBody("{\"ctx/language\":"), new CompositionOutput.None()), cancellation.Token));

        canceling.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnOverlongTemplateId_WhenCreated_ThenInvalidBeforeTheBodyIsParsedOrAnyTemplateIsRead()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var store = new CountingTemplateStore(_fixture.App.Store);
        var overlong = new string('t', 100_000);
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        // Not JSON, so parsing the body first would be refused as malformed instead.
        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(templates: new TemplateCatalog(store, _fixture.App.Options))
            .HandleAsync(Command(ehr, RawFlatBody("not json", overlong), new CompositionOutput.None()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.Invalid([TemplateIdBound.TooLong]), new InvalidComparer());
        store.Reads.ShouldBeEmpty();
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(15, false)]
    public async Task GivenATemplateIdAtAndOneByteOverTheLimit_WhenCreated_ThenOnlyTheOneOverIsRefused(int limit, bool accepted)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        SdtTemplateId.Length.ShouldBe(16);
        _fixture.App.Options.TemplateIdMaxUtf8Bytes = limit;

        OpenEhrResult<FormattedCompositionView> result = await CreateAsync(ehr, FlatBody(FlatFields()), new CompositionOutput.None());

        if (accepted)
        {
            result.IsSuccess.ShouldBeTrue();
        }
        else
        {
            result.Problem.ShouldBe(new OpenEhrProblem.Invalid([TemplateIdBound.TooLong]), new InvalidComparer());
        }
    }

    private static void ShouldNotEcho(string text, params string[] submitted)
    {
        foreach (string value in submitted)
        {
            text.ShouldNotContain(value, Case.Insensitive);
        }
    }

    private static CreateFormattedCompositionCommand Command(EhrView ehr, SdtBody body, CompositionOutput output) =>
        new(Tenant, ehr.EhrId, body, AuditInput.Empty, output);

    private Task<OpenEhrResult<FormattedCompositionView>> CreateAsync(EhrView ehr, SdtBody body, CompositionOutput output) =>
        _fixture.CreateHandler().HandleAsync(Command(ehr, body, output), CancellationToken.None);

    private async Task<Composition> ReadStoredAsync(EhrView ehr, VersionView version)
    {
        VersionRecord stored = (await _fixture.App.Store.GetVersionAsync(Tenant, ehr.EhrId, version.Uid, CancellationToken.None)).ShouldNotBeNull();
        return stored.Data.ShouldBeOfType<Composition>();
    }

    private sealed class InvalidComparer : IEqualityComparer<OpenEhrProblem>
    {
        public bool Equals(OpenEhrProblem? x, OpenEhrProblem? y) =>
            x is OpenEhrProblem.Invalid a && y is OpenEhrProblem.Invalid b && a.Errors.SequenceEqual(b.Errors);

        public int GetHashCode(OpenEhrProblem obj) => 0;
    }

    private sealed class UnprocessableComparer : IEqualityComparer<OpenEhrProblem>
    {
        public bool Equals(OpenEhrProblem? x, OpenEhrProblem? y) =>
            x is OpenEhrProblem.Unprocessable a && y is OpenEhrProblem.Unprocessable b && a.Errors.SequenceEqual(b.Errors);

        public int GetHashCode(OpenEhrProblem obj) => 0;
    }

    /// <summary>A clock whose every read is one step later than the one before.</summary>
    private sealed class SteppingTimeProvider(DateTimeOffset first, TimeSpan step) : TimeProvider
    {
        private int _reads;

        public DateTimeOffset First { get; } = first;

        public override DateTimeOffset GetUtcNow() => First + (step * _reads++);
    }

    /// <summary>A clock that cancels the request when it is read, as a client abandoning the request at that moment could.</summary>
    private sealed class CancelingTimeProvider(CancellationTokenSource cancellation, DateTimeOffset now) : TimeProvider
    {
        public int Reads { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Reads++;
            cancellation.Cancel();
            return now;
        }
    }

    /// <summary>
    /// Reads FLAT, then gives the composition sections that all share one long name, so its canonical JSON is past
    /// <c>ceiling</c> while the graph stays small: as repeated template nodes naming one long, template-derived name could.
    /// </summary>
    private sealed class InflatingFlatFormat(int ceiling) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            var name = new DvText { Value = new string('x', 1024 * 1024) };
            int sections = (ceiling / name.Value.Length) + 16;
            read.Composition.ShouldNotBeNull().Content =
                [.. Enumerable.Range(0, sections).Select(_ => new Section { ArchetypeNodeId = "at0001", Name = name })];
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>Reads FLAT, then changes the composition, as a format that gives it content of its own could.</summary>
    private sealed class AlteringFlatFormat(Action<Composition> alter) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            alter(read.Composition.ShouldNotBeNull());
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>Reads FLAT, then has the composition name another template, as a format that misreads the body could.</summary>
    private sealed class RenamingTemplateFlatFormat(string templateId) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            read.Composition.ShouldNotBeNull().ArchetypeDetails.ShouldNotBeNull().TemplateId = new TemplateId { Value = templateId };
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>Reads FLAT, then cancels the request, as a client abandoning it while the codec runs.</summary>
    private sealed class CancelingReadFlatFormat(CancellationTokenSource cancellation) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public int Reads { get; private set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Reads++;
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            cancellation.Cancel();
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }
}
