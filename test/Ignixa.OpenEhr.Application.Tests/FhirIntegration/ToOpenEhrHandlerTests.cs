// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Rulings 2, 3 and 5: <see cref="ToOpenEhrHandler"/> builds the COMPOSITION metadata from the tenant's configuration,
/// passes the body, FHIR version and template id to the transformer unchanged, links the entries' subject when the
/// source's Patient is known, and answers fixed problems for an unconfigured tenant or an unknown template. It has no
/// storage dependency at all, so it stores nothing.
/// </summary>
public sealed class ToOpenEhrHandlerTests : IDisposable
{
    private const string TemplateId = "Blood Pressure";
    private const string Marker = "Zq7Secret";

    private static readonly byte[] Body = Utf8("""{"resourceType":"Observation"}""");

    private readonly FhirIntegrationHarness _harness = new();
    private readonly IFhirToOpenEhrTransformer _transformer = Substitute.For<IFhirToOpenEhrTransformer>();
    private readonly ToOpenEhrHandler _handler;

    public ToOpenEhrHandlerTests()
    {
        _handler = new ToOpenEhrHandler(_harness.Settings, _transformer, _harness.Time);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAConfiguredTenant_WhenConverting_ThenTheTransformerGetsTheBodyVersionTemplateAndTheTenantsConstructionContext()
    {
        ConstructionContext? context = null;
        ReadOnlyMemory<byte> body = default;
        Returns(Transformed(Composition(), summary: null), (b, c) => (body, context) = (b, c));

        (await HandleAsync()).IsSuccess.ShouldBeTrue();

        await _transformer.Received(1).TransformAsync(Tenant, Arg.Any<ReadOnlyMemory<byte>>(), FhirVersion.R4, TemplateId, Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>());
        body.ToArray().ShouldBe(Body);
        context.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Composer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Integration composer"),
            c => c.Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldBeNull(),
            c => Code(c.Language).ShouldBe("ISO_639-1|en"),
            c => Code(c.Territory).ShouldBe("ISO_3166-1|DE"),
            c => Coded(c.Category).ShouldBe("openehr|433|event"),
            c => c.StartTime!.Value.ShouldBe("2026-12-15T04:05:06.789+00:00"),
            c => Coded(c.Setting).ShouldBe("openehr|228|primary medical care"),
            c => c.TemplateId.ShouldBe(TemplateId),
            c => Code(c.DefaultEncoding).ShouldBe("IANA_character-sets|UTF-8"),
            c => c.HealthCareFacility.ShouldBeNull());
    }

    [Fact]
    public async Task GivenAClockBetweenMilliseconds_WhenConverting_ThenTheStartTimeIsTruncatedToTheMillisecond()
    {
        _harness.Time.Now = new DateTimeOffset(2026, 12, 15, 4, 5, 6, 789, TimeSpan.Zero).AddTicks(9_999);
        ConstructionContext? context = null;
        Returns(Transformed(Composition(), summary: null), (_, c) => context = c);

        await HandleAsync();

        context!.StartTime!.Value.ShouldBe("2026-12-15T04:05:06.789+00:00");
    }

    [Fact]
    public async Task GivenNoSourceSummary_WhenConverted_ThenTheEntriesKeepPartySelfWithoutAReferenceAndAdmissionIsUnknown()
    {
        Composition composition = Composition();
        FhirConnectIssue issue = Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData);
        Returns(new FhirToOpenEhrOutcome.Transformed(new FhirConnectResult<Composition>(composition, Fidelity.Lossy, [issue]), Summary: null));

        ToOpenEhrView view = (await HandleAsync()).Value;

