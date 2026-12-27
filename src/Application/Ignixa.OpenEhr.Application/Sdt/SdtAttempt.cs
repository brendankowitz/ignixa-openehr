// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// The simplified-format work of one attempt of a command: it decodes each body with the web template of the template
/// the attempt pinned (<see cref="TemplatePins"/>) and renders the committed copies with the same web template and
/// options. A web template is generated once per tenant, template id and revision the attempt uses, and cached by the
/// attempt alone: nothing generated outlives the attempt, and no other request shares it. The read warnings, and the
/// generator warnings of each web template a successful read used, once however many reads used it, are kept for the
/// attempt's answer. Owned by one attempt and used by it alone, one call at a time; not thread-safe.
/// </summary>
/// <remarks>
/// The codecs are synchronous. The request's token reaches each generation, read and render (they throw
/// <see cref="OperationCanceledException"/> at their next charge), and cancellation is also checked between them, so a
/// canceled request is never answered with what a codec produced, nor with a problem its cancellation caused. The attempt
/// shares one elapsed-time allowance across generation, reads and simplified-format renders. Each codec gets only the
/// time left at entry; expiry is cooperative and maps to the same problem as that operation's own <c>work-limit</c>
/// refusal. These calls run before the store commits (a render in the committer's <c>beforeSubmit</c>).
/// </remarks>
internal sealed class SdtAttempt
{
    // Match the codec's root-level expiry issue; its factory is internal to Core.
    private static readonly SdtIssue ElapsedLimit = new("/", "work-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit);

    private readonly TemplatePins _pins;
    private readonly IFlatFormat _flat;
    private readonly IStructuredFormat _structured;
    private readonly SdtFormatOptions _options;
    private readonly SdtFormatOptionsFactory _sdtOptions;
    private readonly long _startedAt;
    private readonly Dictionary<(TenantId TenantId, string TemplateId, TemplateRevision Revision), WebTemplate> _webTemplates = [];
    private readonly List<SdtIssue> _warnings = [];

    // The web templates of the successful reads; the cache hands out one instance per key, so each is counted once.
    private readonly HashSet<WebTemplate> _readWith = new(ReferenceEqualityComparer.Instance);

    public SdtAttempt(TemplatePins pins, IFlatFormat flat, IStructuredFormat structured, SdtFormatOptions options, SdtFormatOptionsFactory sdtOptions)
    {
        _pins = pins ?? throw new ArgumentNullException(nameof(pins));
        _flat = flat ?? throw new ArgumentNullException(nameof(flat));
        _structured = structured ?? throw new ArgumentNullException(nameof(structured));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));
        _startedAt = _options.WorkClock.GetTimestamp();
    }

    /// <summary>
    /// Gets the warnings of the attempt's successful reads and of the web templates they were read with, each web template's
    /// once, counted together by code.
    /// </summary>
    public ImmutableArray<SdtWarningCount> Warnings => SdtWarningCount.Of(_warnings, _readWith.SelectMany(webTemplate => webTemplate.Issues));

    /// <summary>
    /// Decodes <paramref name="body"/> with the web template of the template its id names, as the attempt pins it: the
    /// composition (a fresh graph, before any server uid, naming the template it was decoded with) and the web template it
    /// was read with, or the body's problem (see <see cref="SdtRefusals"/>): <see cref="SdtRefusals.UnknownTemplate"/> when
    /// the tenant has no such template, <see cref="GetWebTemplateHandler.NotExpressible"/> when it has no web template,
    /// <see cref="SdtRefusals.OtherTemplate"/> when the composition names another template, all
    /// <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="StoredTemplateUnparseableException">The stored template does not parse: a server fault.</exception>
    public async Task<OpenEhrResult<(Composition Composition, WebTemplate WebTemplate)>> DecodeAsync(
        ParsedSdtBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        (bool withinLimit, CatalogTemplate? template) = await _pins.GetAsync(body.Body.TemplateId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!withinLimit)
        {
            return new OpenEhrProblem.Unprocessable([TemplateGate.TemplatesLimit]);
        }

        if (template is null)
        {
            return new OpenEhrProblem.Unprocessable([SdtRefusals.UnknownTemplate]);
        }

        WebTemplate? webTemplate;
        try
        {
            webTemplate = WebTemplateOf(body.Body.TemplateId, template, cancellationToken);
        }
        catch (WebTemplateGenerationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new OpenEhrProblem.Unprocessable([GetWebTemplateHandler.NotExpressible]);
        }

        if (webTemplate is null)
        {
            return new OpenEhrProblem.Unprocessable([GetWebTemplateHandler.NotExpressible]);
        }

        TimeSpan remaining = RemainingTime(cancellationToken);
        if (remaining <= TimeSpan.Zero)
        {
            return SdtRefusals.Of(ElapsedLimit);
        }

        SdtFormatOptions options = _options with { MaxElapsedTime = remaining, CancellationToken = cancellationToken };
        SdtReadResult read = body.Body.Shape == SdtShape.Flat
            ? _flat.Read(body.Root, webTemplate, options)
            : _structured.Read(body.Root, webTemplate, options);
        cancellationToken.ThrowIfCancellationRequested();
        if (!read.IsSuccess)
        {
            return SdtRefusals.Of(read.Issues[0]);
        }

        // The template check validates a composition against the template its archetype details name: one that names
        // another than the template it was decoded with would be validated against a template this attempt did not
        // decode it with, so it is refused before it is planned, and the other id is never looked up.
        if (!string.Equals(read.Composition.ArchetypeDetails?.TemplateId?.Value, body.Body.TemplateId, StringComparison.Ordinal))
        {
            return new OpenEhrProblem.Unprocessable([SdtRefusals.OtherTemplate]);
        }

        _warnings.AddRange(read.Issues);
        _readWith.Add(webTemplate);
        return (read.Composition, webTemplate);
    }

    /// <summary>
    /// Decodes <paramref name="body"/> as <see cref="DecodeAsync"/> does and takes the decoded composition's canonical JSON
    /// once, under the options' <see cref="SdtFormatOptions.MaxOutputBytes"/> (refused with
    /// <see cref="CanonicalSnapshot.TooLarge"/> as soon as it passes it): the one representation a write plans from and
    /// compares meanings by. A create's root uid is the server's to assign, so when <paramref name="create"/> the decoded
    /// one is dropped first: the attribute, not the instance, which a nested reference still writes. It neither counts
    /// towards the ceiling nor is part of the meaning. Nested uids are content and stay; an update keeps its root uid for
    /// planning to check against the object it names.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="StoredTemplateUnparseableException">The stored template does not parse: a server fault.</exception>
    public async Task<OpenEhrResult<(CanonicalSnapshot Content, WebTemplate WebTemplate)>> DecodeContentAsync(
        ParsedSdtBody body, bool create, CancellationToken cancellationToken)
    {
        OpenEhrResult<(Composition Composition, WebTemplate WebTemplate)> decoded = await DecodeAsync(body, cancellationToken);
        if (!decoded.IsSuccess)
        {
            return decoded.Problem;
        }

        // The composition is this attempt's own, so the uid is dropped from it directly.
        Composition composition = decoded.Value.Composition;
        if (create)
        {
            composition.Uid = null;
        }

        OpenEhrResult<CanonicalSnapshot> content = CanonicalSnapshot.Of(composition, _options.MaxOutputBytes);
        cancellationToken.ThrowIfCancellationRequested();
        return content.IsSuccess ? (content.Value, decoded.Value.WebTemplate) : content.Problem;
    }

    /// <summary>
    /// Renders <paramref name="composition"/>, a committed copy with its server-assigned uid, in <paramref name="output"/>,
    /// with <paramref name="webTemplate"/> (the one it was decoded with) for FLAT and STRUCTURED. A composition the format
    /// cannot write, or canonical XML cannot carry, is <see cref="OpenEhrProblem.NotAcceptable"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="output"/> is <see cref="CompositionOutput.None"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public OpenEhrResult<CompositionDocument> Render(
        Composition composition, WebTemplate webTemplate, CompositionOutput output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webTemplate);
        SdtFormatOptions options = _options;
        if (output is CompositionOutput.Flat or CompositionOutput.Structured)
        {
            TimeSpan remaining = RemainingTime(cancellationToken);
            if (remaining <= TimeSpan.Zero)
            {
                return new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRenderable);
            }

            options = options with { MaxElapsedTime = remaining };
        }

        return CompositionRenderer.Render(composition, webTemplate, output, _flat, _structured, options, cancellationToken) is { } document
            ? document
            : new OpenEhrProblem.NotAcceptable(SdtRefusals.NotRenderable);
    }

    private WebTemplate? WebTemplateOf(string templateId, CatalogTemplate template, CancellationToken cancellationToken)
    {
        var key = (_pins.TenantId, templateId, template.Revision);
        if (!_webTemplates.TryGetValue(key, out WebTemplate? webTemplate))
        {
            TimeSpan remaining = RemainingTime(cancellationToken);
            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            WebTemplateOptions options = _sdtOptions.CreateWebTemplate(cancellationToken) with { MaxElapsedTime = remaining };
            webTemplate = WebTemplateGenerator.Generate(template.Template, options);
            _webTemplates.Add(key, webTemplate);
        }

        return webTemplate;
    }

    private TimeSpan RemainingTime(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TimeSpan elapsed = _options.WorkClock.GetElapsedTime(_startedAt);
        cancellationToken.ThrowIfCancellationRequested();
        return _options.MaxElapsedTime - elapsed;
    }
}
