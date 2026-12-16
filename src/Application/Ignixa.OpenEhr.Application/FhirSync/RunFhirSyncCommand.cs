// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Runs the FHIR sync job once for one tenant: reads one window of the tenant's FHIR source history and commits it
/// (see <c>RunFhirSyncHandler</c>). The host sends it per enabled tenant every <see cref="FhirSyncTenant.Interval"/>,
/// at most one run at a time per tenant (the application does not serialise runs; concurrent runs of a tenant stay
/// correct, through receipts and the checkpoint's compare-and-set, but duplicate work).
/// </summary>
/// <param name="TenantId">The tenant to run the job for.</param>
public sealed record RunFhirSyncCommand(TenantId TenantId) : IRequest<OpenEhrResult<FhirSyncRunView>>;
