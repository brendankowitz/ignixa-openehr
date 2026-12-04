// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The root of an archetype used within the template (OPT <c>C_ARCHETYPE_ROOT</c>). Its term
/// definitions are the term scope for every node below it, down to the next nested archetype root.
/// </summary>
public sealed class CArchetypeRoot : CComplexObject
{
    internal CArchetypeRoot(
        string rmTypeName,
        string? nodeId,
        Interval<int> occurrences,
        IReadOnlyList<CAttribute> children,
        string archetypeId,
        string? templateId,
        IReadOnlyDictionary<string, ArchetypeTerm> termDefinitions,
        IReadOnlyList<TermBinding> termBindings)
        : base(rmTypeName, nodeId, occurrences, children)
    {
        ArchetypeId = archetypeId;
        TemplateId = templateId;
        TermDefinitions = termDefinitions;
        TermBindings = termBindings;
    }

    /// <summary>Gets the archetype id, such as <c>openEHR-EHR-OBSERVATION.blood_pressure.v2</c>.</summary>
    public string ArchetypeId { get; }

    /// <summary>Gets the optional template id recorded on the root, or <see langword="null"/>.</summary>
    public string? TemplateId { get; }

    /// <summary>
    /// Gets this root's flattened term definitions by at-code (ordinal). OPT 1.4 writes them without a
    /// language: they are in the template's <see cref="OperationalTemplate.Language"/>.
    /// </summary>
    public IReadOnlyDictionary<string, ArchetypeTerm> TermDefinitions { get; }

    /// <summary>Gets this root's term bindings, in document order.</summary>
    public IReadOnlyList<TermBinding> TermBindings { get; }
}
