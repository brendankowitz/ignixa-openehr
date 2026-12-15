// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The vendored template and composition, plus small builders for the RM values the tests send. The fixtures are rewritten
/// in memory to a template id that is unique to this run, so no test depends on what an earlier run (or another process)
/// left in the stack; the vendored files are never touched.
/// </summary>
internal static class E2EData
{
    public const string CompositionName = "Nesting";
    public const string CompositionArchetypeId = "openEHR-EHR-COMPOSITION.nesting.v1";
    public const string InstructionArchetypeId = "openEHR-EHR-INSTRUCTION.nested.v1";

    private const string FixtureTemplateId = "nested.en.v1";
    private static readonly XNamespace OpenEhrXml = "http://schemas.openehr.org/v1";

    /// <summary>This run's template id: the fixture's id plus an 8-hex-digit run id.</summary>
    public static string TemplateId { get; } = FixtureTemplateId + ".e2e-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>The operational template XML with every template id rewritten to <see cref="TemplateId"/>. It has no XML declaration.</summary>
    public static string TemplateXml()
    {
        XDocument document = XDocument.Load(FixturePath("nested.opt"));
        foreach (XElement? value in document.Descendants(OpenEhrXml + "template_id").Select(id => id.Element(OpenEhrXml + "value")))
        {
            if (value?.Value == FixtureTemplateId)
            {
                value.Value = TemplateId;
            }
        }

        return document.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>A new instance of the vendored composition for template <see cref="TemplateId"/>, optionally renamed.</summary>
    public static Composition NewComposition(string? name = null)
    {
        JsonNode root = JsonNode.Parse(File.ReadAllBytes(FixturePath("nested.en.v1__full_without_links.json")))!;
        RewriteTemplateIds(root);
        Composition composition = OpenEhrJson.Deserialize<Composition>(root.ToJsonString());
        if (name is not null)
        {
            composition.Name = new DvText { Value = name };
        }

        return composition;
    }

    private static void RewriteTemplateIds(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["template_id"] is JsonObject id && id["value"]?.GetValue<string>() == FixtureTemplateId)
                {
                    id["value"] = TemplateId;
                }

                foreach (JsonNode? child in obj.Select(property => property.Value))
                {
                    if (child is not null)
                    {
                        RewriteTemplateIds(child);
                    }
                }

                break;
            case JsonArray array:
                foreach (JsonNode? child in array)
                {
                    if (child is not null)
                    {
                        RewriteTemplateIds(child);
                    }
                }

                break;
        }
    }

    /// <summary>An EHR_STATUS, with a subject carrying the given external reference when both parts are given.</summary>
    public static EhrStatus NewEhrStatus(string? subjectId = null, string? subjectNamespace = null) => new()
    {
        Name = new DvText { Value = "EHR Status" },
        ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
        Subject = new PartySelf
        {
            ExternalRef = subjectId is null || subjectNamespace is null
                ? null
                : new PartyRef { Id = new GenericId { Value = subjectId, Scheme = "e2e" }, Namespace = subjectNamespace, Type = "PERSON" },
        },
        IsQueryable = true,
        IsModifiable = true,
    };

    /// <summary>A contribution that creates <paramref name="composition"/> as one complete version.</summary>
    public static OpenEhrNewContribution NewContribution(Composition composition)
    {
        var audit = new OpenEhrUpdateAudit(Coded("creation", "249"), new PartyIdentified { Name = "E2E tests" });
        return new OpenEhrNewContribution([new OpenEhrUpdateVersion(composition, Coded("complete", "532"), audit)], audit);
    }

    private static DvCodedText Coded(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
    };

    private static string FixturePath(string fileName) => Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
}
