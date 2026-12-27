// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="GetTemplateExampleQuery"/>: the required input example of the tenant's current revision of the
/// template (<see cref="TemplateExampleGenerator"/>), generated afresh on every request from the web template of the parse
/// the <see cref="TemplateCatalog"/> holds, with the operator's terminology rows and one instant of the clock.
/// </summary>
/// <remarks>
/// <para>
/// The example is answered only if a client could commit it unchanged: the unstamped example must have no
/// <see cref="RmValidator"/> or <see cref="TemplateValidator"/> finding (under the template gate's validation policy,
/// resolved once), and a disposable create plan of it, with the version uid a commit would assign, must pass the
/// <see cref="TemplateGate"/> against the same pinned template; both checks spend one per-command work budget, as one
/// command's validation does. Nothing else is consulted and nothing is written: no
/// EHR is looked up, no audit is made, no contribution is committed. Only the original, unstamped example is rendered
/// (with <see cref="CompositionRenderer"/>, the renderer of the formatted composition handlers).
/// Both generators and any simplified-format render share one cooperative elapsed-time allowance; validation keeps
/// its own budget.
/// </para>
/// <para>
/// Outcomes: a type or detail level other than input and required (the defaults when absent) is
/// <see cref="OpenEhrProblem.Invalid"/> with a fixed sentence, before any template is read; an unknown template id is
/// <see cref="OpenEhrProblem.NotFound"/>, whose message does not repeat the id; a template that has no web template or
/// whose example the generator refuses is Invalid with a fixed sentence and, for an allowlisted code, the code; an example
/// with any validation or gate finding is Invalid with one fixed sentence that reports none of them; a representation the
/// format cannot write, or one larger than the example cap (<see cref="TemplateExampleGenerator.MaxEncodedBytes"/>, or the
/// lesser <see cref="SdtFormatOptions.MaxOutputBytes"/>; canonical JSON and XML measured as serialized), is
/// <see cref="OpenEhrProblem.NotAcceptable"/>. Cancellation and a stored template that no longer
/// parses propagate as they do for every catalog lookup.
/// </para>
/// </remarks>
public sealed class GetTemplateExampleHandler(
    TemplateCatalog catalog,
    ITenantCodeMembershipRegistry codeMemberships,
    OpenEhrApplicationOptions options,
    ISystemIdProvider systemIds,
    TimeProvider timeProvider,
    IFlatFormat flat,
    IStructuredFormat structured,
    SdtFormatOptionsFactory sdtOptions)
    : IRequestHandler<GetTemplateExampleQuery, OpenEhrResult<TemplateExampleDocument>>
{
    /// <summary>The Invalid error of a known type or detail level other than input and required.</summary>
    internal const string Unsupported = "Only the example of type input at detail level required is supported.";

    /// <summary>The Invalid error of a type or detail level the specification does not define.</summary>
    internal const string UnknownParameter = "The example type must be input or output, and the detail level required, medium or complete.";

    /// <summary>The Invalid error of an example with a validation or template gate finding.</summary>
    internal const string NotValid = "The template's example does not validate against the template.";

    /// <summary>The NotAcceptable message of an example the requested format cannot write.</summary>
    internal const string NotRepresentable = "The example cannot be represented in the requested format.";

    private const string NotConstructible = "The template's example cannot be constructed";
    private const string Input = "input";
    private const string Required = "required";
    private const string Limit = "the example exceeds a limit of the server";
    private const string WorkLimit = "work-limit";

    private static readonly FrozenSet<string> Types = FrozenSet.Create(StringComparer.Ordinal, Input, "output");
    private static readonly FrozenSet<string> DetailLevels = FrozenSet.Create(StringComparer.Ordinal, Required, "medium", "complete");

    // The reason, by refusal code, a generator refusal is reported with; any other code is reported without one.
    private static readonly FrozenDictionary<string, string> Reasons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["missing-evidence"] = "no admissible value is known for a required field",
        ["unsatisfiable-constraint"] = "a required value or count cannot satisfy the template",
        ["unsupported-branch"] = "a required branch of the template has no example form",
        ["unresolved-term"] = "a term has no display in the template or the server's terminology rows",
        ["unsupported-template"] = "the template has a route or a constraint no example can meet",
        ["missing-required"] = "a field the template requires has no value",
        ["cardinality"] = "an occurrence count does not satisfy the template",
        ["unsupported-offset"] = "an event offset of the template cannot be applied",
        ["depth-limit"] = Limit,
        ["node-limit"] = Limit,
        ["text-limit"] = Limit,
        [WorkLimit] = Limit,
        ["output-limit"] = Limit,
        ["key-limit"] = Limit,
        ["value-limit"] = Limit,
        ["array-limit"] = Limit,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly TemplateCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    private readonly OpenEhrApplicationOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly IFlatFormat _flat = flat ?? throw new ArgumentNullException(nameof(flat));
    private readonly IStructuredFormat _structured = structured ?? throw new ArgumentNullException(nameof(structured));
    private readonly SdtFormatOptionsFactory _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));
    private readonly TemplateGate _gate = new(catalog, codeMemberships, options);

    /// <summary>
    /// Gets the most bytes an answered example may have in any representation, before the lesser
    /// <see cref="SdtFormatOptions.MaxOutputBytes"/> applies: <see cref="TemplateExampleGenerator.MaxEncodedBytes"/>, and a
    /// test seam for a small bound.
    /// </summary>
    internal int MaxExampleBytes { get; init; } = TemplateExampleGenerator.MaxEncodedBytes;

    /// <exception cref="ArgumentOutOfRangeException">The request's output is <see cref="CompositionOutput.None"/>.</exception>
    public async Task<OpenEhrResult<TemplateExampleDocument>> HandleAsync(GetTemplateExampleQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        TenantId.ThrowIfDefault(request.TenantId);
        ArgumentNullException.ThrowIfNull(request.TemplateId);
        ArgumentNullException.ThrowIfNull(request.Output);
        if (request.Output is CompositionOutput.None)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "An example is always answered in a representation.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Parameters(request.Type, request.DetailLevel) is { } refused)
        {
            return new OpenEhrProblem.Invalid([refused]);
        }

        string systemId = _systemIds.GetSystemId(request.TenantId);
        SdtFormatOptions codecOptions = _sdtOptions.Create(_timeProvider.GetUtcNow());
        long startedAt = codecOptions.WorkClock.GetTimestamp();

        // One template text for the whole request: the example is generated, validated and gated against one pinned entry.
        var pins = new TemplatePins(_catalog, request.TenantId, _options.TemplateValidationMaxTemplatesPerCommand);
        (_, CatalogTemplate? template) = await pins.GetAsync(request.TemplateId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (template is null)
        {
            return new OpenEhrProblem.NotFound(GetTemplateHandler.NoSuchTemplate);
        }

        // The generators are synchronous: cancellation is checked between them, so a canceled request is never answered
        // with what they produced, nor with a problem its cancellation caused.
        TimeSpan remaining = RemainingTime();
        if (remaining <= TimeSpan.Zero)
        {
            return new OpenEhrProblem.Invalid([NotConstructible + "."]);
        }

        WebTemplate webTemplate;
        try
        {
            WebTemplateOptions generationOptions = _sdtOptions.CreateWebTemplate(cancellationToken) with { MaxElapsedTime = remaining };
            webTemplate = WebTemplateGenerator.Generate(template.Template, generationOptions);
        }
        catch (WebTemplateGenerationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new OpenEhrProblem.Invalid([NotConstructible + "."]);
        }

        remaining = RemainingTime();
        if (remaining <= TimeSpan.Zero)
        {
            return new OpenEhrProblem.Invalid([Refusal(WorkLimit)]);
        }

        SdtReadResult generated = TemplateExampleGenerator.Generate(webTemplate, codecOptions with { MaxElapsedTime = remaining }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!generated.IsSuccess)
        {
            return new OpenEhrProblem.Invalid([Refusal(generated.Issues[0].Code)]);
        }

        Composition example = generated.Composition;
        bool committable = await IsCommittableAsync(example, template, pins, systemId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!committable)
        {
            return new OpenEhrProblem.Invalid([NotValid]);
        }

        // Every representation is bounded by the example cap, or the lesser MaxOutputBytes: FLAT and STRUCTURED as the
        // codec writes them, canonical JSON and XML as serialized. Larger is a representation this server does not answer.
        SdtFormatOptions renderOptions = codecOptions with
        {
            MaxOutputBytes = Math.Min(codecOptions.MaxOutputBytes, MaxExampleBytes),
            CancellationToken = cancellationToken,
        };
        if (request.Output is CompositionOutput.Flat or CompositionOutput.Structured)
        {
            remaining = RemainingTime();
            if (remaining <= TimeSpan.Zero)
            {
                return new OpenEhrProblem.NotAcceptable(NotRepresentable);
            }

            renderOptions = renderOptions with { MaxElapsedTime = remaining };
        }

        CompositionDocument? document = CompositionRenderer.Render(
            example, webTemplate, request.Output, _flat, _structured, renderOptions, maxCanonicalBytes: renderOptions.MaxOutputBytes, cancellationToken);
        return document is null
            ? new OpenEhrProblem.NotAcceptable(NotRepresentable)
            : new TemplateExampleDocument(document, SdtWarningCount.Of(generated.Issues, webTemplate.Issues));

        TimeSpan RemainingTime()
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan elapsed = codecOptions.WorkClock.GetElapsedTime(startedAt);
            cancellationToken.ThrowIfCancellationRequested();
            return codecOptions.MaxElapsedTime - elapsed;
        }
    }

    /// <summary>The refusal of the requested type and detail level, or null for input at required (the defaults).</summary>
    private static string? Parameters(string? type, string? detailLevel)
    {
        string requestedType = type ?? Input;
        string requestedLevel = detailLevel ?? Required;
        if (!Types.Contains(requestedType) || !DetailLevels.Contains(requestedLevel))
        {
            return UnknownParameter;
        }

        return requestedType == Input && requestedLevel == Required ? null : Unsupported;
    }

    private static string Refusal(string code) =>
        Reasons.TryGetValue(code, out string? reason) ? $"{NotConstructible}: {reason}. ({code})" : NotConstructible + ".";

    /// <summary>
    /// Whether <paramref name="example"/> passes every check a commit makes: RM and template validation of the unstamped
    /// example, then the template gate on a disposable create plan, whose own copy gets the prospective version uid. The
    /// example itself is never changed.
    /// </summary>
    private async Task<bool> IsCommittableAsync(Composition example, CatalogTemplate template, TemplatePins pins, string systemId, CancellationToken cancellationToken)
    {
        if (RmValidator.Validate(example).Count > 0)
        {
            return false;
        }

        // One command: the gate's policy (value-set references fail closed without the tenant's membership source),
        // resolved once, and one per-command work budget, which both checks spend.
        TemplateValidationOptions validation = _gate.ValidationFor(pins.TenantId);
        TemplateValidationWorkBudget budget = _gate.NewCommandBudget();
        if (TemplateValidator.Validate(budget, example, template.Template, validation, cancellationToken).Count > 0)
        {
            return false;
        }

        OpenEhrResult<VersionPlan> plan = VersionPlan.NewComposition(example, AuditInput.Empty);
        if (!plan.IsSuccess)
        {
            return false;
        }

        TemplateCheck check = await _gate.CheckAsync(pins, systemId, [plan.Value], label: null, validation, budget, cancellationToken);
        return check.Findings.Count == 0;
    }
}
