// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// What a successful <see cref="BootstrapFhirConnectCommand"/> did, in counts only (no file, template or mapping
/// content).
/// </summary>
/// <param name="EngineRegistered">
/// Whether this bootstrap installed an engine for the tenant. False when the tenant has no bootstrap folder (or no
/// bootstrap path is configured), so the tenant has no engine, and when a bootstrap of the tenant that started later had
/// already installed its own result.
/// </param>
/// <param name="TemplatesProvisioned">The OPT files stored as new templates of the tenant.</param>
/// <param name="TemplatesUnchanged">The OPT files whose template the tenant already had, with identical text.</param>
/// <param name="MappingDocumentsLoaded">The mapping models, extensions and resolved contexts loaded.</param>
/// <param name="MappableTemplates">The bootstrapped templates a loaded root context maps (see <see cref="FhirConnectTenantEngine.TemplateIds"/>).</param>
/// <param name="Warnings">The non-fatal issues of loading the mappings.</param>
public sealed record FhirConnectBootstrapView(
    bool EngineRegistered,
    int TemplatesProvisioned,
    int TemplatesUnchanged,
    int MappingDocumentsLoaded,
    int MappableTemplates,
    int Warnings)
{
    /// <summary>Gets the view of a tenant without a bootstrap folder: no engine, nothing provisioned or loaded.</summary>
    public static FhirConnectBootstrapView NoEngine { get; } = new(false, 0, 0, 0, 0, 0);
}
