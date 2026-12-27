// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Handles <see cref="GetSdtCompositionQuery"/>: the version is selected by the injected <see cref="GetCompositionQuery"/>
/// handler, whose problems (an EHR or version not found, a malformed id or time) are answered unchanged. A deleted version
/// is answered as it is, with no document and no conversion. Canonical JSON and XML are written by the canonical
/// serializers and need no template. FLAT and STRUCTURED are written with the web template of the template the selected
/// version's composition names (<c>archetype_details/template_id</c>, ordinal), at the catalog's current revision: the
/// server keeps one revision of a template, and a template a retained version uses is protected from replacement and
/// deletion, so the current revision is the one the version was written with unless the template changed outside those
/// protections; it is then written with the current one, as no older text is kept. A template the tenant no longer has,
/// a composition that names none, and a template with no web template are <see cref="OpenEhrProblem.NotAcceptable"/>
/// with <see cref="SdtRefusals.TemplateUnavailable"/> (the canonical representations remain available); a composition the
/// format or canonical XML cannot carry is NotAcceptable with <see cref="SdtRefusals.NotRepresentable"/>. A FLAT or
/// STRUCTURED answer carries the generator warnings of the web template it was written with, counted by code; a deleted
/// version and canonical JSON and XML use none and carry none. The writer's
/// clock is the injected <see cref="TimeProvider"/>, read once. A stored template that no longer parses
/// (<see cref="StoredTemplateUnparseableException"/>) and cancellation propagate.
/// </summary>
public sealed class GetSdtCompositionHandler(
    IRequestHandler<GetCompositionQuery, OpenEhrResult<VersionView>> compositions,
    TemplateCatalog templates,
    IFlatFormat flat,
    IStructuredFormat structured,
    SdtFormatOptionsFactory sdtOptions,
    TimeProvider timeProvider)
    : IRequestHandler<GetSdtCompositionQuery, OpenEhrResult<SdtCompositionView>>
{
    private readonly IRequestHandler<GetCompositionQuery, OpenEhrResult<VersionView>> _compositions =
        compositions ?? throw new ArgumentNullException(nameof(compositions));

    private readonly TemplateCatalog _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly IFlatFormat _flat = flat ?? throw new ArgumentNullException(nameof(flat));
    private readonly IStructuredFormat _structured = structured ?? throw new ArgumentNullException(nameof(structured));
    private readonly SdtFormatOptionsFactory _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    /// <exception cref="ArgumentOutOfRangeException">The query's output is <see cref="CompositionOutput.None"/>.</exception>
    public async Task<OpenEhrResult<SdtCompositionView>> HandleAsync(GetSdtCompositionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        TenantId.ThrowIfDefault(request.TenantId);
        ArgumentNullException.ThrowIfNull(request.Output);
        if (request.Output is CompositionOutput.None)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "A composition read always has a representation.");
        }

        OpenEhrResult<VersionView> selected = await _compositions.HandleAsync(
            new GetCompositionQuery(request.TenantId, request.EhrId, request.UidBasedId, request.VersionAtTime), cancellationToken);
        if (!selected.IsSuccess)
        {
            return selected.Problem;
        }

        VersionView version = selected.Value;
        if (version.IsDeleted)
        {
            return new SdtCompositionView(version, null, []);
        }

        var composition = (Composition)version.Data!;
        WebTemplate? webTemplate = null;
        if (request.Output is CompositionOutput.Flat or CompositionOutput.Structured)
        {
            OpenEhrResult<WebTemplate> current = await WebTemplateOfAsync(request.TenantId, composition, cancellationToken);
            if (!current.IsSuccess)
            {
                return current.Problem;
            }

            webTemplate = current.Value;
        }

        SdtFormatOptions options = _sdtOptions.Create(_timeProvider.GetUtcNow());
        return CompositionRenderer.Render(composition, webTemplate, request.Output, _flat, _structured, options, cancellationToken) is { } document
            ? new SdtCompositionView(version, document, SdtWarningCount.Of([], webTemplate?.Issues ?? []))
            : new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRepresentable);
    }

    private async Task<OpenEhrResult<WebTemplate>> WebTemplateOfAsync(TenantId tenantId, Composition composition, CancellationToken cancellationToken)
    {
        OperationalTemplate? template = composition.ArchetypeDetails?.TemplateId?.Value is { } templateId
            ? await _templates.GetAsync(tenantId, templateId, cancellationToken)
            : null;
        if (template is null)
        {
            return new OpenEhrProblem.NotAcceptable(SdtRefusals.TemplateUnavailable);
        }

        // Generation is synchronous: it observes the request's token at every charge, and a request canceled meanwhile is not
        // answered with its refusal.
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return WebTemplateGenerator.Generate(template, _sdtOptions.CreateWebTemplate(cancellationToken));
        }
        catch (WebTemplateGenerationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new OpenEhrProblem.NotAcceptable(SdtRefusals.TemplateUnavailable);
        }
    }
}
