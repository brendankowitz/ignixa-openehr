// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Handles <see cref="ToOpenEhrCommand"/> (<c>$toopenehr</c>, rulings 2, 3 and 5): a pure transform. It stores nothing
/// and touches no EHR (it has no storage dependency); its result is the engine's, partial results and issues included.
/// </summary>
/// <remarks>
/// <para>
/// The COMPOSITION metadata comes from the tenant's configuration
/// (<see cref="FhirIntegrationTenant.CreateConstructionContext"/>), stamped with the current time in whole
/// milliseconds. The source's Patient is known only after the conversion, so the entries' subject is supplied as
/// <c>PARTY_SELF</c> without a reference, and when the source summary names the Patient, each entry that kept that
/// subject is then given its reference in the namespace of the tenant's source base URL
/// (<see cref="FhirSubjectReference.LinkEntries"/>). No summary (the engine does not report one yet), or one without a
/// Patient, leaves the entries unlinked.
/// </para>
/// <para>
/// Problems, each a fixed message that never echoes the request: a tenant the integration does not serve, or one with no
/// FHIR Connect engine, is <see cref="OpenEhrProblem.NotSupported"/> (501: the server does not offer the operation for
/// the tenant); a missing <c>templateId</c>, or one that is not among the templates the tenant's engine maps to (ordinal,
/// see <see cref="FhirConnectTenantEngine.TemplateIds"/>), is <see cref="OpenEhrProblem.Invalid"/> (400). Everything the
/// engine reports about the source, its limits included, is a successful view with issues, never a problem.
/// </para>
/// </remarks>
public sealed class ToOpenEhrHandler(FhirIntegrationSettings settings, IFhirToOpenEhrTransformer transformer, TimeProvider timeProvider)
    : IRequestHandler<ToOpenEhrCommand, OpenEhrResult<ToOpenEhrView>>
{
    private const string NotConfigured = "FHIR Connect is not configured for this tenant.";
    private const string TemplateIdRequired = "The templateId parameter is required.";
    private const string UnknownTemplate = "The templateId is not a template this tenant's FHIR Connect mappings convert to.";

    private readonly FhirIntegrationSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IFhirToOpenEhrTransformer _transformer = transformer ?? throw new ArgumentNullException(nameof(transformer));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<OpenEhrResult<ToOpenEhrView>> HandleAsync(ToOpenEhrCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_settings.TryGetTenant(request.TenantId, out FhirIntegrationTenant? tenant))
        {
            return new OpenEhrProblem.NotSupported(NotConfigured);
        }

        if (string.IsNullOrEmpty(request.TemplateId))
        {
            return new OpenEhrProblem.Invalid([TemplateIdRequired]);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ConstructionContext context = tenant.CreateConstructionContext(request.TemplateId, now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond)));
        FhirToOpenEhrOutcome outcome = await _transformer
            .TransformAsync(request.TenantId, request.Body, request.FhirVersion, request.TemplateId, context, cancellationToken)
            .ConfigureAwait(false);
        return outcome switch
        {
            FhirToOpenEhrOutcome.Transformed transformed => View(transformed, tenant),
            FhirToOpenEhrOutcome.NotConfigured => new OpenEhrProblem.NotSupported(NotConfigured),
            FhirToOpenEhrOutcome.UnknownTemplate => new OpenEhrProblem.Invalid([UnknownTemplate]),
            _ => throw new InvalidOperationException($"The transformer returned an unknown outcome: {outcome.GetType().Name}."),
        };
    }

    private static ToOpenEhrView View(FhirToOpenEhrOutcome.Transformed transformed, FhirIntegrationTenant tenant)
    {
        Composition? composition = transformed.Result.Value;
        if (composition is not null && transformed.Summary?.Subject is { } subject)
        {
            FhirSubjectReference.LinkEntries(composition, tenant.SourceBaseUrl, subject.LogicalId);
        }

        return new ToOpenEhrView(composition, transformed.Result.Fidelity, transformed.Result.Issues, transformed.Summary?.SourceAdmitted);
    }
}
