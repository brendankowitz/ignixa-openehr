// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The public FHIR → openEHR seam of C-FC@1: <c>ToOpenEhr(ResourceJsonNode, templateId, ConstructionContext)</c>, its
/// cancellation and raw-ingress overloads, template and context selection, and the engine-level fatals.
/// </summary>
public class ToOpenEhrContractTests
{
    private const string BareComposition = "openEHR-EHR-COMPOSITION.plan_bare.v1";
    private const string Observation = """{"resourceType":"Observation","id":"o1"}""";

    private static FhirConnectRepository BareRepository(string resource = "Observation") =>
        InboundHarness.Repository(PlanTemplate.BareTemplateId, BareComposition, resource, string.Empty);

    [Fact]
    public void GivenTheEngine_WhenLookingUpTheContractMethod_ThenToOpenEhrTakesANodeATemplateIdAndAConstructionContext()
    {
        var method = typeof(FhirConnectEngine).GetMethod("ToOpenEhr", [typeof(ResourceJsonNode), typeof(string), typeof(ConstructionContext)]);

        method.ShouldNotBeNull();
        method.ReturnType.ShouldBe(typeof(FhirConnectResult<Composition>));
        typeof(FhirConnectEngine).GetMethod("ToOpenEhr", [typeof(ResourceJsonNode), typeof(string), typeof(ConstructionContext), typeof(CancellationToken)]).ShouldNotBeNull();
        typeof(FhirConnectEngine).GetConstructor([typeof(FhirConnectRepository), typeof(IDataTypeConverter)]).ShouldNotBeNull();
        typeof(FhirConnectEngine).GetConstructor([typeof(FhirConnectRepository), typeof(IDataTypeConverter), typeof(IReadOnlyCollection<OperationalTemplate>), typeof(ToOpenEhrSettings)]).ShouldNotBeNull();
    }

