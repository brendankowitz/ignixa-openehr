// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One entry of <c>composition-differences.json</c>: a narrow classifier for canonical differences that a documented
/// divergence explains. <see cref="Id"/> is a bullet id of the Sdt README's Divergences section. A difference is covered
/// when its stack, format, case, change and member match; it is classified when the named predicate
/// (<see cref="CompositionOraclePredicates"/>) also holds on both sides and on the wire. <see cref="ExpectedHits"/> pins
/// the number of differences the rule classifies per <c>stack/format</c> (such as <c>A/flat</c>).
/// </summary>
/// <param name="Id">The rule id, unique in the table and a README divergence id.</param>
/// <param name="Stacks">The stacks the rule applies to (<c>A</c>, <c>C</c>).</param>
/// <param name="Formats">The wire formats the rule applies to.</param>
/// <param name="OwnerType">The RM type of the object at the start of <see cref="RelativeMember"/>.</param>
/// <param name="RelativeMember">The registered attribute path from that object to the differing member, such as <c>origin/value</c>.</param>
/// <param name="Changes">The changes the rule accepts.</param>
/// <param name="Predicate">The name of a condition in <see cref="CompositionOraclePredicates"/>.</param>
/// <param name="ExpectedHits">The pinned classification counts per <c>stack/format</c>; every scope of the rule is listed.</param>
/// <param name="Note">What the rule accepts, for a reader of the table.</param>
/// <param name="Cases">The case ids the rule is limited to, or <see langword="null"/> for every case.</param>
internal sealed record CompositionOracleRule(
    string Id,
    IReadOnlyList<string> Stacks,
    IReadOnlyList<CompositionOracleFormat> Formats,
    string OwnerType,
    string RelativeMember,
    IReadOnlyList<CompositionChange> Changes,
    string Predicate,
    IReadOnlyDictionary<string, int> ExpectedHits,
    string Note,
    IReadOnlyList<string>? Cases = null)
{
    /// <summary>The key of a <see cref="ExpectedHits"/> entry.</summary>
    public static string Scope(string stack, CompositionOracleFormat format) => stack + "/" + (format == CompositionOracleFormat.Flat ? "flat" : "structured");

    /// <summary>Returns <see langword="true"/> when the scope, change and member of <paramref name="difference"/> match.</summary>
    public bool Covers(CompositionDifference difference)
    {
        string[] member = RelativeMember.Split('/');
        var steps = difference.Steps;
        return Stacks.Contains(difference.Comparison.Case.Stack)
            && Formats.Contains(difference.Comparison.Format)
            && (Cases is null || Cases.Contains(difference.Comparison.Case.Case))
            && Changes.Contains(difference.Change)
            && steps.Length >= member.Length
            && steps[^member.Length].OwnerType == OwnerType
            && member.Select((attribute, index) => steps[steps.Length - member.Length + index].Attribute == attribute).All(equal => equal);
    }

    public bool Matches(CompositionDifference difference) => Covers(difference) && CompositionOraclePredicates.Evaluate(Predicate, difference);
}
