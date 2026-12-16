// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The conversion step <c>$toopenehr</c> and <c>$commit</c> share (rulings 2, 3 and 5): the tenant's configuration, the
/// required template id, and the transformer run with the COMPOSITION metadata of the tenant
/// (<see cref="FhirIntegrationTenant.CreateConstructionContext"/>) stamped with the current time in whole milliseconds.
/// </summary>
/// <remarks>
/// Problems, each a fixed message that never echoes the request: a tenant the integration does not serve, or one with no
/// FHIR Connect engine, is <see cref="OpenEhrProblem.NotSupported"/>; a missing <c>templateId</c>, or one that is not
/// among the templates the tenant's engine maps to, is <see cref="OpenEhrProblem.Invalid"/>. Everything the engine
/// reports about the source is a conversion, never a problem: what to make of it is the operation's decision.
/// </remarks>
internal sealed class FhirSourceConverter
{
    public const string NotConfigured = "FHIR Connect is not configured for this tenant.";
    public const string TemplateIdRequired = "The templateId parameter is required.";
    public const string UnknownTemplate = "The templateId is not a template this tenant's FHIR Connect mappings convert to.";

    private readonly FhirIntegrationSettings _settings;
    private readonly IFhirToOpenEhrTransformer _transformer;
    private readonly TimeProvider _timeProvider;

    public FhirSourceConverter(FhirIntegrationSettings settings, IFhirToOpenEhrTransformer transformer, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(transformer);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _settings = settings;
        _transformer = transformer;
        _timeProvider = timeProvider;
    }

    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<OpenEhrResult<FhirConversion>> ConvertAsync(
        TenantId tenantId, ReadOnlyMemory<byte> body, FhirVersion? fhirVersion, string templateId, CancellationToken cancellationToken) =>
        ConvertAsync(
            tenantId,
            templateId,
            context => _transformer.TransformAsync(tenantId, body, fhirVersion, templateId, context, cancellationToken),
            cancellationToken);

    /// <summary>
    /// Converts as <see cref="ConvertAsync(TenantId, ReadOnlyMemory{byte}, FhirVersion?, string, CancellationToken)"/> does,
    /// but with <paramref name="engine"/>, a snapshot of the tenant's engine the caller read from the
    /// <see cref="FhirConnectEngineRegistry"/> (the FHIR sync job's, pinned for its run), not through the transformer: a
    /// reload installing another snapshot meanwhile changes nothing of this conversion.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<OpenEhrResult<FhirConversion>> ConvertAsync(
        FhirConnectTenantEngine engine,
        TenantId tenantId,
        ReadOnlyMemory<byte> body,
        FhirVersion? fhirVersion,
        string templateId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return ConvertAsync(
            tenantId,
            templateId,
            context => Task.FromResult(FhirConnectToOpenEhrTransformer.Transform(engine, body, fhirVersion, templateId, context, cancellationToken)),
            cancellationToken);
    }

    private async Task<OpenEhrResult<FhirConversion>> ConvertAsync(
        TenantId tenantId, string templateId, Func<ConstructionContext, Task<FhirToOpenEhrOutcome>> transform, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_settings.TryGetTenant(tenantId, out FhirIntegrationTenant? tenant))
        {
            return new OpenEhrProblem.NotSupported(NotConfigured);
        }

        if (string.IsNullOrEmpty(templateId))
        {
            return new OpenEhrProblem.Invalid([TemplateIdRequired]);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ConstructionContext context = tenant.CreateConstructionContext(templateId, now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond)));
        FhirToOpenEhrOutcome outcome = await transform(context).ConfigureAwait(false);
        return outcome switch
        {
            FhirToOpenEhrOutcome.Transformed transformed => new FhirConversion(tenant, transformed.Result),
            FhirToOpenEhrOutcome.NotConfigured => new OpenEhrProblem.NotSupported(NotConfigured),
            FhirToOpenEhrOutcome.UnknownTemplate => new OpenEhrProblem.Invalid([UnknownTemplate]),
            _ => throw new InvalidOperationException($"The transformer returned an unknown outcome: {outcome.GetType().Name}."),
        };
    }
}
