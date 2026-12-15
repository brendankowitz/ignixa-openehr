// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The <c>FEEDER_AUDIT</c> a committed COMPOSITION carries to name the FHIR resource it came from (ADR 2612 §10): the
/// originating system is the tenant's FHIR source (<c>originating_system_audit.system_id</c> its base URL, unchanged),
/// and the one originating item id is a <c>DV_IDENTIFIER</c> issued by that base URL whose id is the resource's relative
/// reference, versioned when the version is known (<c>{type}/{id}/_history/{versionId}</c>, else <c>{type}/{id}</c>),
/// of type <see cref="IdentifierType"/>. <c>FEEDER_AUDIT_DETAILS.system_id</c> and <c>DV_IDENTIFIER.id</c>, which the RM
/// makes mandatory, are always set.
/// </summary>
internal static class FhirSourceFeederAudit
{
    /// <summary>The <c>DV_IDENTIFIER.type</c> of a FHIR resource reference.</summary>
    public const string IdentifierType = "fhir-resource";

    /// <summary>Creates the feeder audit of <paramref name="logicalId"/> (and <paramref name="versionId"/>) of the source at <paramref name="sourceBaseUrl"/>.</summary>
    public static FeederAudit Create(string sourceBaseUrl, string resourceType, string logicalId, string? versionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(resourceType);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        string reference = string.IsNullOrEmpty(versionId)
            ? $"{resourceType}/{logicalId}"
            : $"{resourceType}/{logicalId}/_history/{versionId}";
        return new FeederAudit
        {
            OriginatingSystemAudit = new FeederAuditDetails { SystemId = sourceBaseUrl },
            OriginatingSystemItemIds = [new DvIdentifier { Issuer = sourceBaseUrl, Id = reference, Type = IdentifierType }],
        };
    }
}
