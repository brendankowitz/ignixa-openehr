// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>A container cardinality waiting for the final ids of the drafts it counts (design C.10).</summary>
/// <param name="Min">The minimum number of members.</param>
/// <param name="Max">The maximum number of members, <c>-1</c> when unbounded.</param>
/// <param name="Members">The <see cref="WebTemplateDraft.Serial"/> of each draft the attribute's alternatives produced.</param>
internal sealed record WebTemplatePendingCardinality(int Min, int Max, IReadOnlyList<int> Members);
