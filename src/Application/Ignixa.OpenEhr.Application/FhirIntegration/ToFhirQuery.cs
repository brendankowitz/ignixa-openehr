// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Converts a COMPOSITION to a FHIR R4 collection Bundle with the tenant's FHIR Connect mappings (<c>$tofhir</c>,
/// ruling 9; see <see cref="ToFhirHandler"/>). The source is either <paramref name="CompositionJson"/> or the stored
/// composition that <paramref name="EhrId"/> and <paramref name="Uid"/> name, never both.
/// </summary>
/// <param name="TenantId">The tenant whose mappings convert, and whose store a stored composition is read from.</param>
/// <param name="CompositionJson">
/// The IG's <c>composition</c> parameter (<c>valueString</c>): a COMPOSITION as canonical openEHR JSON, or null when not
/// supplied.
/// </param>
/// <param name="EhrId">The <c>ehr_id</c> parameter, which the Api has read as a UUID; null when not supplied.</param>
/// <param name="Uid">
/// The <c>uid</c> parameter, an Ignixa extension of the IG: the stored composition to convert, as a versioned object uid
/// (its latest version) or a version uid (that version), read by the rules of
/// <c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c>; null when not supplied.
/// </param>
/// <param name="PatientSupplied">Whether the request had a <c>patient</c> parameter, which is not supported yet (F154).</param>
public sealed record ToFhirQuery(TenantId TenantId, string? CompositionJson, Guid? EhrId, string? Uid, bool PatientSupplied)
    : IRequest<OpenEhrResult<ToFhirView>>;
