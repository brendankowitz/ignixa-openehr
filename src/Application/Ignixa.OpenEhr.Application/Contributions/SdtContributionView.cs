// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Sdt;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// A contribution committed from simplified-format data, and the warnings of the reads that committed it and of the web
/// template they used.
/// </summary>
/// <param name="Contribution">
/// The committed contribution, as the canonical contribution answers it: its versions are OBJECT_REFs, with no data, so it
/// is rendered in any representation without a codec, and read back with <see cref="GetContributionQuery"/>.
/// </param>
/// <param name="Warnings">
/// The warnings of every payload's read, counted together by code (<see cref="SdtWarningCount"/>), so a read count can reach
/// the sum of the payloads' warning counts rather than one read's issue limit; and the warnings of the one web template the
/// committed attempt read them with, counted once however many payloads there were (none when no payload has data). Empty
/// when there were none.
/// </param>
public sealed record SdtContributionView(ContributionView Contribution, ImmutableArray<SdtWarningCount> Warnings);
