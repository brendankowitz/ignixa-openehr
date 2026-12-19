// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// <see cref="GetSdtCompositionQuery"/>: the version the canonical read selects, with the EHR, version, time and deletion
/// outcomes of <see cref="GetCompositionQuery"/>, answered in the requested representation. FLAT and STRUCTURED are written
/// with the web template of the current revision of the template the selected version names; canonical JSON and XML need
/// no template. Refusals are fixed sentences that quote neither the template id nor the composition.
/// </summary>
public sealed class GetSdtCompositionHandlerTests
{
    private readonly FormattedCompositionFixture _fixture = new();

    private ApplicationHarness App => _fixture.App;

    [Fact]
    public async Task GivenACommittedComposition_WhenGotAsFlat_ThenTheVersionAndTheStoredCompositionInFlatWithItsUid()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr, "Flat read");

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ObjectIdPart, new CompositionOutput.Flat())).Value;

        view.Version.Uid.Value.ShouldBe(created.Uid.Value);
        view.Version.Data.ShouldBeOfType<Composition>().Name.ShouldNotBeNull().Value.ShouldBe("Flat read");
        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/openehr.wt.flat+json");
        using JsonDocument flat = JsonDocument.Parse(document.Content);
        flat.RootElement.GetProperty($"{SdtTemplateId}/_uid").GetString().ShouldBe(created.Uid.Value);
        flat.RootElement.GetProperty($"{SdtTemplateId}/_name").GetString().ShouldBe("Flat read");
        flat.RootElement.GetProperty($"{SdtTemplateId}/context/start_time").GetString().ShouldBe(StartTime);
    }

    [Fact]
    public async Task GivenACommittedComposition_WhenGotAsStructured_ThenTheStoredCompositionInStructured()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr, "Structured read");

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ToString(), new CompositionOutput.Structured())).Value;

        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/openehr.wt.structured+json");
        using JsonDocument structured = JsonDocument.Parse(document.Content);
        JsonElement root = structured.RootElement.GetProperty(SdtTemplateId);
        root.GetProperty("_uid")[0].GetString().ShouldBe(created.Uid.Value);
        root.GetProperty("_name")[0].GetString().ShouldBe("Structured read");
    }

    [Fact]
    public async Task GivenACommittedComposition_WhenGotAsCanonicalJson_ThenTheDocumentIsTheStoredCompositionsCanonicalJsonAndNoTemplateIsRead()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        var store = new CountingTemplateStore(App.Store);

        SdtCompositionView view = (await Handler(new TemplateCatalog(store, App.Options))
            .HandleAsync(Query(ehr, created.Uid.ToString(), new CompositionOutput.CanonicalJson()), CancellationToken.None)).Value;

        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/json");
        document.Content.ToArray().ShouldBe(OpenEhrJson.SerializeToUtf8Bytes(view.Version.Data.ShouldBeOfType<Composition>()));
        store.Reads.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V1)]
    [InlineData(OpenEhrXmlNamespace.V2)]
    public async Task GivenACommittedComposition_WhenGotAsCanonicalXml_ThenTheDocumentIsTheStoredCompositionInThatNamespace(OpenEhrXmlNamespace ns)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);

        SdtCompositionView view = (await GetAsync(ehr, created.Uid.ToString(), new CompositionOutput.CanonicalXml(ns))).Value;

        CompositionDocument document = view.Document.ShouldNotBeNull();
        document.MediaType.ShouldBe("application/xml");
        document.Content.ToArray().ShouldBe(OpenEhrXml.SerializeToUtf8Bytes(view.Version.Data.ShouldBeOfType<Composition>(), ns));
    }

    [Fact]
    public async Task GivenTwoVersions_WhenGotAtATimeBetweenThem_ThenTheFirstVersionIsRenderedAndWithoutATimeTheLatest()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView first = await CreateAsync(ehr, "First");
        DateTimeOffset between = App.Time.Now.AddMinutes(1);
        App.Time.Now = between.AddMinutes(1);
        VersionView second = (await _fixture.UpdateHandler().HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, FlatBody(FlatFields("Second")), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;

        SdtCompositionView atTime = (await Handler().HandleAsync(
            new GetSdtCompositionQuery(Tenant, ehr.EhrId, first.Uid.ObjectIdPart, between, new CompositionOutput.Flat()), CancellationToken.None)).Value;
        SdtCompositionView latest = (await GetAsync(ehr, first.Uid.ObjectIdPart, new CompositionOutput.Flat())).Value;

        atTime.Version.Uid.Value.ShouldBe(first.Uid.Value);
        FlatValue(atTime, "_name").ShouldBe("First");
        FlatValue(atTime, "_uid").ShouldBe(first.Uid.Value);
        latest.Version.Uid.Value.ShouldBe(second.Uid.Value);
        FlatValue(latest, "_name").ShouldBe("Second");
    }

    [Fact]
    public async Task GivenADeletedVersion_WhenGotAsFlat_ThenTheDeletedVersionWithNoDocumentAndNothingIsWritten()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        VersionView deleted = await App.DeleteCompositionAsync(Tenant, ehr.EhrId, created.Uid);
        var refusing = new RefusingWriteFlatFormat();

        SdtCompositionView view = (await Handler(flat: refusing).HandleAsync(
            Query(ehr, created.Uid.ObjectIdPart, new CompositionOutput.Flat()), CancellationToken.None)).Value;

        view.Version.Uid.Value.ShouldBe(deleted.Uid.Value);
        view.Version.IsDeleted.ShouldBeTrue();
        view.Document.ShouldBeNull();
        refusing.Writes.ShouldBe(0);
    }

    [Fact]
    public async Task GivenTheTemplateRevisedSinceTheVersionWasWritten_WhenGotAsFlat_ThenItIsWrittenWithTheWebTemplateOfTheCurrentRevision()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        string revised = OptText.ReplaceFirst(OptXml, "<code_list>433</code_list>", "<code_list>433</code_list><code_list>431</code_list>");
        var store = new RevisingTemplateStore(App.Store);
        store.Revise(SdtTemplateId, revised);
        var recording = new RecordingFlatFormat();

        SdtCompositionView view = (await Handler(new TemplateCatalog(store, App.Options), recording).HandleAsync(
            Query(ehr, created.Uid.ToString(), new CompositionOutput.Flat()), CancellationToken.None)).Value;

        FlatValue(view, "_uid").ShouldBe(created.Uid.Value);
        WebTemplate writtenWith = recording.WrittenWith.ShouldHaveSingleItem();
        WebTemplateJson.Serialize(writtenWith).ShouldBe(WebTemplateJson.Serialize(WebTemplateOf(revised)));
        WebTemplateJson.Serialize(writtenWith).ShouldNotBe(WebTemplateJson.Serialize(WebTemplateOf(OptXml)));
    }

    [Fact]
    public async Task GivenTheVersionsTemplateNoLongerAvailable_WhenGotAsFlat_ThenNotAcceptableWithAFixedSentenceAndAsCanonicalJsonItIsAnswered()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr, "Secret name");
        var store = new RevisingTemplateStore(App.Store);
        store.Revise(SdtTemplateId, null);
        var templates = new TemplateCatalog(store, App.Options);

        OpenEhrResult<SdtCompositionView> flat = await Handler(templates).HandleAsync(
            Query(ehr, created.Uid.ToString(), new CompositionOutput.Flat()), CancellationToken.None);
        OpenEhrResult<SdtCompositionView> json = await Handler(templates).HandleAsync(
            Query(ehr, created.Uid.ToString(), new CompositionOutput.CanonicalJson()), CancellationToken.None);

        flat.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable(SdtRefusals.TemplateUnavailable));
        ShouldNotEcho(SdtRefusals.TemplateUnavailable, SdtTemplateId, "Secret name", created.Uid.ObjectIdPart);
        json.Value.Document.ShouldNotBeNull().MediaType.ShouldBe("application/json");
    }

    [Fact]
    public async Task GivenACompositionTheFormatCannotWrite_WhenGotAsFlat_ThenNotAcceptableWithAFixedSentence()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr, "Secret name");
        var refusing = new RefusingWriteFlatFormat();

        OpenEhrResult<SdtCompositionView> result = await Handler(flat: refusing).HandleAsync(
            Query(ehr, created.Uid.ToString(), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRepresentable));
        refusing.Writes.ShouldBe(1);
        ShouldNotEcho(SdtRefusals.NotRepresentable, SdtTemplateId, "Secret name", "unrepresentable", "lossless");
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExist_WhenGot_ThenEhrNotFound()
    {
        _ = await _fixture.ProvisionAsync(OptXml);
        var ehrId = Guid.NewGuid();

        OpenEhrResult<SdtCompositionView> result = await Handler().HandleAsync(
            new GetSdtCompositionQuery(Tenant, ehrId, Guid.NewGuid().ToString("D"), null, new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenAVersionTheEhrDoesNotHave_WhenGot_ThenNotFoundWithTheCanonicalReadsSentence()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        var refusing = new RefusingWriteFlatFormat();

        OpenEhrResult<SdtCompositionView> unknown = await Handler(flat: refusing).HandleAsync(
            Query(ehr, "a3c2f4e1-5b7d-4f6a-8e9c-0d1b2a3c4e5f", new CompositionOutput.Flat()), CancellationToken.None);
        OpenEhrResult<SdtCompositionView> noSuchVersion = await Handler(flat: refusing).HandleAsync(
            Query(ehr, $"{created.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::9", new CompositionOutput.Flat()), CancellationToken.None);

        unknown.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        noSuchVersion.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldBe(
            (await App.GetComposition.HandleAsync(
                new GetCompositionQuery(Tenant, ehr.EhrId, $"{created.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::9", null),
                CancellationToken.None)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message);
        refusing.Writes.ShouldBe(0);
    }

    [Fact]
    public async Task GivenAFlatRead_WhenWritten_ThenTheWritersClockIsTheInjectedClockAtTheRequestAndItsLimitsAreTheDefaults()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        App.Time.Now = new DateTimeOffset(2026, 12, 19, 1, 2, 3, TimeSpan.Zero);
        var recording = new RecordingFlatFormat();

        _ = (await Handler(flat: recording).HandleAsync(Query(ehr, created.Uid.ToString(), new CompositionOutput.Flat()), CancellationToken.None)).Value;

        SdtFormatOptions options = recording.WrittenWithOptions.ShouldHaveSingleItem();
        options.Clock.GetUtcNow().ShouldBe(App.Time.Now);
        options.MaxOutputBytes.ShouldBe(new SdtFormatOptions().MaxOutputBytes);
        options.TerminologyRows.ShouldBe(_fixture.SdtOptions.Create(App.Time.Now).TerminologyRows);
    }

    [Fact]
    public async Task GivenNoRepresentation_WhenGot_ThenItIsAProgrammerError()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => Handler().HandleAsync(
            Query(ehr, Guid.NewGuid().ToString("D"), new CompositionOutput.None()), CancellationToken.None));
    }

    [Fact]
    public async Task GivenACanceledToken_WhenGot_ThenCanceled()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);

        await Should.ThrowAsync<OperationCanceledException>(() => Handler().HandleAsync(
            Query(ehr, created.Uid.ToString(), new CompositionOutput.Flat()), new CancellationToken(canceled: true)));
    }

    private static string? FlatValue(SdtCompositionView view, string field)
    {
        using JsonDocument flat = JsonDocument.Parse(view.Document.ShouldNotBeNull().Content);
        return flat.RootElement.GetProperty($"{SdtTemplateId}/{field}").GetString();
    }

    private static WebTemplate WebTemplateOf(string optXml) => WebTemplateGenerator.Generate(TemplateCatalog.Parse(optXml));

    private static void ShouldNotEcho(string text, params string[] submitted)
    {
        foreach (string value in submitted)
        {
            text.ShouldNotContain(value, Case.Insensitive);
        }
    }

    private static GetSdtCompositionQuery Query(EhrView ehr, string uidBasedId, CompositionOutput output) =>
        new(Tenant, ehr.EhrId, uidBasedId, null, output);

    private GetSdtCompositionHandler Handler(TemplateCatalog? templates = null, IFlatFormat? flat = null) =>
        new(App.GetComposition, templates ?? App.Templates, flat ?? new FlatFormat(), new StructuredFormat(), _fixture.SdtOptions, App.Time);

    private Task<OpenEhrResult<SdtCompositionView>> GetAsync(EhrView ehr, string uidBasedId, CompositionOutput output) =>
        Handler().HandleAsync(Query(ehr, uidBasedId, output), CancellationToken.None);

    private async Task<VersionView> CreateAsync(EhrView ehr, string name = "Test composition") =>
        (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields(name)), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;

    /// <summary>Writes FLAT, keeping the web template and the options of every write.</summary>
    private sealed class RecordingFlatFormat : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private readonly List<WebTemplate> _writtenWith = [];
        private readonly List<SdtFormatOptions> _writtenWithOptions = [];

        public IReadOnlyList<WebTemplate> WrittenWith => _writtenWith;

        public IReadOnlyList<SdtFormatOptions> WrittenWithOptions => _writtenWithOptions;

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Read(input, webTemplate, options);

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            _writtenWith.Add(webTemplate);
            _writtenWithOptions.Add(options.ShouldNotBeNull());
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
