// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One entry of <c>oracle-differences.json</c>: a narrow classifier for differences that a documented divergence
/// (<see cref="Divergence"/>, an id in the Sdt README's Divergences section) explains. A difference is covered when its
/// change and member match; it is classified when the named condition (<see cref="Where"/>) also holds.
/// </summary>
/// <param name="Id">The rule id, unique in the table.</param>
/// <param name="Divergence">The id of the README divergence that explains the difference.</param>
/// <param name="Members">Member patterns (<see cref="OracleMember.Matches"/>); a node-level difference must match one.</param>
/// <param name="Changes">The changes the rule accepts.</param>
/// <param name="Where">The name of a condition in <see cref="OraclePredicates"/>, or <see langword="null"/> for none.</param>
/// <param name="Note">What the rule accepts, for a reader of the table.</param>
internal sealed record OracleRule(string Id, string Divergence, IReadOnlyList<string> Members, IReadOnlyList<OracleChange> Changes, string? Where, string Note)
{
    /// <summary>Returns <see langword="true"/> when the change and member of <paramref name="difference"/> match the rule.</summary>
    public bool Covers(OracleDifference difference) =>
        difference.AqlPath is not null && Changes.Contains(difference.Change) && Members.Any(difference.Member.Matches);

    public bool Matches(OracleDifference difference) =>
        Covers(difference) && (Where is null || OraclePredicates.Evaluate(Where, difference));
}
