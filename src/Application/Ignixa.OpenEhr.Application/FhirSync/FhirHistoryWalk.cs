// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The outcome of <see cref="FhirHistoryWalker.WalkAsync"/>: every entry of the window, or why the walk stopped. A
/// stopped walk read only part of the window, so its run must not advance the checkpoint. The hierarchy is closed.
/// </summary>
internal abstract record FhirHistoryWalk
{
    private FhirHistoryWalk()
    {
    }

    /// <summary>Every page of the window was read.</summary>
    /// <param name="Entries">The window's entries, oldest first (see <see cref="FhirHistoryWalker"/>).</param>
    /// <param name="PagesRead">How many pages were read.</param>
    /// <param name="Skipped">One fixed reason per entry that was not usable, in page order.</param>
    public sealed record Completed(IReadOnlyList<FhirHistoryEntry> Entries, int PagesRead, IReadOnlyList<string> Skipped)
        : FhirHistoryWalk;

    /// <summary>The walk stopped before the end of the window.</summary>
    /// <param name="Reason">A fixed sentence.</param>
    /// <param name="PagesRead">How many pages were requested, including one that stopped the walk.</param>
    public sealed record Stopped(string Reason, int PagesRead) : FhirHistoryWalk;
}
