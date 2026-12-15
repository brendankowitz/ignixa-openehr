// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.FhirConnect;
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
/// <c>PARTY_SELF</c> without a reference, and when the engine names the source's Patient
/// (<see cref="FhirConnectResult{T}.Subject"/>), each entry that kept that subject is then given its reference in the
/// namespace of the tenant's source base URL (<see cref="FhirSubjectReference.LinkEntries"/>). A source the engine did
/// not admit, or one without an established Patient, leaves the entries unlinked. So does a Patient named by an absolute
/// reference whose REST base is not the tenant's source (<see cref="FhirIntegrationTenant.IsSourceRestBase"/>), which is
/// on another FHIR server and would otherwise be misidentified as the source's Patient with the same logical id; the
/// view then carries a fixed warning saying so. As a pure transform it refuses nothing (<c>$commit</c> refuses such a
/// source).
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
    private const string PatientType = "Patient";
    private const string OtherServer = "The source's Patient belongs to another FHIR server, so the entries are not linked to it.";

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
        FhirConnectResult<Composition> result = conversion.Result;
        Composition? composition = result.Value;
        FhirIntegrationTenant tenant = conversion.Tenant;
        List<string> warnings = [];
        if (result.Subject is { ResourceType: PatientType } subject)
        {
            // Only the tenant's source base is a namespace this server links Patients in: a Patient another server holds
            // would be misidentified as the source's Patient with the same logical id.
            if (subject.AbsoluteBase is { } absoluteBase && !tenant.IsSourceRestBase(absoluteBase))
            {
                warnings.Add(OtherServer);
            }
            else if (composition is not null)
            {
                FhirSubjectReference.LinkEntries(composition, tenant.SourceBaseUrl, subject.LogicalId);
            }
        }

        return new ToOpenEhrView(composition, result.Fidelity, result.Issues, warnings, result.SourceAdmitted);
    }
}
