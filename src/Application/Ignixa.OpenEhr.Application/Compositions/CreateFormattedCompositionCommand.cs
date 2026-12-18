// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Creates a composition from a FLAT or STRUCTURED <paramref name="Body"/> (<c>POST /ehr/{ehr_id}/composition</c> with a
/// simplified-format <c>Content-Type</c> and the <c>openEHR-TEMPLATE_ID</c> header), as version 1 of a new versioned
/// object, answering with the committed composition in <paramref name="Output"/>. The outcomes are those of
/// <see cref="CreateCompositionCommand"/>, and those of the body's read (see <see cref="CreateFormattedCompositionHandler"/>).
/// </summary>
public sealed record CreateFormattedCompositionCommand(
    TenantId TenantId,
    Guid EhrId,
    SdtBody Body,
    AuditInput Audit,
    CompositionOutput Output) : IRequest<OpenEhrResult<FormattedCompositionView>>;
