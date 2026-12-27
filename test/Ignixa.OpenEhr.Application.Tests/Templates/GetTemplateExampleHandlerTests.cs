// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// <see cref="GetTemplateExampleQuery"/> answers the tenant's template's required example (input, required) in every
/// representation, validated as the unstamped example and through a disposable create plan with its prospective uid, and
/// committable unchanged in every representation; it refuses any other type or detail level, an unknown template, an
/// example the generator cannot construct and one that does not validate, all without mutating the store.
/// </summary>
public sealed class GetTemplateExampleHandlerTests
{
    private const string TemplateId = "ignixa_example.en.v1";
    private const string Unsupported = "Only the example of type input at detail level required is supported.";
    private const string UnknownParameter = "The example type must be input or output, and the detail level required, medium or complete.";
    private const string NotValid = "The template's example does not validate against the template.";
    private const string NoSuchTemplate = "The tenant has no template with this template id.";

    private static readonly TenantId Tenant = FormattedCompositionFixture.Tenant;

    private readonly FormattedCompositionFixture _fixture = new();

    public static TheoryData<string> Outputs() => ["json", "xml", "flat", "structured"];

    [Fact]
    public async Task GivenAProvisionedTemplate_WhenItsExampleIsRequested_ThenItIsTheRequiredCompositionWithoutUidAtTheClock()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));

        TemplateExampleDocument example = (await QueryAsync(new CompositionOutput.CanonicalJson())).Value;

        example.Document.MediaType.ShouldBe("application/json");
        example.Warnings.ShouldBeEmpty();
        var composition = (Composition)OpenEhrJson.Deserialize(Encoding.UTF8.GetString(example.Document.Content.Span), "COMPOSITION");
        composition.Uid.ShouldBeNull();
        composition.Name!.Value.ShouldBe("Example composition");
        composition.Category!.DefiningCode!.CodeString.ShouldBe("433");
        composition.Context!.StartTime!.Value.ShouldBe("2026-12-07T10:00:00.0000000Z");
        var entry = (AdminEntry)composition.Content!.ShouldHaveSingleItem();
        ((ItemTree)entry.Data!).Items!.Cast<Element>().Select(element => OpenEhrJson.Serialize(element.Value!)).ShouldBe(
            ["""{"_type":"DV_TEXT","value":"Example text"}""", """{"_type":"DV_COUNT","magnitude":2}"""]);
    }

    [Fact]
    public async Task GivenATemplateWhoseWebTemplateWarns_WhenItsExampleIsRequested_ThenTheWebTemplatesWarningsAreCounted()
    {
        // The entry's root bound twice in one terminology: its web template warns, its example does not.
        string count = "<term_definitions code=\"at0003\"><items id=\"text\">Count</items></term_definitions>";
        string warned = OptText.ReplaceFirst(
            ExampleOpt.Template(TemplateId),
            count,
            count + "<term_bindings terminology=\"SNOMED-CT\">"
            + "<items code=\"at0000\"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>1</code_string></value></items>"
            + "<items code=\"at0000\"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>2</code_string></value></items>"
            + "</term_bindings>");
        WebTemplateGenerator.Generate(TemplateCatalog.Parse(warned)).Issues.Select(issue => issue.Code).ShouldBe(["duplicate-term-binding"]);
        await UploadAsync(warned);

        TemplateExampleDocument example = (await QueryAsync(new CompositionOutput.Flat())).Value;

        example.Warnings.ShouldBe([new SdtWarningCount("duplicate-term-binding", 1)]);
    }

    [Theory]
    [MemberData(nameof(Outputs))]
    public async Task GivenEachRepresentation_WhenTheExampleIsRequested_ThenItReadsBackToTheSameComposition(string form)
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));
        string expected = Canonical((await QueryAsync(new CompositionOutput.CanonicalJson())).Value.Document);

        CompositionDocument document = (await QueryAsync(Output(form))).Value.Document;

        document.MediaType.ShouldBe(Output(form).MediaType);
        Canonical(document, form).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(Outputs))]
    public async Task GivenTheExampleInEachRepresentation_WhenItIsPostedUnchangedToANewEhr_ThenItIsCommitted(string form)
    {
        var fixture = new FormattedCompositionFixture();
        Ignixa.OpenEhr.Application.Ehrs.EhrView ehr = await fixture.ProvisionAsync(ExampleOpt.Template(TemplateId));
        CompositionDocument document = (await Handler(fixture).HandleAsync(ExampleQuery(Output(form)), CancellationToken.None)).Value.Document;
        int commits = fixture.App.UnitOfWork.Commits.Count;

        bool committed = form switch
        {
            "json" or "xml" => (await fixture.App.CreateComposition.HandleAsync(
                new CreateCompositionCommand(Tenant, ehr.EhrId, Decode(document, form), AuditInput.Empty), CancellationToken.None)).IsSuccess,
            _ => (await fixture.CreateHandler().HandleAsync(
                new CreateFormattedCompositionCommand(
                    Tenant, ehr.EhrId, new SdtBody(TemplateId, form == "flat" ? SdtShape.Flat : SdtShape.Structured, document.Content), AuditInput.Empty, new CompositionOutput.None()),
                CancellationToken.None)).IsSuccess,
        };

        committed.ShouldBeTrue();
        fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits + 1);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("input", null)]
    [InlineData(null, "required")]
    [InlineData("input", "required")]
    public async Task GivenTheDefaultTypeAndDetailLevel_WhenRequested_ThenTheRequiredInputExampleIsAnswered(string? type, string? detailLevel)
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));

        OpenEhrResult<TemplateExampleDocument> result = await Handler().HandleAsync(
            new GetTemplateExampleQuery(Tenant, TemplateId, type, detailLevel, new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("output", null, Unsupported)]
    [InlineData("output", "required", Unsupported)]
    [InlineData("input", "medium", Unsupported)]
    [InlineData(null, "complete", Unsupported)]
    [InlineData("output", "complete", Unsupported)]
    [InlineData("INPUT", null, UnknownParameter)]
    [InlineData("example", null, UnknownParameter)]
    [InlineData("", null, UnknownParameter)]
    [InlineData(null, "Required", UnknownParameter)]
    [InlineData("input", "minimal", UnknownParameter)]
    public async Task GivenAnotherTypeOrDetailLevel_WhenRequested_ThenInvalidWithAFixedSentenceAndNoTemplateIsRead(string? type, string? detailLevel, string error)
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));

        OpenEhrResult<TemplateExampleDocument> result = await Handler().HandleAsync(
            new GetTemplateExampleQuery(Tenant, "no-such-template", type, detailLevel, new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([error]);
    }

    [Fact]
    public async Task GivenAnUnknownTemplate_WhenItsExampleIsRequested_ThenNotFound()
    {
        OpenEhrResult<TemplateExampleDocument> result = await QueryAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
    }

    [Fact]
    public async Task GivenATemplateOfAnotherTenant_WhenItsExampleIsRequested_ThenNotFound()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));

        OpenEhrResult<TemplateExampleDocument> result = await Handler().HandleAsync(
            new GetTemplateExampleQuery(ApplicationHarness.TenantB, TemplateId, null, null, new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound(NoSuchTemplate));
    }

    [Fact]
    public async Task GivenATemplateWhoseExampleTheGeneratorRefuses_WhenRequested_ThenInvalidWithAFixedSentenceAndTheRefusalCode()
    {
        // The shared test template has no terms, so the composition has no name to derive.
        await UploadAsync(OptText.TestTemplate(TemplateId, string.Empty));

        OpenEhrResult<TemplateExampleDocument> result = await QueryAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The template's example cannot be constructed: a field the template requires has no value. (missing-required)"]);
    }

    [Fact]
    public async Task GivenNoTerminologyRows_WhenAnEventTemplatesExampleIsRequested_ThenInvalidUnresolvedTerm()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));
        var noRows = new SdtFormatOptionsFactory(new SdtSettings(new SdtOptions()), TimeProvider.System);

        OpenEhrResult<TemplateExampleDocument> result = await Handler(sdtOptions: noRows).HandleAsync(ExampleQuery(new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The template's example cannot be constructed: a term has no display in the template or the server's terminology rows. (unresolved-term)"]);
    }

    [Fact]
    public async Task GivenATemplateTheUnstampedExampleDoesNotSatisfy_WhenRequested_ThenInvalidWithoutTheFindings()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId, ExampleOpt.SelfComposer()));

        OpenEhrResult<TemplateExampleDocument> result = await QueryAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotValid]);
    }

    [Fact]
    public async Task GivenATemplateThatRequiresACompositionUid_WhenRequested_ThenInvalidSinceAnExampleNeverCarriesAUid()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId, ExampleOpt.RequiredUid()));

        OpenEhrResult<TemplateExampleDocument> result = await QueryAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The template's example cannot be constructed: a required branch of the template has no example form. (unsupported-branch)"]);
    }

    [Fact]
    public async Task GivenATemplateOnlyTheCommittedUidBreaks_WhenRequested_ThenTheDisposablePlanThroughTheGateRefusesIt()
    {
        string optXml = ExampleOpt.Template(TemplateId, ExampleOpt.ProhibitedUid());
        await UploadAsync(optXml);
        OperationalTemplate source = TemplateCatalog.Parse(optXml);
        SdtReadResult unstamped = TemplateExampleGenerator.Generate(WebTemplateGenerator.Generate(source), _fixture.SdtOptions.Create(_fixture.App.Time.GetUtcNow()), CancellationToken.None);
        TemplateValidator.Validate(unstamped.Composition!, source).ShouldBeEmpty();

        OpenEhrResult<TemplateExampleDocument> result = await QueryAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotValid]);
    }

    [Fact]
    public async Task GivenACommandBudgetEachCheckFitsButNotBoth_WhenRequested_ThenInvalidSinceBothChecksShareIt()
    {
        string optXml = ExampleOpt.Template(TemplateId);
        await UploadAsync(optXml);
        OperationalTemplate source = TemplateCatalog.Parse(optXml);
        var example = (Composition)TemplateExampleGenerator.Generate(
            WebTemplateGenerator.Generate(source), _fixture.SdtOptions.Create(_fixture.App.Time.GetUtcNow()), CancellationToken.None).Composition!;
        VersionPlan plan = VersionPlan.NewComposition(example, AuditInput.Empty).Value;
        var stamped = (Composition)plan.Data!;
        stamped.Uid = plan.VersionUid(_fixture.App.SystemIds.GetSystemId(Tenant));
        int unstampedNeed = WorkNeed(example, source);
        int stampedNeed = WorkNeed(stamped, source);
        int shared = unstampedNeed + stampedNeed;
        shared.ShouldBeGreaterThan(Math.Max(unstampedNeed, stampedNeed));

        _fixture.App.Options.TemplateValidationMaxWorkUnitsPerCommand = shared;
        OpenEhrResult<TemplateExampleDocument> fits = await QueryAsync(new CompositionOutput.CanonicalJson());
        _fixture.App.Options.TemplateValidationMaxWorkUnitsPerCommand = shared - 1;
        OpenEhrResult<TemplateExampleDocument> over = await QueryAsync(new CompositionOutput.CanonicalJson());

        fits.IsSuccess.ShouldBeTrue();
        over.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotValid]);
    }

    [Fact]
    public void GivenTheUnstampedExampleAndItsStampedCopy_WhenValidatedAgainstUidConstraints_ThenEachCheckCatchesWhatTheOtherCannot()
    {
        // The two checks differ only in the uid: the unstamped check judges the example as answered (none), the gate the
        // disposable plan's copy with the uid a commit assigns. A prohibited uid only the gate catches; a required one only
        // the unstamped check would (the generator refuses such a template first, see the uid tests above).
        OperationalTemplate plain = TemplateCatalog.Parse(ExampleOpt.Template(TemplateId));
        var unstamped = (Composition)TemplateExampleGenerator.Generate(
            WebTemplateGenerator.Generate(plain), _fixture.SdtOptions.Create(_fixture.App.Time.GetUtcNow()), CancellationToken.None).Composition!;
        VersionPlan plan = VersionPlan.NewComposition(unstamped, AuditInput.Empty).Value;
        var stamped = (Composition)plan.Data!;
        stamped.Uid = plan.VersionUid(_fixture.App.SystemIds.GetSystemId(Tenant));
        OperationalTemplate prohibited = TemplateCatalog.Parse(ExampleOpt.Template(TemplateId, ExampleOpt.ProhibitedUid()));
        OperationalTemplate required = TemplateCatalog.Parse(ExampleOpt.Template(TemplateId, ExampleOpt.RequiredUid()));

        unstamped.Uid.ShouldBeNull();
        TemplateValidator.Validate(unstamped, prohibited).ShouldBeEmpty();
        TemplateValidator.Validate(stamped, prohibited).ShouldNotBeEmpty();
        TemplateValidator.Validate(unstamped, required).ShouldNotBeEmpty();
        TemplateValidator.Validate(stamped, required).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenARepresentationTheFormatCannotWrite_WhenRequested_ThenNotAcceptable()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));

        OpenEhrResult<TemplateExampleDocument> result = await Handler(flat: new RefusingWriteFlatFormat()).HandleAsync(ExampleQuery(new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable("The example cannot be represented in the requested format."));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task GivenACanonicalExampleOfExactlyTheExampleCap_WhenRequested_ThenItIsAnsweredAndOneByteLessIsNotAcceptable(string form)
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));
        int size = (await QueryAsync(Output(form))).Value.Document.Content.Length;

        OpenEhrResult<TemplateExampleDocument> exact = await (Handler(maxExampleBytes: size)).HandleAsync(ExampleQuery(Output(form)), CancellationToken.None);
        OpenEhrResult<TemplateExampleDocument> over = await (Handler(maxExampleBytes: size - 1)).HandleAsync(ExampleQuery(Output(form)), CancellationToken.None);

        exact.Value.Document.Content.Length.ShouldBe(size);
        over.Problem.ShouldBe(new OpenEhrProblem.NotAcceptable("The example cannot be represented in the requested format."));
    }

    [Fact]
    public async Task GivenAnExampleRequest_WhenAnswered_ThenNothingIsCommittedAndTheTemplateIsUnchanged()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));
        int commits = _fixture.App.UnitOfWork.Commits.Count;
        CatalogTemplate? before = await _fixture.App.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None);

        foreach (CompositionOutput output in new CompositionOutput[] { new CompositionOutput.CanonicalJson(), new CompositionOutput.Flat() })
        {
            (await QueryAsync(output)).IsSuccess.ShouldBeTrue();
        }

        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _fixture.App.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None))!.Revision.ShouldBe(before!.Revision);
    }

    [Fact]
    public async Task GivenACanceledRequest_WhenHandled_ThenOperationCanceledException()
    {
        await UploadAsync(ExampleOpt.Template(TemplateId));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Handler().HandleAsync(ExampleQuery(new CompositionOutput.CanonicalJson()), cancellation.Token));
    }

    private static GetTemplateExampleQuery ExampleQuery(CompositionOutput output) => new(Tenant, TemplateId, null, null, output);

    private static CompositionOutput Output(string form) => form switch
    {
        "json" => new CompositionOutput.CanonicalJson(),
        "xml" => new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2),
        "flat" => new CompositionOutput.Flat(),
        _ => new CompositionOutput.Structured(),
    };

    private static Composition Decode(CompositionDocument document, string form) =>
        form == "xml"
            ? (Composition)OpenEhrXml.Deserialize(Encoding.UTF8.GetString(document.Content.Span), "COMPOSITION")
            : (Composition)OpenEhrJson.Deserialize(Encoding.UTF8.GetString(document.Content.Span), "COMPOSITION");

    private static string Canonical(CompositionDocument document) => OpenEhrJson.Serialize(Decode(document, "json"));

    private string Canonical(CompositionDocument document, string form)
    {
        if (form is "json" or "xml")
        {
            return OpenEhrJson.Serialize(Decode(document, form));
        }

        WebTemplate webTemplate = WebTemplateGenerator.Generate(TemplateCatalog.Parse(ExampleOpt.Template(TemplateId)));
        using JsonDocument json = JsonDocument.Parse(document.Content);
        SdtFormatOptions options = _fixture.SdtOptions.Create(_fixture.App.Time.GetUtcNow());
        SdtReadResult read = form == "flat" ? new FlatFormat().Read(json.RootElement, webTemplate, options) : new StructuredFormat().Read(json.RootElement, webTemplate, options);
        return OpenEhrJson.Serialize(read.Composition!);
    }

    private Task UploadAsync(string optXml) => UploadAsync(_fixture, optXml);

    /// <summary>The least command budget in which <paramref name="composition"/> validates against <paramref name="source"/> under the gate's policy.</summary>
    private static int WorkNeed(Composition composition, OperationalTemplate source)
    {
        var validation = new TemplateValidationOptions { ValueSetMembershipPolicy = ValueSetMembershipPolicy.RequireProvider };
        int low = 1;
        int high = 1_000_000;
        TemplateValidator.Validate(new TemplateValidationWorkBudget(high), composition, source, validation, CancellationToken.None).ShouldBeEmpty();
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (TemplateValidator.Validate(new TemplateValidationWorkBudget(middle), composition, source, validation, CancellationToken.None).Count == 0)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    private static async Task UploadAsync(FormattedCompositionFixture fixture, string optXml) =>
        (await fixture.App.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None)).IsSuccess.ShouldBeTrue();

    private Task<OpenEhrResult<TemplateExampleDocument>> QueryAsync(CompositionOutput output) => Handler().HandleAsync(ExampleQuery(output), CancellationToken.None);

    private GetTemplateExampleHandler Handler(IFlatFormat? flat = null, SdtFormatOptionsFactory? sdtOptions = null, int? maxExampleBytes = null) =>
        Handler(_fixture, flat, sdtOptions, maxExampleBytes);

    private static GetTemplateExampleHandler Handler(FormattedCompositionFixture fixture, IFlatFormat? flat = null, SdtFormatOptionsFactory? sdtOptions = null, int? maxExampleBytes = null) =>
        new(
            fixture.App.Templates,
            fixture.App.CodeMemberships,
            fixture.App.Options,
            fixture.App.SystemIds,
            fixture.App.Time,
            flat ?? new FlatFormat(),
            new StructuredFormat(),
            sdtOptions ?? fixture.SdtOptions)
        {
            MaxExampleBytes = maxExampleBytes ?? TemplateExampleGenerator.MaxEncodedBytes,
        };
}
