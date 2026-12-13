// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The members one projection dropped from one value: every drop is counted, and the first ones are kept as compact
/// <see cref="MemberPath"/> records while their nodes fit <paramref name="retainLimit"/> (a share of the plan's
/// conversion-wide allowance, see <c>OpenEhrWritePlan.MaxRetainedDropNodes</c>). A drop that does not fit is still
/// counted, so the issue list's summary and the fidelity still see it. Owned by one admission; not thread-safe.
/// </summary>
/// <param name="retainLimit">The most path nodes this value's kept records may hold, counting each record's depth.</param>
internal sealed class ProjectionDrops(int retainLimit)
{
    private readonly List<MemberPath> _retained = [];

    /// <summary>Gets the kept records, in the order the walk dropped them.</summary>
    public IReadOnlyList<MemberPath> Retained => _retained;

    /// <summary>Gets how many members were dropped, kept or not.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the path nodes the kept records were charged (each record its depth, shared ancestors included).</summary>
    public int RetainedNodes { get; private set; }

    public void Add(MemberPath member)
    {
        Count++;
        if (member.Depth <= retainLimit - RetainedNodes)
        {
            _retained.Add(member);
            RetainedNodes += member.Depth;
        }
    }
}
