// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The refusal codes only example generation raises, with their fixed messages. Each refusal is at <c>/</c>: a template
/// path would quote the template's node ids, and the example has no field of its own to point at. Generation also
/// refuses with the format's own codes (<c>unresolved-term</c>, <c>unsupported-template</c>, the limit codes) and,
/// through the reading pipeline it feeds, with any read refusal.
/// </summary>
internal static class ExampleIssueCodes
{
    /// <summary>A required value has no admissible choice the template or the caller's terms supply (an unlisted code, a quantity without units).</summary>
    public const string MissingEvidence = "missing-evidence";

    /// <summary>A required value or count cannot satisfy its constraint (a pattern, an empty range, occurrences that exceed a cardinality).</summary>
    public const string UnsatisfiableConstraint = "unsatisfiable-constraint";

    /// <summary>A required branch has no field form an example can take (an unfilled slot, a type read only as a fragment, a structure with no route).</summary>
    public const string UnsupportedBranch = "unsupported-branch";

    public const string MissingEvidenceMessage = "No admissible example value is known.";
    public const string UnsatisfiableConstraintMessage = "The template constraint cannot be satisfied.";
    public const string UnsupportedBranchMessage = "A required template branch has no example form.";

    /// <summary>A refusal with one of this type's codes, or the format's <c>unresolved-term</c>.</summary>
    public static SdtRefusalException Refuse(string code) => SdtRefusals.Refuse(code, MessageOf(code), ordinal: null);

    private static string MessageOf(string code) => code switch
    {
        MissingEvidence => MissingEvidenceMessage,
        UnsatisfiableConstraint => UnsatisfiableConstraintMessage,
        UnsupportedBranch => UnsupportedBranchMessage,
        SdtIssueCodes.UnresolvedTerm => SdtIssueCodes.UnresolvedTermMessage,
        _ => throw new ArgumentOutOfRangeException(nameof(code), "Not an example refusal code."),
    };
}
