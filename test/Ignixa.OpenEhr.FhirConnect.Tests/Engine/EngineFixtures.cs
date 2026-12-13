// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Loads the vendored mapping sets, compositions and templates, and reads FHIR JSON for assertions.</summary>
internal static class EngineFixtures
{
    public const string BloodPressureMappings = "vendor/openfhir-fixtures/ported/blood_pressure";
    public const string BloodPressureComposition = "vendor/openfhir-fixtures/ported/blood_pressure/blood-pressure.composition.json";
    public const string BloodPressureOpt = "vendor/openfhir-fixtures/blood_pressure/Blood Pressure.opt";
    public const string KdsMappings = "vendor/openfhir-fixtures/ported/kds-laborbericht";
    public const string KdsOpt = "vendor/openfhir-fixtures/kds/laborbericht/KDS_Laborbericht.opt";

    private static readonly Lazy<FhirConnectRepository> BloodPressure = new(() => LoadRepository(BloodPressureMappings));
    private static readonly Lazy<FhirConnectRepository> Kds = new(() => LoadRepository(KdsMappings));

    /// <summary>The purpose-of-use label every vendored KDS MII input carries (<c>v3-ActReason|HTEST</c>).</summary>
    public static SecurityLabel HtestLabel { get; } = new("http://terminology.hl7.org/CodeSystem/v3-ActReason", "HTEST");

    /// <summary>
    /// The settings of the KDS acceptance fixture: it carries <c>v3-ActReason|HTEST</c> and no other label. Test
    /// configuration only; the engine's default carries none.
    /// </summary>
    public static ToOpenEhrSettings KdsSettings { get; } = new() { CarriedSecurityLabels = new HashSet<SecurityLabel> { HtestLabel } };

    public static FhirConnectRepository BloodPressureRepository => BloodPressure.Value;

    public static FhirConnectRepository KdsRepository => Kds.Value;

    public static Composition Composition(string relativePath) =>
        OpenEhrJson.Deserialize<Composition>(File.ReadAllText(RepoRoot.Combine(relativePath)));

    public static OperationalTemplate Template(string relativePath)
    {
        using var stream = File.OpenRead(RepoRoot.Combine(relativePath));
        return OperationalTemplateParser.Parse(stream);
    }

    /// <summary>The resources of a Bundle's entries.</summary>
    public static IReadOnlyList<JsonObject> Resources(JsonObject bundle) =>
        bundle["entry"] is JsonArray entries ? [.. entries.Select(entry => entry!["resource"]!.AsObject())] : [];

    /// <summary>The items of a JSON array member, empty when absent.</summary>
    public static IReadOnlyList<JsonObject> Items(JsonNode? node, string name) =>
        node?[name] is JsonArray items ? [.. items.Select(item => item!.AsObject())] : [];

    public static string? Text(JsonNode? node, params string[] path)
    {
        foreach (var step in path)
        {
            node = node is JsonArray array ? array.FirstOrDefault()?[step] : node?[step];
        }

        return node is JsonArray first ? first.FirstOrDefault()?.GetValue<string>() : node?.GetValue<string>();
    }

    private static FhirConnectRepository LoadRepository(string relativePath)
    {
        var result = FhirConnectRepository.LoadDirectory(RepoRoot.Combine(relativePath));
        result.HasFatal.ShouldBeFalse(string.Join("\n", result.Issues));
        return result.Repository;
    }
}
