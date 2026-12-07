// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>A committed contribution and the version writes it applied, in commit order.</summary>
internal sealed record CommittedContribution(ContributionRecord Record, IReadOnlyList<VersionWrite> Writes);