        view.Composition.ShouldBeSameAs(composition);
        view.Fidelity.ShouldBe(Fidelity.Lossy);
        view.Issues.ShouldBe([issue]);
        view.SourceAdmitted.ShouldBeNull();
        Subjects(composition).ShouldBe(["PARTY_SELF", "PARTY_SELF", "PARTY_RELATED"]);
    }

    [Fact]
    public async Task GivenASummaryWithThePatient_WhenConverted_ThenEachSelfEntryIsLinkedToItInTheSourceNamespace()
    {
        Composition composition = Composition();
        var summary = new FhirSourceSummary(true, new FhirSourceRoot("Observation", "bp", "2"), new FhirSourceSubject("p1", AbsoluteBase: null));
        Returns(Transformed(composition, summary));

        ToOpenEhrView view = (await HandleAsync()).Value;

        view.SourceAdmitted.ShouldBe(true);
        view.Warnings.ShouldBeEmpty();
        Subjects(view.Composition!).ShouldBe([
            $"PARTY_SELF {SourceBaseUrl}|PERSON|GENERIC_ID fhir p1",
            $"PARTY_SELF {SourceBaseUrl}|PERSON|GENERIC_ID fhir p1",
            "PARTY_RELATED",
        ]);
    }

    [Fact]
    public async Task GivenAnAbsolutePatientReferenceToAnotherFhirServer_WhenConverted_ThenTheEntriesAreNotLinkedAndAWarningSaysWhy()
    {
        Composition composition = Composition();
        var summary = new FhirSourceSummary(
            true, new FhirSourceRoot("Observation", "bp", "2"), new FhirSourceSubject("p1", AbsoluteBase: "https://other.example.org/fhir/" + Marker));
        Returns(Transformed(composition, summary));

        ToOpenEhrView view = (await HandleAsync()).Value;

        Subjects(view.Composition!).ShouldBe(["PARTY_SELF", "PARTY_SELF", "PARTY_RELATED"]);
        view.Warnings.ShouldBe(["The source's Patient belongs to another FHIR server, so the entries are not linked to it."]);
        view.SourceAdmitted.ShouldBe(true);
    }

    [Fact]
    public async Task GivenAnAbsolutePatientReferenceToTheSourceServer_WhenConverted_ThenTheEntriesAreLinkedWithoutAWarning()
    {
        Composition composition = Composition();
        var summary = new FhirSourceSummary(true, new FhirSourceRoot("Observation", "bp", "2"), new FhirSourceSubject("p1", AbsoluteBase: SourceBaseUrl));
        Returns(Transformed(composition, summary));

        ToOpenEhrView view = (await HandleAsync()).Value;

        Subjects(view.Composition!).ShouldAllBe(subject => subject != "PARTY_SELF");
        view.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenASummaryWithoutAPatient_WhenConverted_ThenTheEntriesAreNotLinkedAndAdmissionIsReported()
    {
        Composition composition = Composition();
        Returns(Transformed(composition, new FhirSourceSummary(false, Root: null, Subject: null)));

        ToOpenEhrView view = (await HandleAsync()).Value;

        view.SourceAdmitted.ShouldBe(false);
        Subjects(composition).ShouldBe(["PARTY_SELF", "PARTY_SELF", "PARTY_RELATED"]);
    }

    [Fact]
    public async Task GivenAFatalResult_WhenConverted_ThenTheViewHasNoCompositionAndTheIssue()
    {
        FhirConnectIssue fatal = Issue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.Configuration);
        var summary = new FhirSourceSummary(true, Root: null, new FhirSourceSubject("p1", AbsoluteBase: null));
        Returns(new FhirToOpenEhrOutcome.Transformed(new FhirConnectResult<Composition>(null, Fidelity.Unmapped, [fatal]), summary));

        ToOpenEhrView view = (await HandleAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Composition.ShouldBeNull(),
            v => v.Fidelity.ShouldBe(Fidelity.Unmapped),
            v => v.Issues.ShouldBe([fatal]));
    }

    [Fact]
    public async Task GivenATemplateTheTenantsEngineDoesNotMapTo_WhenConverting_ThenInvalidWithAFixedMessage()
    {
        Returns(new FhirToOpenEhrOutcome.UnknownTemplate());

        OpenEhrResult<ToOpenEhrView> result = await HandleAsync(templateId: Marker);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task GivenNoTemplateId_WhenConverting_ThenInvalidAndNothingIsConverted(string? templateId)
    {
        OpenEhrResult<ToOpenEhrView> result = await HandleAsync(templateId: templateId!);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The templateId parameter is required."]);
        _transformer.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATenantTheIntegrationDoesNotServe_WhenConverting_ThenNotSupportedAndNothingIsConverted()
    {
        OpenEhrResult<ToOpenEhrView> result = await HandleAsync(Unconfigured);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."));
        _transformer.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAConfiguredTenantWithoutAnEngine_WhenConverting_ThenNotSupported()
    {
        Returns(new FhirToOpenEhrOutcome.NotConfigured());

        OpenEhrResult<ToOpenEhrView> result = await HandleAsync();

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."));
    }

    [Fact]
    public async Task GivenACanceledToken_WhenConverting_ThenCanceledAndNothingIsConverted()
    {
        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new ToOpenEhrCommand(Tenant, Body, FhirVersion.R4, TemplateId), new CancellationToken(canceled: true)));

        _transformer.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAToken_WhenConverting_ThenTheTransformerGetsIt()
    {
        using var source = new CancellationTokenSource();
        Returns(Transformed(Composition(), summary: null));

        await _handler.HandleAsync(new ToOpenEhrCommand(Tenant, Body, FhirVersion.R4, TemplateId), source.Token);

        await _transformer.Received(1).TransformAsync(
            Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), source.Token);
    }

    private static FhirToOpenEhrOutcome Transformed(Composition composition, FhirSourceSummary? summary) =>
        new FhirToOpenEhrOutcome.Transformed(new FhirConnectResult<Composition>(composition, Fidelity.Lossless, []), summary);

    private static FhirConnectIssue Issue(FhirConnectIssueSeverity severity, FhirConnectIssueCategory category) =>
        new(severity, "test-code", "a fixed message", string.Empty, 0, 0, string.Empty, FhirPath: "Observation.status") { Category = category };

    /// <summary>A COMPOSITION with a self entry, a section holding a self entry, and an entry about a relative.</summary>
    private static Composition Composition() =>
        new()
        {
            Content =
            [
                new Observation { Subject = new PartySelf() },
                new Section { Items = [new Observation { Subject = new PartySelf() }] },
                new Observation { Subject = new PartyRelated() },
            ],
        };

    private static string[] Subjects(Composition composition) =>
        [.. Entries(composition.Content!).Select(entry => entry.Subject switch
        {
            PartySelf { ExternalRef: { } reference } =>
                $"PARTY_SELF {reference.Namespace}|{reference.Type}|GENERIC_ID {((GenericId)reference.Id!).Scheme} {reference.Id!.Value}",
            PartySelf => "PARTY_SELF",
            PartyRelated => "PARTY_RELATED",
            _ => "other",
        })];

    private static IEnumerable<Entry> Entries(IEnumerable<ContentItem> items) =>
        items.SelectMany(item => item is Section section ? Entries(section.Items!) : [(Entry)item]);

    private static string Code(CodePhrase? code) => $"{code!.TerminologyId!.Value}|{code.CodeString}";

    private static string Coded(DvCodedText? coded) => $"{Code(coded!.DefiningCode)}|{coded.Value}";

    private void Returns(FhirToOpenEhrOutcome outcome, Action<ReadOnlyMemory<byte>, ConstructionContext>? capture = null) =>
        _transformer
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                capture?.Invoke(call.ArgAt<ReadOnlyMemory<byte>>(1), call.ArgAt<ConstructionContext>(4));
                return outcome;
            });

    private Task<OpenEhrResult<ToOpenEhrView>> HandleAsync(TenantId? tenantId = null, string templateId = TemplateId) =>
        _handler.HandleAsync(new ToOpenEhrCommand(tenantId ?? Tenant, Body, FhirVersion.R4, templateId), CancellationToken.None);
}
