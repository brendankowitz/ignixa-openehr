// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Authorization;

/// <summary>
/// Guards the real composition: every endpoint the Web host maps under an openEHR base route must carry the tenant access
/// policy and the matching tenant scope marker, so a future group or endpoint cannot silently skip tenant authorization
/// (the handler fails closed on a missing marker, but this pins the wiring itself).
/// </summary>
public sealed class TenantRouteGroupGuardTests
{
    [Fact]
    public async Task GivenSingleTenantMode_WhenTheWebHostMapsItsEndpoints_ThenEveryOpenEhrEndpointCarriesTheTenantPolicyAndTheMatchingScope()
    {
        await using OpenEhrFactory factory = EveryGroupMapped("SingleTenant");

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);

        AssertGuarded(tenantEndpoints, routeQualified: true);
        AssertGuarded(unqualifiedEndpoints, routeQualified: false);
    }

    [Fact]
    public async Task GivenSingleTenantMode_WhenTheWebHostMapsItsEndpoints_ThenOnlyBodylessRoutesOptOutOfRepresentation()
    {
        await using OpenEhrFactory factory = EveryGroupMapped("SingleTenant");
        string[] expected =
        [
            "DELETE /tenant/{tenantId:openEhrTenantId}/openehr/v1/ehr/{ehr_id}/composition/{uid_based_id}",
            "DELETE /openehr/v1/ehr/{ehr_id}/composition/{uid_based_id}",
            "DELETE /tenant/{tenantId:openEhrTenantId}/openehr/v1/ehr/{ehr_id}/directory",
            "DELETE /openehr/v1/ehr/{ehr_id}/directory",
            "DELETE /tenant/{tenantId:openEhrTenantId}/openehr/v1/ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}",
            "DELETE /openehr/v1/ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}",
            "DELETE /tenant/{tenantId:openEhrTenantId}/openehr/v1/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}",
            "DELETE /openehr/v1/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}",
            "PUT /tenant/{tenantId:openEhrTenantId}/openehr/v1/definition/query/{name}/{version?}",
            "PUT /openehr/v1/definition/query/{name}/{version?}",
        ];

        string[] actual = factory.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<OpenEhrMediaTypesMetadata>()?.Produces.Count == 0)
            .SelectMany(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .ToArray();

        actual.ShouldBe(expected, ignoreOrder: true);
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenTheWebHostMapsItsEndpoints_ThenEveryOpenEhrEndpointIsTenantQualifiedAndGuarded()
    {
        await using OpenEhrFactory factory = EveryGroupMapped("MultiTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);

        AssertGuarded(tenantEndpoints, routeQualified: true);
        unqualifiedEndpoints.Select(endpoint => endpoint.DisplayName).ShouldBeEmpty();
    }

    // The guard enumerates whatever is mapped; this pins that the EHR API is among it, under both bases, so the assertions
    // above cover every EHR endpoint rather than passing because a group went unmapped.
    [Fact]
    public async Task GivenSingleTenantMode_WhenTheWebHostMapsItsEndpoints_ThenEveryEhrEndpointIsMappedUnderBothBasesAndGuarded()
    {
        await using OpenEhrFactory factory = EveryGroupMapped("SingleTenant");
        string[] expected =
        [
            "POST /ehr",
            "GET /ehr",
            "PUT /ehr/{ehr_id}",
            "GET /ehr/{ehr_id}",
            "GET /ehr/{ehr_id}/ehr_status",
            "GET /ehr/{ehr_id}/ehr_status/{version_uid}",
            "PUT /ehr/{ehr_id}/ehr_status",
            "GET /ehr/{ehr_id}/versioned_ehr_status",
            "GET /ehr/{ehr_id}/versioned_ehr_status/revision_history",
            "GET /ehr/{ehr_id}/versioned_ehr_status/version",
            "GET /ehr/{ehr_id}/versioned_ehr_status/version/{version_uid}",
            "POST /ehr/{ehr_id}/composition",
            "GET /ehr/{ehr_id}/composition/{uid_based_id}",
            "PUT /ehr/{ehr_id}/composition/{uid_based_id}",
            "DELETE /ehr/{ehr_id}/composition/{uid_based_id}",
            "GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}",
            "GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/revision_history",
            "GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version",
            "GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version/{version_uid}",
            "POST /ehr/{ehr_id}/directory",
            "PUT /ehr/{ehr_id}/directory",
            "DELETE /ehr/{ehr_id}/directory",
            "GET /ehr/{ehr_id}/directory",
            "GET /ehr/{ehr_id}/directory/{version_uid}",
            "POST /ehr/{ehr_id}/contribution",
            "GET /ehr/{ehr_id}/contribution/{contribution_uid}",
            "GET /ehr/{ehr_id}/tags",
            "GET /ehr/{ehr_id}/composition/{uid_based_id}/tags",
            "PUT /ehr/{ehr_id}/composition/{uid_based_id}/tags",
            "DELETE /ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}",
            "GET /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags",
            "PUT /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags",
            "DELETE /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}",
        ];

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);

        Routes(tenantEndpoints, OpenEhrRoutes.TenantBase, "/ehr").ShouldBe(expected, ignoreOrder: true);
        Routes(unqualifiedEndpoints, OpenEhrRoutes.SingleTenantBase, "/ehr").ShouldBe(expected, ignoreOrder: true);
        AssertGuarded(tenantEndpoints, routeQualified: true);
        AssertGuarded(unqualifiedEndpoints, routeQualified: false);
    }

    // As for the EHR API: the AQL endpoints are among what the guard enumerates, under both bases, when AQL is enabled.
    [Fact]
    public async Task GivenAqlEnabled_WhenTheWebHostMapsItsEndpoints_ThenTheQueryEndpointsAreMappedUnderBothBasesAndGuarded()
    {
        await using OpenEhrFactory factory = EveryGroupMapped("SingleTenant");
        string[] expected =
        [
            "GET /query/aql",
            "POST /query/aql",
            "GET /query/{name}/{version?}",
            "POST /query/{name}/{version?}",
        ];

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);

        Routes(tenantEndpoints, OpenEhrRoutes.TenantBase, "/query").ShouldBe(expected, ignoreOrder: true);
        Routes(unqualifiedEndpoints, OpenEhrRoutes.SingleTenantBase, "/query").ShouldBe(expected, ignoreOrder: true);
        AssertGuarded(tenantEndpoints, routeQualified: true);
        AssertGuarded(unqualifiedEndpoints, routeQualified: false);
    }

    // Patient data must never be cached: every EHR, query, FHIR Connect and physical delete endpoint carries the marker
    // exactly once. Elsewhere only the endpoints that ask for it for their own reasons do.
    [Theory]
    [InlineData("SingleTenant")]
    [InlineData("MultiTenant")]
    public async Task GivenEveryGroupMapped_WhenTheWebHostMapsItsEndpoints_ThenOnlyTheExpectedEndpointsAreNoStoreExactlyOnce(string tenancyMode)
    {
        bool multiTenant = tenancyMode == "MultiTenant";
        await using OpenEhrFactory factory = multiTenant
            ? EveryGroupMapped(tenancyMode).WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2")
            : EveryGroupMapped(tenancyMode);
        string[] bases = multiTenant ? [OpenEhrRoutes.TenantBase] : [OpenEhrRoutes.TenantBase, OpenEhrRoutes.SingleTenantBase];
        string[] patientData =
        [
            .. bases.Select(basePath => $"{basePath}/ehr"),
            .. bases.Select(basePath => $"{basePath}/query"),
            OpenEhrRoutes.FhirConnectBase,
            OpenEhrRoutes.PurgeAdminBase,
        ];
        string[] otherNoStore =
        [
            .. bases.Select(basePath => $"{basePath}/definition/template/adl1.4/{{template_id}}/example"),
            $"{OpenEhrRoutes.FhirConnectAdminBase}/$reload",
            $"{OpenEhrRoutes.FhirSyncAdminBase}/failed-receipts",
        ];

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);
        RouteEndpoint[] endpoints = [.. tenantEndpoints, .. unqualifiedEndpoints];

        foreach (RouteEndpoint endpoint in endpoints)
        {
            string route = endpoint.RoutePattern.RawText!;
            int expected = patientData.Any(prefix => IsUnder(route, prefix)) || otherNoStore.Contains(route) ? 1 : 0;
            endpoint.Metadata.GetOrderedMetadata<OpenEhrNoStoreMetadata>().Count.ShouldBe(expected, endpoint.DisplayName);
        }

        // Every group the expectations name is mapped, so none of them passes vacuously.
        string[] routes = endpoints.Select(endpoint => endpoint.RoutePattern.RawText!).ToArray();
        patientData.ShouldAllBe(prefix => routes.Any(route => IsUnder(route, prefix)));
        otherNoStore.ShouldAllBe(expected => routes.Contains(expected));
    }

    [Fact]
    public async Task GivenAqlNotEnabled_WhenTheWebHostMapsItsEndpoints_ThenNoQueryEndpointIsMapped()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant");

        (RouteEndpoint[] tenantEndpoints, RouteEndpoint[] unqualifiedEndpoints) = OpenEhrEndpoints(factory);

        Routes(tenantEndpoints, OpenEhrRoutes.TenantBase, "/query").ShouldBeEmpty();
        Routes(unqualifiedEndpoints, OpenEhrRoutes.SingleTenantBase, "/query").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/openehr/v1", true)]
    [InlineData("openehr/v1/x", true)]
    [InlineData("/OpenEHR/V1/ehr", true)]
    [InlineData("/openehr/v1/ehr/{ehrId}", true)]
    [InlineData("/openehr/v2", false)]
    [InlineData("/x/openehr/v1", false)]
    [InlineData("/openehr", false)]
    [InlineData("/openehr-x/v1", false)]
    [InlineData("/{area}/v1", false)]
    public void GivenARoutePattern_WhenSelectingUnqualifiedEndpoints_ThenOnlyTheOpenEhrV1PrefixMatchesRegardlessOfSpelling(string template, bool expected)
    {
        RoutePattern pattern = RoutePatternFactory.Parse(template);

        IsUnqualified(pattern).ShouldBe(expected);
    }

    private static bool IsUnder(string route, string prefix) =>
        route == prefix || route.StartsWith(prefix + "/", StringComparison.Ordinal);

    // Selection is structural and case-insensitive rather than by exact template text, so an endpoint mapped outside the
    // groups (a different or missing constraint, other casing) is still held to the guard instead of escaping it.
    private static (RouteEndpoint[] Tenant, RouteEndpoint[] Unqualified) OpenEhrEndpoints(OpenEhrFactory factory)
    {
        RouteEndpoint[] selected = factory.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => IsTenantQualified(endpoint) || IsUnqualified(endpoint) || endpoint.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>() is not null)
            .ToArray();

        // Anything selected that is not tenant-qualified is held to the unqualified rules.
        return (selected.Where(IsTenantQualified).ToArray(), selected.Where(endpoint => !IsTenantQualified(endpoint)).ToArray());
    }

    private static bool IsTenantQualified(RouteEndpoint endpoint)
    {
        RoutePattern pattern = endpoint.RoutePattern;

        return pattern.GetParameter(OpenEhrRoutes.TenantIdRouteKey) is not null || HasTenantLiteralShape(pattern);
    }

    // Literal segments tenant / {any parameter} / openehr / v1, regardless of the parameter name or constraint.
    private static bool HasTenantLiteralShape(RoutePattern pattern) => pattern.PathSegments is
        [
            { Parts: [RoutePatternLiteralPart tenant] },
            { Parts: [RoutePatternParameterPart] },
            { Parts: [RoutePatternLiteralPart openEhr] },
            { Parts: [RoutePatternLiteralPart version] },
            ..
        ]
        && tenant.Content.Equals("tenant", StringComparison.OrdinalIgnoreCase)
        && openEhr.Content.Equals("openehr", StringComparison.OrdinalIgnoreCase)
        && version.Content.Equals("v1", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnqualified(RouteEndpoint endpoint) => IsUnqualified(endpoint.RoutePattern);

    // "METHOD /group..." for each endpoint under the group, its template relative to the base.
    private static string[] Routes(RouteEndpoint[] endpoints, string basePath, string group) =>
    [
        .. endpoints
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith(basePath + group, StringComparison.Ordinal))
            .SelectMany(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
                .Select(method => $"{method} {endpoint.RoutePattern.RawText![basePath.Length..]}")),
    ];

    // Every optional group is mapped, so the guards hold for all of them.
    private static OpenEhrFactory EveryGroupMapped(string tenancyMode) => OpenEhrFactory.LocalDemo()
        .WithSetting("OpenEhr:Tenancy:Mode", tenancyMode)
        .WithSetting("OpenEhr:Api:Aql:Enabled", "true");

    // First two segments are single literal parts openehr / v1 (case-insensitive). RawText is not used: it is null for
    // patterns built without parsing and differs between equivalent spellings such as a missing leading slash.
    internal static bool IsUnqualified(RoutePattern pattern) => pattern.PathSegments is
        [
            { Parts: [RoutePatternLiteralPart openEhr] },
            { Parts: [RoutePatternLiteralPart version] },
            ..
        ]
        && openEhr.Content.Equals("openehr", StringComparison.OrdinalIgnoreCase)
        && version.Content.Equals("v1", StringComparison.OrdinalIgnoreCase);

    private static void AssertGuarded(RouteEndpoint[] endpoints, bool routeQualified)
    {
        endpoints.ShouldNotBeEmpty();
        foreach (RouteEndpoint endpoint in endpoints)
        {
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .ShouldContain(
                    data => data.Policy == OpenEhrAuthorizationPolicies.TenantAccess,
                    $"{endpoint.DisplayName} must require the tenant access policy.");
            endpoint.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>()
                .ShouldBe(new OpenEhrTenantScopeMetadata(routeQualified), $"{endpoint.DisplayName} must carry the matching tenant scope.");

            // AllowAnonymous bypasses the tenant policy, and tenant resolution would then reveal tenant existence
            // (404 versus 200) to anonymous callers unless the endpoint is explicitly tenant-agnostic.
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                endpoint.Metadata.GetMetadata<OpenEhrTenantAgnosticMetadata>()
                    .ShouldNotBeNull($"{endpoint.DisplayName} allows anonymous callers, so it must be marked tenant-agnostic.");
            }

            if (routeQualified)
            {
                endpoint.RoutePattern.GetParameter(OpenEhrRoutes.TenantIdRouteKey)
                    .ShouldNotBeNull($"{endpoint.DisplayName} must bind the '{OpenEhrRoutes.TenantIdRouteKey}' route parameter.");
                endpoint.RoutePattern.ParameterPolicies
                    .GetValueOrDefault(OpenEhrRoutes.TenantIdRouteKey)
                    .ShouldNotBeNull($"{endpoint.DisplayName} must constrain the tenant id with '{OpenEhrTenantIdRouteConstraint.Name}'.")
                    .ShouldContain(
                        policy => policy.Content == OpenEhrTenantIdRouteConstraint.Name,
                        $"{endpoint.DisplayName} must constrain the tenant id with '{OpenEhrTenantIdRouteConstraint.Name}'.");
            }
        }
    }
}
