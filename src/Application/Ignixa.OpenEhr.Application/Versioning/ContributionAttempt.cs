// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// A contribution the committer submitted and the store's unmapped answer (see
/// <see cref="ContributionCommitter.CommitIngestionAsync"/>): the caller decides whether a failed precondition is a
/// problem, a replay or a reason to plan again.
/// </summary>
/// <param name="Result">What the store answered; only <see cref="CommitResult.Committed"/> applied anything.</param>
/// <param name="Writes">The version writes submitted, in commit order.</param>
internal sealed record ContributionAttempt(CommitResult Result, IReadOnlyList<VersionWrite> Writes);
