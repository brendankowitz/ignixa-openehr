// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// The identity a materialized LOCATABLE takes from its template route: <c>archetype_node_id</c>, <c>ARCHETYPED</c> and
/// the derived name. These are short restatements of the openEHR RM 1.1.0 rules (Common IM, LOCATABLE and ARCHETYPED),
/// as design section 6 states them, not copies of <c>Ignixa.OpenEhr.Paths</c>: decision 1a (design section 11, option A)
/// keeps them in Sdt until follow-up M1-F28 moves both Sdt and the composition builder onto one public helper. The
/// parity test over the template corpus pins them to the composition builder. Names come from the same generated web
/// template the FLAT keys bind to; a level the web template collapses has no node, so its name comes from the OPT terms.
/// </summary>
internal static class SdtLocatableIdentity
{
    private const string Local = "local";
    private const string NameAttribute = "name";

    /// <summary>
    /// RM LOCATABLE.archetype_node_id (design section 6): the definition's archetype id at the composition, else the node
    /// id of the use site (the archetype id at an archetype root; the use site, not the target, for an internal reference).
    /// Never the web template id.
    /// </summary>
    public static string? NodeId(OperationalTemplate template, WebTemplateRouteStep? step) =>
        step is null ? template.Definition.ArchetypeId : step.Predicate;

    /// <summary>
    /// RM ARCHETYPED at an archetype root, else <see langword="null"/> (design section 6): <c>archetype_id</c> is the use
    /// site's archetype id; <c>template_id</c> is the template's id on the composition and below only a nonblank
    /// template id of the nested archetype root (no blanket child template id); <c>rm_version</c> is the RM release these
    /// types implement, <see cref="RmRelease.Version"/>.
    /// </summary>
    public static Archetyped? Details(OperationalTemplate template, WebTemplateRouteStep? step) =>
        (step is null ? template.Definition : step.UseSite) is CArchetypeRoot root ? Details(root, step is null ? template.TemplateId : root.TemplateId) : null;

    /// <summary>RM ARCHETYPED of an archetype root used below the composition: its archetype id and its own nonblank template id.</summary>
    public static Archetyped Details(CArchetypeRoot root) => Details(root, root.TemplateId);

    private static Archetyped Details(CArchetypeRoot root, string? templateId) => new()
    {
        ArchetypeId = new ArchetypeId { Value = root.ArchetypeId },
        TemplateId = string.IsNullOrWhiteSpace(templateId) ? null : new TemplateId { Value = templateId },
        RmVersion = RmRelease.Version,
    };

    /// <summary>
    /// True when explicit archetype details <paramref name="actual"/> keep the identity of a route whose derived details are
    /// <paramref name="derived"/> (design section 6): the same archetype id; on the composition the template's id; below, a
    /// declared template id agrees with the use site's, or, where the use site declares none, is the enclosing template's
    /// (or absent). A route that derives none (not an archetype root) admits none. The RM version is free.
    /// </summary>
    public static bool KeepsIdentity(OperationalTemplate template, Archetyped actual, Archetyped? derived, bool isRoot)
    {
        string? templateId = actual.TemplateId?.Value;
        return derived is not null
            && actual.ArchetypeId?.Value == derived.ArchetypeId?.Value
            && (isRoot ? templateId == template.TemplateId : templateId is null || templateId == (derived.TemplateId?.Value ?? template.TemplateId));
    }

    /// <summary>
    /// The name of a retained web template node's instance (design section 6: a selected listed or coded name, else the
    /// scoped term): the node's name in <paramref name="language"/>, else in the template's default language, coded
    /// <c>local</c> when a coded name constraint listed it. <see langword="null"/> when the node has no name, which the
    /// caller reports rather than falling back to a display id.
    /// </summary>
    public static DvText? NodeName(WebTemplate template, WebTemplateNode node, string language, SdtLedger ledger)
    {
        string? text = Localized(node.LocalizedNames, language, ledger) ?? Localized(node.LocalizedNames, template.DefaultLanguage, ledger);
        return Named(text, node.NameCode);
    }

