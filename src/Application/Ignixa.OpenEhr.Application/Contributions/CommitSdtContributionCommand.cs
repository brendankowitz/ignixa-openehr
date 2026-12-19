// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Commits a contribution whose composition versions carry FLAT or STRUCTURED data (<c>POST /ehr/{ehr_id}/contribution</c>
/// with a canonical JSON envelope whose <c>versions[i].data</c> are in the simplified format of the request's media type,
/// and one template-id header), all or nothing, with the outcomes of <see cref="CommitContributionCommand"/> and those of
/// the data's reads (see <see cref="CommitSdtContributionHandler"/>). <paramref name="TemplateId"/> (compared ordinally) and
/// <paramref name="Shape"/> are the request's one template and format, which every version's data must have.
/// <paramref name="Audit"/> and <paramref name="ContributionUid"/> are as for the canonical contribution.
/// </summary>
public sealed record CommitSdtContributionCommand(
    TenantId TenantId,
    Guid EhrId,
    string TemplateId,
    SdtShape Shape,
    IReadOnlyList<SdtContributionVersion> Versions,
    AuditInput Audit,
    Guid? ContributionUid = null) : IRequest<OpenEhrResult<SdtContributionView>>;
