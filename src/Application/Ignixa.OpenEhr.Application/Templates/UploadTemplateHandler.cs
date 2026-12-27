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
/// Handles <see cref="UploadTemplateCommand"/>. The OPT is parsed as text (see <see cref="TemplateCatalog"/>: the
/// encoding its XML declaration names is ignored, since the text is already decoded, but the declaration and the rest of
/// the text as stored must be well-formed XML; within the parser's default size limit and element nesting depth, checked
/// while the text is read; the parser rejects a blank
/// template id) and must name a template id that meets the path-segment policy of the get route
/// (<see cref="TemplateIdPathSegment"/>; one that does not is refused with a fixed message that does not quote it), have
/// at most <see cref="OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes"/> UTF-8 bytes (longer is refused the same way,
/// before anything is stored or cached; the get route reads the same option) and a
/// non-blank concept; otherwise the command is
/// <see cref="OpenEhrProblem.Invalid"/> with a fixed message, naming only the line and position of a parse failure, never
/// the reader's or parser's reason, which quotes the document. Text with an unpaired surrogate is no XML and is Invalid too
/// (these checks are <see cref="TemplateUploadRules"/>, which the FHIR integration's bootstrap applies to every OPT before
/// it provisions any). The
/// characters parsed are the characters stored, exactly as received, and the ones a later read returns. A template the
/// parser reads with warnings (<see cref="OperationalTemplate.Issues"/>, for
/// example children outside any attribute) is accepted, as the CNF corpus requires of its valid templates; its warnings are
/// reported by <see cref="TemplateValidator"/>, so every composition commit against it is
/// <see cref="OpenEhrProblem.Unprocessable"/>. A template stored is also handed, parsed, with its revision, to the
/// <see cref="TemplateCatalog"/>, so a lookup after the upload does not read the store again unless the catalog's bound has
/// evicted it meanwhile, or a newer change of the template (a deletion or replacement completing first) did; see
/// <see cref="TemplateCatalog.Warm"/>.
/// </summary>
/// <remarks>
/// A template id the tenant already has is <see cref="OpenEhrProblem.AlreadyExists"/> for an add-only command
/// (<see cref="UploadTemplateCommand.AddOnly"/>, the FHIR bootstrap's); otherwise it is decided by
/// <see cref="TemplateUploadOptions.Reupload"/>. With
/// <see cref="TemplateReuploadPolicy.Reject"/> (the default) the upload is <see cref="OpenEhrProblem.AlreadyExists"/> and the
/// stored template is kept. With the opt-in <see cref="TemplateReuploadPolicy.ReplaceUnreferenced"/>: text ordinal-equal to the
/// stored text succeeds and changes nothing, answering the stored template's metadata (its created timestamp is the first
/// upload's); different text replaces the template through <see cref="ITemplateLifecycle"/> when the storage can (the
/// template store implements that port and the unit of work declares <see cref="IEnforcesTemplateRevisions"/>; otherwise
/// <see cref="OpenEhrProblem.AlreadyExists"/> as with <see cref="TemplateReuploadPolicy.Reject"/>, never 501), answering
/// the new metadata, unless a stored composition uses the template or the tenant's FHIR Connect bootstrap depends on it
/// (<see cref="OpenEhrProblem.AlreadyExists"/> naming the first reason for both). When the storage can replace templates, the store makes that whole decision atomically
/// (<see cref="ITemplateLifecycle.ReplaceAsync"/> answers <see cref="TemplateChangeResult.Unchanged"/> for the same text),
/// so concurrent uploads of one new text write it once and all succeed. A template deleted between the add and the
/// replacement is added again, once; one taken again meanwhile by any add, whatever its text, is
/// <see cref="OpenEhrProblem.AlreadyExists"/>. The capability is found by type checks on the injected store and unit of
/// work, as <see cref="ListTemplatesHandler"/> finds its port.
/// </remarks>
public sealed class UploadTemplateHandler(
    ITemplateStore templates,
    IOpenEhrUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    TemplateCatalog catalog,
    OpenEhrApplicationOptions options,
    TemplateUploadOptions uploadOptions)
    : IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>>
{
    /// <summary>The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for a template id the upload cannot take.</summary>
    internal const string TemplateIdTaken = "A template with this template id already exists in the tenant.";

    /// <summary>The message of the <see cref="OpenEhrProblem.AlreadyExists"/> for a different OPT under a template id in use.</summary>
    internal const string TemplateInUse =
        "A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.";

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly OpenEhrApplicationOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TemplateUploadOptions _uploadOptions = uploadOptions ?? throw new ArgumentNullException(nameof(uploadOptions));

    // Replacing is safe only when commits state and the store enforces the revisions they validated against.
    private readonly ITemplateLifecycle? _lifecycle = TemplateLifecycleCapability.Find(
        templates, unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork)));

    public async Task<OpenEhrResult<TemplateView>> HandleAsync(UploadTemplateCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.OptXml);

        // The parse below is synchronous and may take long, so a request already canceled is not parsed.
        cancellationToken.ThrowIfCancellationRequested();
        OpenEhrResult<CatalogTemplate> checkedTemplate = TemplateUploadRules.Check(request.OptXml, _options);
        if (!checkedTemplate.IsSuccess)
        {
            return checkedTemplate.Problem;
        }

        CatalogTemplate template = checkedTemplate.Value;

        // Cancellation during the parse is honoured before anything is stored.
        cancellationToken.ThrowIfCancellationRequested();
        TemplateRecord record = TemplateRecords.New(template.Template, request.OptXml, _timeProvider);

        // Begun before the store changes, so a newer change's eviction keeps this one from being published over it.
        TemplateCatalogChange change = _catalog.BeginChange();
        if (await _templates.AddAsync(request.TenantId, record, cancellationToken))
        {
            return Stored(request.TenantId, template, record, change);
        }

        // The stored template is kept unless the policy replaces it, and its text may differ from this one, so nothing parsed
        // here is cached until this text is stored.
        return request.AddOnly || _uploadOptions.Reupload == TemplateReuploadPolicy.Reject
            ? new OpenEhrProblem.AlreadyExists(TemplateIdTaken)
            : await ReuploadAsync(request.TenantId, template, record, change, cancellationToken);
    }

    private async Task<OpenEhrResult<TemplateView>> ReuploadAsync(
        TenantId tenantId, CatalogTemplate template, TemplateRecord record, TemplateCatalogChange change, CancellationToken cancellationToken)
    {
        if (_lifecycle is null)
        {
            // Storage that cannot replace templates cannot delete them either, so the stored text read here stays stored.
            TemplateRecord? stored = await _templates.GetAsync(tenantId, record.TemplateId, cancellationToken);
            return stored is not null && string.Equals(stored.OptXml, record.OptXml, StringComparison.Ordinal)
                ? TemplateView.From(stored)
                : new OpenEhrProblem.AlreadyExists(TemplateIdTaken);
        }

        // The store decides "this text already", "replaced" and "in use" in one atomic step, so two uploads of one new text
        // write it once (the second answers the first's metadata), and one racing a composition committed against the first
        // still succeeds.
        switch (await _lifecycle.ReplaceAsync(tenantId, record, cancellationToken))
        {
            case TemplateChangeResult.Unchanged unchanged:
                return TemplateView.From(unchanged.Current);
            case TemplateChangeResult.Replaced:
                return Stored(tenantId, template, record, change);
            case TemplateChangeResult.Referenced:
                return new OpenEhrProblem.AlreadyExists(TemplateInUse);
            case TemplateChangeResult.NotFound:
                // Deleted since the add found it taken: added again, once.
                return await _templates.AddAsync(tenantId, record, cancellationToken)
                    ? Stored(tenantId, template, record, change)
                    : new OpenEhrProblem.AlreadyExists(TemplateIdTaken);
            case var other:
                throw new InvalidOperationException($"A template replacement returned '{other.GetType().Name}'.");
        }
    }

    // The catalog's entry is replaced by this parse unless a newer change of the template evicted since this one began.
    private TemplateView Stored(TenantId tenantId, CatalogTemplate template, TemplateRecord record, TemplateCatalogChange change)
    {
        _catalog.Warm(tenantId, template, change);
        return TemplateView.From(record);
    }
}
