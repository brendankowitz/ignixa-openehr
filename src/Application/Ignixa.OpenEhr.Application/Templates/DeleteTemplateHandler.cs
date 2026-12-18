// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="DeleteTemplateCommand"/>, each refusal in this order, the first that applies being the answer:
/// <see cref="OpenEhrProblem.NotSupported"/> when the storage cannot delete templates safely
/// (<see cref="TemplateLifecycleCapability"/>), before anything is read; the tenant has no such template (ordinal,
/// <see cref="OpenEhrProblem.NotFound"/>); a stored composition uses it or the tenant's FHIR Connect bootstrap depends on it
/// (<see cref="OpenEhrProblem.AlreadyExists"/>, one text for both), the
/// store checking both atomically with the deletion (<see cref="ITemplateLifecycle"/>). On success the answer is the
/// deleted template's metadata and the catalog's entry is evicted, so a composition naming the template is then refused
/// as naming an unknown one; a commit validated against it before is refused by the store and checked again
/// (<see cref="Domain.Storage.CommitResult.TemplateChanged"/>). The texts are fixed and quote nothing submitted.
/// </summary>
public sealed class DeleteTemplateHandler(ITemplateStore templates, IOpenEhrUnitOfWork unitOfWork, TemplateCatalog catalog)
    : IRequestHandler<DeleteTemplateCommand, OpenEhrResult<TemplateView>>
{
    /// <summary>
    /// The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for a template a stored composition uses or the
    /// tenant's FHIR Connect bootstrap depends on.
    /// </summary>
    internal const string InUse = "The template is used by stored compositions, so it cannot be deleted.";

    private readonly ITemplateLifecycle? _lifecycle = TemplateLifecycleCapability.Find(
        templates ?? throw new ArgumentNullException(nameof(templates)), unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork)));

    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public async Task<OpenEhrResult<TemplateView>> HandleAsync(DeleteTemplateCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_lifecycle is null)
        {
            return new OpenEhrProblem.NotSupported(TemplateLifecycleCapability.NotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.TemplateId);
        switch (await _lifecycle.DeleteAsync(request.TenantId, request.TemplateId, cancellationToken))
        {
            case TemplateChangeResult.Deleted deleted:
                _catalog.Evict(request.TenantId, request.TemplateId);
                return TemplateView.From(deleted.Previous);
            case TemplateChangeResult.NotFound:
                return new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate);
            case TemplateChangeResult.Referenced:
                return new OpenEhrProblem.AlreadyExists(InUse);
            case var other:
                throw new InvalidOperationException($"A template deletion returned '{other.GetType().Name}'.");
        }
    }
}
