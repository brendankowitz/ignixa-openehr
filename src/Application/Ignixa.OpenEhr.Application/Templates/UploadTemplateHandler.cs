// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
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
/// <see cref="OpenEhrProblem.Unprocessable"/>. A template id already used in the tenant is
/// <see cref="OpenEhrProblem.AlreadyExists"/> and the stored template is kept. A template stored is also handed, parsed,
/// to the <see cref="TemplateCatalog"/>, so a lookup after the upload does not read the store again unless the catalog's
/// bound has evicted it meanwhile.
/// </summary>
public sealed class UploadTemplateHandler(
    ITemplateStore templates,
    TimeProvider timeProvider,
    TemplateCatalog catalog,
    OpenEhrApplicationOptions options)
    : IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly OpenEhrApplicationOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    public async Task<OpenEhrResult<TemplateView>> HandleAsync(UploadTemplateCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.OptXml);

        // The parse below is synchronous and may take long, so a request already canceled is not parsed.
        cancellationToken.ThrowIfCancellationRequested();
        OpenEhrResult<OperationalTemplate> checkedTemplate = TemplateUploadRules.Check(request.OptXml, _options);
        if (!checkedTemplate.IsSuccess)
        {
            return checkedTemplate.Problem;
        }

        OperationalTemplate template = checkedTemplate.Value;

        // Cancellation during the parse is honoured before anything is stored.
        cancellationToken.ThrowIfCancellationRequested();

        // Whole milliseconds, as commit times are: stores keep millisecond precision, so the returned view equals a read.
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var record = new TemplateRecord(
            template.TemplateId,
            request.OptXml,
            template.Concept,
            template.Definition.ArchetypeId,
            now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond)));
        if (!await _templates.AddAsync(request.TenantId, record, cancellationToken))
        {
            // The stored template is kept and its text may differ from this one, so nothing parsed here is cached.
            return new OpenEhrProblem.AlreadyExists("A template with this template id already exists in the tenant.");
        }

        _catalog.Warm(request.TenantId, template, TemplateRevision.Of(request.OptXml));
        return TemplateView.From(record);
    }
}