    [Fact]
    public void GivenATinyTemplateAndAnR4Observation_WhenConverted_ThenAValidCompositionWithTheCallerMetadataIsReturned()
    {
        var result = InboundHarness.Run(BareRepository(), PlanTemplate.BareTemplate, Observation);

        var composition = InboundHarness.Value(result);
        result.Fidelity.ShouldBe(Fidelity.Lossless, InboundHarness.Describe(result));
        result.Issues.ShouldBeEmpty();
        composition.ArchetypeDetails!.TemplateId!.Value.ShouldBe(PlanTemplate.BareTemplateId);
        composition.Composer.ShouldBeOfType<PartySelf>();
        composition.Context!.StartTime!.Value.ShouldBe("2024-01-02T03:04:05Z");
        TemplateValidator.Validate(composition, PlanTemplate.BareTemplate, new TemplateValidationOptions { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheCancellationOverload_WhenTheTokenIsCancelled_ThenTheConversionThrows()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Should.Throw<OperationCanceledException>(() => InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate)
            .ToOpenEhr(InboundHarness.Node(Observation), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId), cancellation.Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fhirconnect.plan_bare.en.v2")]
    [InlineData("FHIRCONNECT.PLAN_BARE.EN.V1")]
    public void GivenAContextForAnotherTemplate_WhenConverted_ThenTheResultIsFatalAndNothingIsRepaired(string? contextTemplateId)
    {
        var context = InboundHarness.Context(PlanTemplate.BareTemplateId) with { TemplateId = contextTemplateId };

        // An R5 node would be a second fatal; the template is checked before the source is read.
        var result = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate)
            .ToOpenEhr(InboundHarness.Node(Observation, FhirVersion.R5), PlanTemplate.BareTemplateId, context);

        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.InvalidValue, FhirConnectIssueSeverity.Fatal)]);
    }

    [Fact]
    public void GivenAnEngineWithoutTemplates_WhenConvertingToOpenEhr_ThenTheTemplateIsNotFoundAndToFhirStillWorks()
    {
        var repository = BareRepository();
        var engine = new FhirConnectEngine(repository);

        var result = engine.ToOpenEhr(InboundHarness.Node(Observation), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.TemplateNotFound, FhirConnectIssueSeverity.Fatal)]);
        result.Issues[0].Message.ShouldNotContain(PlanTemplate.BareTemplateId);
        engine.ToFhir(EngineHarness.TestComposition(), PlanTemplate.BareTemplateId, new ToFhirContext()).Value.ShouldNotBeNull();
    }

    [Fact]
    public void GivenTwoTemplatesWithOneId_WhenConverted_ThenTheTemplateIsAmbiguousAndNeitherIsChosen()
    {
        var result = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate, PlanTemplate.BareTemplate)
            .ToOpenEhr(InboundHarness.Node(Observation), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.AmbiguousTemplate, FhirConnectIssueSeverity.Fatal)]);
    }

    [Fact]
    public void GivenTwoRootContextsForOneTemplate_WhenConverted_ThenTheContextIsAmbiguousAndPositionedValueFree()
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", BareComposition, "Observation", string.Empty),
            EngineHarness.Context("start", ["start"], name: "A", templateId: PlanTemplate.BareTemplateId),
            EngineHarness.Context("start", ["start"], name: "B", templateId: PlanTemplate.BareTemplateId));

        var result = InboundHarness.Run(repository, PlanTemplate.BareTemplate, Observation);

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.AmbiguousTemplate, FhirConnectIssueSeverity.Fatal)]);
        result.Issues[0].File.ShouldBe("maps/A.yml");
        result.Issues[0].Message.ShouldNotContain(PlanTemplate.BareTemplateId);
    }

    [Fact]
    public void GivenATemplateIdWithoutARootContext_WhenConverted_ThenTheTemplateIsNotFound()
    {
        var other = InboundHarness.Repository("another.template", BareComposition, "Observation", string.Empty);

        var result = InboundHarness.Run(other, PlanTemplate.BareTemplate, Observation);

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.TemplateNotFound, FhirConnectIssueSeverity.Fatal)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(FhirVersion.Unspecified)]
    [InlineData(FhirVersion.R5)]
    public void GivenASourceNotTaggedR4_WhenConverted_ThenTheVersionIsFatal(FhirVersion? version)
    {
        var result = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate)
            .ToOpenEhr(InboundHarness.Node(Observation, version), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.UnsupportedFhirVersion, FhirConnectIssueSeverity.Fatal)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://hl7.org/fhir/StructureDefinition/Quantity")]
    [InlineData("http://hl7.org/fhir/StructureDefinition/DomainResource")]
    public void GivenAStartModelWithoutAConcreteResourceType_WhenConverted_ThenTheResultIsFatal(string? structureDefinition)
    {
        var resource = structureDefinition?[(structureDefinition.LastIndexOf('/', StringComparison.Ordinal) + 1)..];

        var result = InboundHarness.Run(BareRepository(resource!), PlanTemplate.BareTemplate, Observation);

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueSeverity.Fatal)]);
        result.Issues[0].File.ShouldBe("maps/start.yml");
    }

    [Fact]
    public void GivenOneObservationThroughEachIngress_WhenConverted_ThenEachWalksTheSourceAndMapsTheSameClinicalValues()
    {
        var engine = InboundHarness.Engine(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings), InboundTemplate.Template);
        var context = InboundHarness.Context(InboundTemplate.TemplateId);
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80);

        var node = engine.ToOpenEhr(InboundHarness.Node(json), InboundTemplate.TemplateId, context);
        var bytes = engine.ToOpenEhr(Encoding.UTF8.GetBytes("  " + json + "\n"), FhirVersion.R4, InboundTemplate.TemplateId, context);
        using var document = JsonDocument.Parse(json);
        var element = engine.ToOpenEhr(document.RootElement, FhirVersion.R4, InboundTemplate.TemplateId, context);

        foreach (var result in new[] { node, bytes, element })
        {
            var composition = InboundHarness.Value(result);
            ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120]);
            ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Diastolic).ShouldBe([80]);
            InboundHarness.Select(composition, InboundTemplate.Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00+01:00");
            result.Issues.Select(issue => (issue.Code, issue.FhirPath)).ShouldBe(node.Issues.Select(issue => (issue.Code, issue.FhirPath)));
        }
    }

    [Fact]
    public void GivenRawInputWithoutAnR4Tag_WhenConverted_ThenTheVersionIsFatalBeforeAnythingIsScanned()
    {
        var engine = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate);

        var result = engine.ToOpenEhr(Encoding.UTF8.GetBytes("not json"), null, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        result.Value.ShouldBeNull();
        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.UnsupportedFhirVersion, FhirConnectIssueSeverity.Fatal)]);
    }

    [Fact]
    public void GivenRawInputPastTheRawCeiling_WhenConverted_ThenNothingOfItIsReadAndOnlyCallerMetadataIsBuilt()
    {
        var engine = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate);
        var raw = new byte[(8 * 1024 * 1024) + 1];
        Array.Fill(raw, (byte)' ');
        Encoding.UTF8.GetBytes(Observation).CopyTo(raw, 0);

        var result = engine.ToOpenEhr(raw, FhirVersion.R4, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.InputLimit, FhirConnectIssueSeverity.Error)]);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        (InboundHarness.Value(result).Content ?? []).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnUndefinedJsonElement_WhenConverted_ThenTheArgumentIsRejected()
    {
        var engine = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate);

        Should.Throw<ArgumentException>(() => engine.ToOpenEhr(default(JsonElement), FhirVersion.R4, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId)));
    }

    [Fact]
    public void GivenABundleNamingTwoSubjects_WhenConverted_ThenNoSourceIsReadAndTheRejectionIsPositionedValueFree()
    {
        var bundle = """
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","code":{"text":"x"},"subject":{"reference":"Patient/SECRET-ONE"}}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","code":{"text":"x"},"subject":{"reference":"Patient/SECRET-TWO"}}}]}
            """;

        var result = InboundHarness.Run(BareRepository(), PlanTemplate.BareTemplate, bundle);

        InboundHarness.Codes(result).ShouldBe([(FhirConnectIssueCodes.InvalidValue, FhirConnectIssueSeverity.Error)]);
        result.Issues[0].FhirPath.ShouldBe("Bundle.entry");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        (InboundHarness.Value(result).Content ?? []).ShouldBeEmpty();
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenATemplateTheCallerMetadataCannotSatisfy_WhenConverted_ThenTheCandidateIsFatalAndNotReturned()
    {
        // The bounded template requires a health care facility, which this caller does not give.
        var repository = InboundHarness.Repository(PlanTemplate.BoundedTemplateId, "openEHR-EHR-COMPOSITION.plan_bounds.v1", "Observation", string.Empty);

        var result = InboundHarness.Run(repository, PlanTemplate.BoundedTemplate, Observation);

        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal && issue.Code == FhirConnectIssueCodes.TemplateConstraint);
    }

    [Fact]
    public void GivenANullTemplateInTheCollection_WhenTheEngineIsCreated_ThenTheArgumentIsRejected()
    {
        Should.Throw<ArgumentException>(() => new FhirConnectEngine(BareRepository(), null, [PlanTemplate.BareTemplate, null!]));
    }
}
