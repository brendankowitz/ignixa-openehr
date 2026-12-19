// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Routing;

/// <summary>Base routes of the openEHR REST API.</summary>
public static class OpenEhrRoutes
{
    /// <summary>The tenant-qualified base; the only form served in multi-tenant mode.</summary>
    public const string TenantBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/openehr/v1";

    /// <summary>The unqualified base; mapped only in single-tenant mode.</summary>
    public const string SingleTenantBase = "/openehr/v1";

    /// <summary>
    /// The base of the FHIR Connect operations; tenant-qualified only, in every tenancy mode (the FHIR integration is
    /// configured per tenant).
    /// </summary>
    public const string FhirConnectBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/fhir-connect";

    /// <summary>The base of the FHIR Connect admin operations; tenant-qualified only, like <see cref="FhirConnectBase"/>.</summary>
    public const string FhirConnectAdminBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/admin/fhir-connect";

    /// <summary>The base of the FHIR sync admin operations; tenant-qualified only, like <see cref="FhirConnectBase"/>.</summary>
    public const string FhirSyncAdminBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/admin/fhir-sync";

    /// <summary>The tenant-qualified base of the ADL 1.4 template admin operations.</summary>
    public const string TemplateAdminBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/admin/definition/template/adl1.4";

    /// <summary>The tenant-qualified base of the physical delete admin operations.</summary>
    public const string PurgeAdminBase = "/tenant/{tenantId:" + OpenEhrTenantIdRouteConstraint.Name + "}/admin/ehr";

    /// <summary>The route value that carries the tenant id on <see cref="TenantBase"/>.</summary>
    public const string TenantIdRouteKey = "tenantId";
}
