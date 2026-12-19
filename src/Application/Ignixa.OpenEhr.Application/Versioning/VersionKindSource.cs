// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Where a <see cref="VersionPlan"/>'s kind comes from, which decides how <see cref="ContributionCommitter"/> answers a
/// stored target of another kind.
/// </summary>
internal enum VersionKindSource
{
    /// <summary>The route asserted the kind: a target of another kind is "not found".</summary>
    Route,

    /// <summary>The content implies the kind: a target of another kind is invalid input.</summary>
    Content,

    /// <summary>
    /// A contribution delete without content: the stored kind of its preceding version decides. A COMPOSITION or the
    /// directory's FOLDER is deleted; the plan's kind is the implied COMPOSITION until the committer has read the
    /// preceding version, so a missing target is a missing composition and any other kind (an EHR_STATUS) a kind mismatch.
    /// </summary>
    Preceding,
}
