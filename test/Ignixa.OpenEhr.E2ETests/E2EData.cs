// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>The vendored template and composition, plus small builders for the RM values the tests send.</summary>
internal static class E2EData
{
    public const string TemplateId = "nested.en.v1";
    public const string CompositionName = "Nesting";
    public const string CompositionArchetypeId = "openEHR-EHR-COMPOSITION.nesting.v1";
    public const string InstructionArchetypeId = "openEHR-EHR-INSTRUCTION.nested.v1";

    /// <summary>The operational template XML, as vendored.</summary>
    public static string TemplateXml() => File.ReadAllText(FixturePath("nested.opt"));

    /// <summary>A new instance of the vendored composition (template <see cref="TemplateId"/>), optionally renamed.</summary>
    public static Composition NewComposition(string? name = null)
    {
        Composition composition = OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(FixturePath("nested.en.v1__full_without_links.json")));
        if (name is not null)
        {
            composition.Name = new DvText { Value = name };
        }

        return composition;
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
