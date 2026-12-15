// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The validated FHIR integration configuration of one tenant (see <see cref="FhirIntegrationTenantOptions"/>), as
/// <see cref="FhirIntegrationSettings"/> snapshots it. Immutable.
/// </summary>
public sealed class FhirIntegrationTenant
{
    internal FhirIntegrationTenant(
        TenantId tenantId,
        string sourceBaseUrl,
        IReadOnlySet<SecurityLabel> carriedSecurityLabels,
        string composerName,
        string language,
        string territory,
        string setting,
        string settingRubric)
    {
        TenantId = tenantId;
        SourceBaseUrl = sourceBaseUrl;
        CarriedSecurityLabels = carriedSecurityLabels;
        ComposerName = composerName;
        Language = language;
        Territory = territory;
        Setting = setting;
        SettingRubric = settingRubric;
    }

    /// <summary>Gets the tenant.</summary>
    public TenantId TenantId { get; }

    /// <summary>Gets the base URL of the tenant's FHIR source, exactly as configured.</summary>
    public string SourceBaseUrl { get; }

    /// <summary>Gets the security labels the tenant's records carry (exact, case-sensitive system and code).</summary>
    public IReadOnlySet<SecurityLabel> CarriedSecurityLabels { get; }

    /// <summary>Gets the name of the COMPOSITION composer.</summary>
    public string ComposerName { get; }

    /// <summary>Gets the ISO 639-1 code of the COMPOSITION language.</summary>
    public string Language { get; }

    /// <summary>Gets the ISO 3166-1 alpha-2 code of the COMPOSITION territory.</summary>
    public string Territory { get; }

    /// <summary>Gets the openEHR <c>setting</c> code of the COMPOSITION context.</summary>
    public string Setting { get; }

    /// <summary>Gets the openEHR terminology's English rubric of <see cref="Setting"/> (for example "other care").</summary>
    public string SettingRubric { get; }
}
