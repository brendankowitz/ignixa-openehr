// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Parsing;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The root spellings of a web template, decided by the one rule the reader and the writer share so that whatever is
/// written can be read: the template-id root (<see cref="WebTemplateNode.Id"/> of the tree), the only spelling written,
/// and the EHRbase alias, which is only read. A template without its operational template, one that does not define a
/// composition, or one either of whose spellings is the reserved context prefix <c>ctx</c> (a FLAT <c>ctx/</c> key and a
/// STRUCTURED <c>ctx</c> member are always context) is refused with <c>unsupported-template</c> before any field is read
/// or written.
/// </summary>
/// <param name="TemplateRoot">The web template's root id, the spelling this library writes.</param>
/// <param name="ArchetypeRoot">
/// The id of the root archetype's term in the template's default language (the EHRbase root spelling), or
/// <see langword="null"/> when the term is missing or generates the template root itself.
/// </param>
internal sealed record SdtRootAdmission(string TemplateRoot, string? ArchetypeRoot)
{
    private const string Composition = "COMPOSITION";

    /// <summary>Admits <paramref name="template"/>'s root spellings, charging the term text to <paramref name="ledger"/>.</summary>
    public static SdtRootAdmission Admit(WebTemplate template, SdtLedger ledger)
    {
        if (template.Source is not { Definition: { RmTypeName: Composition } definition } source)
        {
            throw Unsupported();
        }

        string? term = definition.NodeId is { } code ? source.TermText(definition, code, template.DefaultLanguage) : null;
        string? archetypeRoot = null;
        if (term is not null)
        {
            ledger.ChargeText(term.Length);
            archetypeRoot = WebTemplateIds.FromName(term);
        }

        // When the root term generates the template id itself (Blood Pressure: "Blood Pressure" and "blood_pressure"),
        // the one spelling cannot tell an EHRbase document from a native one. It is read as the template-id root, so the
        // read-only aliases stay off: an alias then needs the explicit context path, and nothing native is reinterpreted.
        if (archetypeRoot == template.Tree.Id)
        {
            archetypeRoot = null;
        }

        // An ambiguous template is refused rather than guessed from later properties (design section 2).
        if (template.Tree.Id == FlatKeySyntax.ContextPrefix || archetypeRoot == FlatKeySyntax.ContextPrefix)
        {
            throw Unsupported();
        }

        return new SdtRootAdmission(template.Tree.Id, archetypeRoot);
    }

    private static SdtRefusalException Unsupported() =>
        SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null);
}
