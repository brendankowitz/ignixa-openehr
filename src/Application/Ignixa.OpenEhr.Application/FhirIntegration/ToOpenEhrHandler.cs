// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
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
    private readonly FhirSourceConverter _converter = new(settings, transformer, timeProvider);

    public async Task<OpenEhrResult<ToOpenEhrView>> HandleAsync(ToOpenEhrCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<FhirConversion> conversion = await _converter
            .ConvertAsync(request.TenantId, request.Body, request.FhirVersion, request.TemplateId, cancellationToken)
            .ConfigureAwait(false);
        return conversion.Map(View);
    }

    private static ToOpenEhrView View(FhirConversion conversion)
    {
        Composition? composition = conversion.Result.Value;
        if (composition is not null && conversion.Summary?.Subject is { } subject)
        {
            FhirSubjectReference.LinkEntries(composition, conversion.Tenant.SourceBaseUrl, subject.LogicalId);
        }

        return new ToOpenEhrView(composition, conversion.Result.Fidelity, conversion.Result.Issues, conversion.Summary?.SourceAdmitted);
    }
}
