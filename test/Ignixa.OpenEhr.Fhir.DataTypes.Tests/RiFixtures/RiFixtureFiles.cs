// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// Reads the vendored RI fixtures (copied to <c>ri-fixtures/</c> in the test output) and translates between their
/// JSON and the converter's inputs and outputs. Every translation here is a shape change only: the openEHR side is
/// read and written with the canonical JSON reader and writer, and the FHIR side is wrapped in a
/// <see cref="FhirValue"/> exactly as authored.
/// </summary>
internal static class RiFixtureFiles
{
    public const string OpenEhrSuffix = ".openehr.json";
    public const string FhirSuffix = ".fhir.json";
    public const string PairingSuffix = ".pairing.json";

    /// <summary>The RI fixtures are authored against R5 (e.g. <c>Attachment.size</c> as an integer64 string).</summary>
    public const FhirVersion Version = FhirVersion.R5;

    public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "ri-fixtures");

    public static IEnumerable<string> MappingFolders() =>
        Directory.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal);

    /// <summary>The pair stems of a mapping folder: every stem with an <c>.openehr.json</c> side.</summary>
    public static IEnumerable<string> Stems(string mapping) =>
        Directory.EnumerateFiles(Path.Combine(Root, mapping), "*" + OpenEhrSuffix)
            .Select(f => Path.GetFileName(f)[..^OpenEhrSuffix.Length])
            .Order(StringComparer.Ordinal);

    public static JsonNode Read(string mapping, string stem, string suffix) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Root, mapping, stem + suffix)))
        ?? throw new InvalidDataException($"{mapping}/{stem}{suffix} is JSON null.");

    /// <summary>The <c>.pairing.json</c> sidecar, or <see langword="null"/> when the pair claims both directions.</summary>
    public static JsonObject? ReadPairing(string mapping, string stem) =>
        File.Exists(Path.Combine(Root, mapping, stem + PairingSuffix)) ? Read(mapping, stem, PairingSuffix).AsObject() : null;

    /// <summary>The directions a pair claims: those its sidecar names, or both when it has none.</summary>
    public static IReadOnlyList<RiDirection> Claimed(string mapping, string stem) =>
        ReadPairing(mapping, stem) is { } pairing
            ? pairing["directions"]!.AsArray().Select(d => ParseDirection(d!.GetValue<string>())).ToList()
            : [RiDirection.ToFhir, RiDirection.ToOpenEhr];

    public static RiDirection ParseDirection(string direction) => direction switch
    {
        "toFhir" => RiDirection.ToFhir,
        "toOpenehr" => RiDirection.ToOpenEhr,
        _ => throw new InvalidDataException($"Unknown RI direction '{direction}'."),
    };

    /// <summary>The openEHR side as the object the converter takes: an RM object, a CLR primitive, or a <see cref="NullFlavour"/>.</summary>
    /// <param name="mapping">The RI mapping id.</param>
    /// <param name="rmType">
    /// The mapping's RM type. Used where the fixture's <c>_type</c> is not enough: a bare <c>DV_INTERVAL</c> needs
    /// its closure, and a primitive has no <c>_type</c>.
    /// </param>
    /// <param name="json">The fixture's openEHR side.</param>
    public static object ReadOpenEhr(string mapping, string rmType, JsonNode json) => rmType switch
    {
        "Integer" => json.GetValue<int>(),
        "Integer64" => json.GetValue<long>(),
        "Real" => json.GetValue<double>(),
        "NULL_FLAVOUR" => new NullFlavour(OpenEhrJson.Deserialize<DvCodedText>(json.ToJsonString())),
        _ when rmType.Contains('<', StringComparison.Ordinal) => OpenEhrJson.Deserialize(json.ToJsonString(), rmType),
        _ => OpenEhrJson.Deserialize(json.ToJsonString(), json["_type"]?.GetValue<string>() ?? throw new InvalidDataException($"{mapping} openEHR fixture has no _type.")),
    };

    /// <summary>The canonical JSON of a converted openEHR value, in the same shape <see cref="ReadOpenEhr"/> takes.</summary>
    public static JsonNode WriteOpenEhr(object value) => value switch
    {
        int integer => JsonValue.Create(integer),
        long integer64 => JsonValue.Create(integer64),
        double real => JsonValue.Create(real),
        NullFlavour nullFlavour => JsonNode.Parse(OpenEhrJson.Serialize(nullFlavour.Value))!,
        _ => JsonNode.Parse(OpenEhrJson.Serialize(value))!,
    };

    /// <summary>The FHIR side as a <see cref="FhirValue"/>, unwrapping the RI's primitive envelope where the mapping uses one.</summary>
    public static FhirValue ReadFhir(string fhirType, bool primitiveEnvelope, JsonNode json)
    {
        if (!primitiveEnvelope)
        {
            return new FhirValue(fhirType, Version, json.DeepClone(), primitiveElement: null);
        }

        var envelope = json.AsObject();
        JsonObject element = [];
        foreach (var (name, member) in envelope.Where(m => m.Key != "value"))
        {
            element[name] = member?.DeepClone();
        }

        return new FhirValue(fhirType, Version, envelope["value"]!.DeepClone(), element.Count == 0 ? null : element);
    }

    /// <summary>The JSON of a produced FHIR value, in the RI's shape: the envelope when the mapping or the value has a primitive element.</summary>
    public static JsonNode WriteFhir(FhirValue value, bool primitiveEnvelope)
    {
        if (!primitiveEnvelope && value.PrimitiveElement is null)
        {
            return value.Value.DeepClone();
        }

        JsonObject envelope = new() { ["value"] = value.Value.DeepClone() };
        foreach (var (name, member) in value.PrimitiveElement ?? [])
        {
            envelope[name] = member?.DeepClone();
        }

        return envelope;
    }
}
