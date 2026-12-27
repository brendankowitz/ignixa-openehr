// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// One version of a simplified-format contribution (<see cref="CommitSdtContributionCommand"/>), as
/// <see cref="ContributionVersionInput"/> is one of a canonical contribution: its <c>commit_audit</c> (change type and
/// lifecycle state included) decides the operation, and <see cref="PrecedingVersionUid"/> names the version it replaces.
/// A creation (249) or an update of a composition (250, 251, 252) carries its COMPOSITION as FLAT or STRUCTURED
/// <see cref="Data"/>, in the template and shape of the command; a deletion (523) carries none. The data is always a
/// composition: a contribution cannot update an EHR_STATUS or a FOLDER through a simplified format.
/// </summary>
/// <param name="Data">The composition, as the request carries it; null exactly for a deletion.</param>
/// <param name="PrecedingVersionUid">The version an update or deletion replaces; null for a creation.</param>
/// <param name="Audit">The version's audit.</param>
public sealed record SdtContributionVersion(SdtBody? Data, ObjectVersionId? PrecedingVersionUid, AuditInput Audit);
