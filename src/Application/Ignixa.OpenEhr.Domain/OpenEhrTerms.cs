// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Codes and rubrics of the openEHR terminology groups used by version audits: <c>audit change type</c>
/// and <c>version lifecycle state</c>. Codes are strings, as in <c>CODE_PHRASE.code_string</c>. The lookups give the
/// canonical rubric of a code, so a <c>DV_CODED_TEXT</c> can be rendered from a stored code alone.
/// </summary>
public static class OpenEhrTerms
{
    /// <summary>The terminology id of the openEHR terminology.</summary>
    public const string TerminologyId = "openehr";

    public const string Creation = "249";
    public const string Amendment = "250";
    public const string Modification = "251";
    public const string Synthesis = "252";
    public const string Unknown = "253";
    public const string Deleted = "523";
    public const string Attestation = "666";

    public const string CreationRubric = "creation";
    public const string AmendmentRubric = "amendment";
    public const string ModificationRubric = "modification";
    public const string SynthesisRubric = "synthesis";
    public const string UnknownRubric = "unknown";
    public const string DeletedRubric = "deleted";
    public const string AttestationRubric = "attestation";

    public const string Complete = "532";
    public const string Incomplete = "553";

    /// <summary>The version lifecycle state <c>deleted</c>; the same code as the change type <see cref="Deleted"/>.</summary>
    public const string LifecycleDeleted = "523";

    public const string CompleteRubric = "complete";
    public const string IncompleteRubric = "incomplete";
    public const string LifecycleDeletedRubric = "deleted";

    /// <summary>
    /// Looks up the rubric of an <c>audit change type</c> code (codes compare ordinally); false for any other code.
    /// </summary>
    public static bool TryGetChangeTypeRubric(string code, [NotNullWhen(true)] out string? rubric)
    {
        ArgumentNullException.ThrowIfNull(code);
        rubric = code switch
        {
            Creation => CreationRubric,
            Amendment => AmendmentRubric,
            Modification => ModificationRubric,
            Synthesis => SynthesisRubric,
            Unknown => UnknownRubric,
            Deleted => DeletedRubric,
            Attestation => AttestationRubric,
            _ => null,
        };
        return rubric is not null;
    }

    /// <summary>
    /// Looks up the rubric of a <c>version lifecycle state</c> code (codes compare ordinally); false for any other code.
    /// </summary>
    public static bool TryGetLifecycleStateRubric(string code, [NotNullWhen(true)] out string? rubric)
    {
        ArgumentNullException.ThrowIfNull(code);
        rubric = code switch
        {
            Complete => CompleteRubric,
            Incomplete => IncompleteRubric,
            LifecycleDeleted => LifecycleDeletedRubric,
            _ => null,
        };
        return rubric is not null;
    }
}
