// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Inline mapping sets, caller contexts and sources for focused FHIR → openEHR engine tests.</summary>
internal static class InboundHarness
{
    /// <summary>A context <c>T</c> whose start model <c>start</c> reads <paramref name="resource"/> into <paramref name="archetype"/>.</summary>
    public static FhirConnectRepository Repository(string templateId, string archetype, string? resource, string mappings, string? preprocessor = null, params FhirConnectSource[] models) =>
        EngineHarness.Load([
            EngineHarness.MapModel("start", archetype, resource, mappings, preprocessor),
            .. models,
            EngineHarness.Context("start", ["start", .. models.Select(model => NameOf(model.Path))], templateId: templateId),
        ]);

    public static FhirConnectEngine Engine(FhirConnectRepository repository, params OperationalTemplate[] templates) => new(repository, null, templates);

    /// <summary>The fixed caller metadata of <see cref="PlanFixture.Context"/> for <paramref name="templateId"/>.</summary>
    public static ConstructionContext Context(string templateId) => PlanFixture.Context() with { TemplateId = templateId };

    public static ResourceJsonNode Node(string json, FhirVersion? version = FhirVersion.R4) => new(JsonNode.Parse(json)!.AsObject(), version);

    public static FhirConnectResult<Composition> Run(FhirConnectRepository repository, OperationalTemplate template, string json, ConstructionContext? context = null) =>
        Engine(repository, template).ToOpenEhr(Node(json), template.TemplateId, context ?? Context(template.TemplateId));

    public static Composition Value(FhirConnectResult<Composition> result) => result.Value.ShouldNotBeNull(Describe(result));

    public static string Describe(FhirConnectResult<Composition> result) => string.Join("\n", result.Issues);

    public static (string Code, FhirConnectIssueSeverity Severity)[] Codes(FhirConnectResult<Composition> result) =>
        [.. result.Issues.Select(issue => (issue.Code, issue.Severity))];

    public static IReadOnlyList<object> Select(Composition composition, string path) => PlanFixture.Select(composition, path);

    /// <summary>The issues other than coverage warnings (<c>unmapped-source</c>).</summary>
    public static FhirConnectIssue[] Mapped(FhirConnectResult<Composition> result) =>
        [.. result.Issues.Where(issue => issue.Code != FhirConnectIssueCodes.UnmappedSource)];

    /// <summary>Asserts that no issue carries <paramref name="marker"/> in its message or paths.</summary>
    public static void ShouldNotDisclose(FhirConnectResult<Composition> result, string marker)
    {
        foreach (var issue in result.Issues)
        {
            issue.Message.ShouldNotContain(marker);
            (issue.FhirPath ?? string.Empty).ShouldNotContain(marker);
            (issue.OpenEhrPath ?? string.Empty).ShouldNotContain(marker);
            (issue.DataTypeIssue?.Message ?? string.Empty).ShouldNotContain(marker);
            (issue.DataTypeIssue?.Path ?? string.Empty).ShouldNotContain(marker);
            (issue.DataTypeIssue?.LedgerRow ?? string.Empty).ShouldNotContain(marker);
        }
    }

    private static string NameOf(string path) => Path.GetFileNameWithoutExtension(path);
}
