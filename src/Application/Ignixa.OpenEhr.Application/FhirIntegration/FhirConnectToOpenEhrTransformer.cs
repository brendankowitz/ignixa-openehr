// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The <see cref="IFhirToOpenEhrTransformer"/> over the engines of the <see cref="FhirConnectEngineRegistry"/>. It reads
/// the tenant's engine snapshot once per call, refuses a template id the snapshot does not list (ordinal) without
/// running the engine, and otherwise runs the engine's raw-ingress overload
/// (<see cref="FhirConnectEngine.ToOpenEhr(ReadOnlyMemory{byte}, FhirVersion?, string, ConstructionContext, CancellationToken)"/>),
/// the only one that bounds untrusted input before building any DOM (F108). Stateless and thread-safe.
/// </summary>
/// <remarks>
/// The engine is synchronous and its work is bounded per call by its source limits, so it runs inline on the caller's
/// thread rather than being offloaded; a token canceled before the call is honoured without running it, and the engine
/// observes the token itself while it runs.
/// </remarks>
public sealed class FhirConnectToOpenEhrTransformer(FhirConnectEngineRegistry registry) : IFhirToOpenEhrTransformer
{
    private readonly FhirConnectEngineRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <inheritdoc />
    public Task<FhirToOpenEhrOutcome> TransformAsync(
        TenantId tenantId,
        ReadOnlyMemory<byte> utf8Json,
        FhirVersion? fhirVersion,
        string templateId,
        ConstructionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            _registry.TryGet(tenantId, out FhirConnectTenantEngine? tenantEngine)
                ? Transform(tenantEngine, utf8Json, fhirVersion, templateId, context, cancellationToken)
                : new FhirToOpenEhrOutcome.NotConfigured());
    }

    /// <summary>
    /// Converts with <paramref name="tenantEngine"/>, an engine snapshot the caller already read from the registry (the
    /// FHIR sync job's, pinned for its whole run), rather than the snapshot the registry holds now.
    /// </summary>
    internal static FhirToOpenEhrOutcome Transform(
        FhirConnectTenantEngine tenantEngine,
        ReadOnlyMemory<byte> utf8Json,
        FhirVersion? fhirVersion,
        string templateId,
        ConstructionContext context,
        CancellationToken cancellationToken)
    {
        if (!tenantEngine.TemplateIds.Contains(templateId))
        {
            return new FhirToOpenEhrOutcome.UnknownTemplate();
        }

        FhirConnectResult<Composition> result = tenantEngine.Engine.ToOpenEhr(utf8Json, fhirVersion, templateId, context, cancellationToken);
        return new FhirToOpenEhrOutcome.Transformed(result);
    }
}
