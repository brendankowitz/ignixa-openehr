// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="ReplaceTemplateCommand"/>, each refusal in this order, the first that applies being the answer:
/// <see cref="OpenEhrProblem.NotSupported"/> when the storage cannot replace templates safely
/// (<see cref="TemplateLifecycleCapability"/>), before anything is read; the upload's checks of the OPT
/// (<see cref="TemplateUploadRules"/>, <see cref="OpenEhrProblem.Invalid"/> with the upload's fixed texts); an OPT naming
/// another template id than the request (ordinal, <see cref="OpenEhrProblem.Invalid"/>); the tenant has no such template
/// (<see cref="OpenEhrProblem.NotFound"/>); a stored composition uses it or the tenant's FHIR Connect bootstrap depends on
/// it (<see cref="OpenEhrProblem.AlreadyExists"/>, one text for both; see <see cref="FhirIntegration.BootstrapFhirConnectHandler"/>). The
/// store checks the last two atomically with the replacement (<see cref="ITemplateLifecycle"/>). An OPT whose text is
/// ordinal-equal to the stored text writes nothing, whether or not the template is used: the answer is the stored
/// template's metadata (<see cref="TemplateChangeResult.Unchanged"/>, decided before the use). On a replacement the template's
/// created timestamp is now (a whole millisecond, as upload's), and the catalog's entry is replaced by this parse and its
/// revision (<see cref="TemplateCatalog.Warm"/>: only evicted when a newer change of the template evicted since this one
/// began, so a replacement returning after a newer deletion or replacement never caches its older text), so a composition
/// committed after the answer is validated against the new text; a commit
/// validated against the old text before it is refused by the store and checked again
/// (<see cref="Domain.Storage.CommitResult.TemplateChanged"/>). The texts are fixed and quote nothing submitted.
/// </summary>
public sealed class ReplaceTemplateHandler(
    ITemplateStore templates,
    IOpenEhrUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    TemplateCatalog catalog,
    OpenEhrApplicationOptions options)
    : IRequestHandler<ReplaceTemplateCommand, OpenEhrResult<TemplateView>>
{
    /// <summary>The message of the <see cref="OpenEhrProblem.Invalid"/> for an OPT naming another template id.</summary>
    internal const string OtherTemplateId = "The template's template id is not the template id of the request.";

    /// <summary>
    /// The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for a template a stored composition uses or the
    /// tenant's FHIR Connect bootstrap depends on.
    /// </summary>
    internal const string InUse = "The template is used by stored compositions, so it cannot be replaced.";

    private readonly ITemplateLifecycle? _lifecycle = TemplateLifecycleCapability.Find(
        templates ?? throw new ArgumentNullException(nameof(templates)), unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork)));

    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly OpenEhrApplicationOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    public async Task<OpenEhrResult<TemplateView>> HandleAsync(ReplaceTemplateCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_lifecycle is null)
        {
            return new OpenEhrProblem.NotSupported(TemplateLifecycleCapability.NotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.TemplateId);
        ArgumentNullException.ThrowIfNull(request.OptXml);

        // The parse is synchronous and may take long, so a request already canceled is not parsed.
        cancellationToken.ThrowIfCancellationRequested();
        OpenEhrResult<CatalogTemplate> checkedTemplate = TemplateUploadRules.Check(request.OptXml, _options);
        if (!checkedTemplate.IsSuccess)
        {
            return checkedTemplate.Problem;
        }

        CatalogTemplate template = checkedTemplate.Value;
        if (!string.Equals(template.Template.TemplateId, request.TemplateId, StringComparison.Ordinal))
        {
            return new OpenEhrProblem.Invalid([OtherTemplateId]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        TemplateRecord record = TemplateRecords.New(template.Template, request.OptXml, _timeProvider);

        // Begun before the store changes, so a newer change's eviction keeps this one from being published over it.
        TemplateCatalogChange change = _catalog.BeginChange();
        switch (await _lifecycle.ReplaceAsync(request.TenantId, record, cancellationToken))
        {
            case TemplateChangeResult.Unchanged unchanged:
                return TemplateView.From(unchanged.Current);
            case TemplateChangeResult.Replaced:
                _catalog.Warm(request.TenantId, template, change);
                return TemplateView.From(record);
            case TemplateChangeResult.NotFound:
                return new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate);
            case TemplateChangeResult.Referenced:
                return new OpenEhrProblem.AlreadyExists(InUse);
            case var other:
                throw new InvalidOperationException($"A template replacement returned '{other.GetType().Name}'.");
        }
    }
}
