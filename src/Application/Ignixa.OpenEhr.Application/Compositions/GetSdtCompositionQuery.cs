// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Gets a composition version in a negotiated representation (<c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c> with
/// an <c>Accept</c> the Api resolved to <paramref name="Output"/>): the version <see cref="GetCompositionQuery"/> selects
/// with <paramref name="UidBasedId"/> and <paramref name="VersionAtTime"/>, with all its outcomes, rendered in
/// <paramref name="Output"/>, which is never <see cref="CompositionOutput.None"/>. See
/// <see cref="GetSdtCompositionHandler"/> for the template the simplified formats are written with.
/// </summary>
public sealed record GetSdtCompositionQuery(
    TenantId TenantId,
    Guid EhrId,
    string UidBasedId,
    DateTimeOffset? VersionAtTime,
    CompositionOutput Output) : IRequest<OpenEhrResult<SdtCompositionView>>;