    /// <summary>The composition's name: the term of the definition's root code, not the web template root's name (the template id).</summary>
    public static DvText? RootName(OperationalTemplate template, string language, string defaultLanguage, SdtLedger ledger)
    {
        CArchetypeRoot definition = template.Definition;
        return definition.NodeId is { } code ? Named(Term(template, definition, code, language, defaultLanguage, ledger), null) : null;
    }

    /// <summary>
    /// The name of a level the web template collapses (design section 6, hidden wrappers): a unique constant listed by
    /// its own name constraint (a closed text list, or local codes), else the term of its node id in its owning archetype.
    /// <see langword="null"/> when neither is unique.
    /// </summary>
    public static DvText? LevelName(OperationalTemplate template, WebTemplateRouteStep step, string language, string defaultLanguage, SdtLedger ledger)
    {
        CArchetypeRoot? owner = step.UseSite as CArchetypeRoot ?? step.OwningRoot;
        string? code = (step.UseSite as CArchetypeRoot)?.NodeId ?? step.UseSite?.NodeId;
        if (step.Effective is { } effective && effective.FindAttributes(NameAttribute).Count > 0)
        {
            return ListedName(template, effective, owner, language, defaultLanguage, ledger);
        }

        return owner is not null && code is not null ? Named(Term(template, owner, code, language, defaultLanguage, ledger), null) : null;
    }

    private static DvText? ListedName(OperationalTemplate template, CObject effective, CArchetypeRoot? owner, string language, string defaultLanguage, SdtLedger ledger)
    {
        DvText? only = null;
        foreach (CAttribute attribute in effective.FindAttributes(NameAttribute))
        {
            ledger.ChargeWork(1);
            foreach (CObject name in attribute.Children)
            {
                ledger.ChargeWork(1);
                foreach (DvText candidate in Listed(template, name, owner, language, defaultLanguage, ledger))
                {
                    if (only is not null)
                    {
                        return null;
                    }

                    only = candidate;
                }
            }
        }

        return only;
    }

    private static IEnumerable<DvText> Listed(OperationalTemplate template, CObject name, CArchetypeRoot? owner, string language, string defaultLanguage, SdtLedger ledger)
    {
        string attribute = name.RmTypeName == "DV_CODED_TEXT" ? "defining_code" : "value";
        foreach (CAttribute values in name.FindAttributes(attribute))
        {
            ledger.ChargeWork(1);
            foreach (CObject value in values.Children)
            {
                ledger.ChargeWork(1);
                if (value is CPrimitiveObject { Item: CString { Pattern: null, ListOpen: not true } text })
                {
                    foreach (string listed in text.List)
                    {
                        ledger.ChargeWork(1);
                        yield return new DvText { Value = listed };
                    }
                }
                else if (value is CCodePhrase { TerminologyId: null or Local } phrase && owner is not null)
                {
                    foreach (string code in phrase.CodeList)
                    {
                        ledger.ChargeWork(1);
                        if (Term(template, owner, code, language, defaultLanguage, ledger) is { } label)
                        {
                            yield return Named(label, code)!;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// The term of <paramref name="code"/> in <paramref name="language"/>, else the default language. Each probe, a miss
    /// included, is charged one unit and its language as a key before the lookup hashes it: <see cref="SdtLedger.ChargeKey"/>
    /// alone costs nothing for a short language, and a collapsed level's listed codes are probed once per occurrence.
    /// </summary>
    private static string? Term(OperationalTemplate template, CArchetypeRoot owner, string code, string language, string defaultLanguage, SdtLedger ledger)
    {
        ledger.ChargeWork(1);
        ledger.ChargeKey(language);
        if (template.TermText(owner, code, language) is { } text)
        {
            return text;
        }

        ledger.ChargeWork(1);
        ledger.ChargeKey(defaultLanguage);
        return template.TermText(owner, code, defaultLanguage);
    }

    /// <summary>The entry of <paramref name="names"/> in <paramref name="language"/>, which is charged as a key before it is hashed.</summary>
    private static string? Localized(IReadOnlyDictionary<string, string> names, string language, SdtLedger ledger)
    {
        ledger.ChargeKey(language);
        return names.GetValueOrDefault(language);
    }

    private static DvText? Named(string? text, string? code) =>
        text is null
            ? null
            : code is null
                ? new DvText { Value = text }
                : new DvCodedText { Value = text, DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = Local }, CodeString = code } };
}
