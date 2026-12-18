// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Commits a new version of a composition from a FLAT or STRUCTURED <paramref name="Body"/>
/// (<c>PUT /ehr/{ehr_id}/composition/{versioned_object_uid}</c>, <c>If-Match</c> = <paramref name="PrecedingVersionUid"/>,
/// with a simplified-format <c>Content-Type</c> and the <c>openEHR-TEMPLATE_ID</c> header), answering with the committed
/// composition in <paramref name="Output"/>. The outcomes are those of <see cref="UpdateCompositionCommand"/>, and those
/// of the body's read (see <see cref="CreateFormattedCompositionHandler"/>).
/// </summary>
public sealed record UpdateFormattedCompositionCommand(
    TenantId TenantId,
    Guid EhrId,
    Guid VersionedObjectUid,
    ObjectVersionId PrecedingVersionUid,
    SdtBody Body,
    AuditInput Audit,
    CompositionOutput Output) : IRequest<OpenEhrResult<FormattedCompositionView>>;
