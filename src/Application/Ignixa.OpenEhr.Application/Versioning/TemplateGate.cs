// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Validates the COMPOSITION of each planned create or update of one command against the operational template it names
/// (<c>archetype_details.template_id</c>), as provisioned in the tenant (ADR 2612 decision 3). It runs on the plan's own
/// validated copy, with the version uid the commit assigns, after planning succeeded and before any check that needs the
/// store. Every finding is a content error:
/// a missing template id, a template the tenant has not provisioned, and each <see cref="TemplateValidator"/> issue,
/// including <c>unsupported-constraint</c> (F27) and the template's own parser warnings. Other plans (an EHR_STATUS, a
/// delete) have nothing to check, and neither has an update whose preceding version is numbered <c>int.MaxValue</c>: it
/// can never commit, so the committer answers it from the store (see <see cref="OpenEhrProblem"/>), even when its
/// content would fail the template.
/// A value-set code reference (<c>ValueSet/$expand?url=...</c>) is decided by the code membership source pinned for the
/// command's tenant in the <see cref="ITenantCodeMembershipRegistry"/>; a tenant without one is validated fail-closed
/// (<see cref="ValueSetMembershipPolicy.RequireProvider"/>), so such a code is an <c>unsupported-constraint</c> finding
/// (F94).
/// The validator's work is bounded twice: each COMPOSITION within
/// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerComposition"/>, and all the COMPOSITIONs of one
/// command (a direct <c>POST</c> or <c>PUT</c>, or a contribution) within one
/// <see cref="TemplateValidationWorkBudget"/> of
/// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand"/>, created by each public
/// <c>CheckAsync</c> call and used by it alone, or (the internal overload) the caller's, which another check of the same
/// command shares. The validator reports a fixed work-limit
/// <c>unsupported-constraint</c> finding when a work charge is denied, replacing any other finding for that COMPOSITION,
/// so the command is <see cref="OpenEhrProblem.Unprocessable"/> and nothing is committed; the check stops there, and
/// the remaining versions are not checked (their templates are neither read nor validated). Once the command's budget
/// is spent, a later COMPOSITION may instead fail before any work charge, because it has no template or names an
/// unknown template, or because its template's findings reach the diagnostic limit first, and return those findings;
/// the check then goes on.
/// What one command reports and reads is bounded too, so that a command of many COMPOSITIONs cannot retain the
/// validator's per-COMPOSITION diagnostic text once per COMPOSITION, nor read and parse many cold templates: its
/// findings in number (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand"/>) and in
/// characters as reported, version labels included
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand"/>), and the distinct template
/// ids it looks up (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand"/>), each looked up
/// once per command whether or not the tenant has it. Reaching any of these ends the check with one fixed, unlabelled
/// finding at <c>/</c>, and the remaining versions are not checked.
/// Cancellation is observed while validating, as <see cref="OperationCanceledException"/>, never as a finding.
/// </summary>
/// <remarks>
/// A validator issue is reported as <c>{path}: {message} ({code})</c>. The validator's own message is never reported: it
/// can carry text an uploaded OPT supplied (an RM type name, a node id, an internal reference's target path, a parser
/// warning naming the dropped constraint), and an OPT is submitted data too. The message is instead a fixed sentence
/// chosen by the issue's code (<see cref="Sentence"/>), except the validator's typed limit findings
/// (<see cref="TemplateValidationIssue.LimitReason"/>), which have their own fixed sentences at <c>/</c>; unknown codes get a generic one. A parser
/// warning about the template itself, which the validator reports at <c>/</c>, also names its line and position in the
/// OPT, numbers taken from the parsed <see cref="OperationalTemplateIssue"/>. A finding about the template's own
/// declarations or the constrained graph as a whole (<see cref="TemplateLevelCodes"/>) is reported at <c>/</c>: Core
/// locates an internal reference by the path of its declaration, built from the OPT's raw node ids and attribute names.
/// An unknown-attribute finding also uses an unverified OPT attribute name in its path, so it too is reported at
/// <c>/</c>. Any other path is rendered from RM vocabulary alone (<see cref="PublicPath"/>): its attribute names, while
/// each is an attribute of some registered RM type, and its list positions. Every predicate (a list member's node id or
/// archetype id, which the composition and the template both supply) is dropped, so neither the template id the client
/// sent nor any other submitted value is echoed.
/// </remarks>
internal sealed partial class TemplateGate
{
    private const string TemplateIdPath = "/archetype_details/template_id";

    private const string UnaddressableChildrenCode = "unaddressable-children";

    private const string FindingsLimit =
        "/: The template findings exceed the server's per-request limit; the remaining findings are not reported and the remaining versions are not checked.";

    /// <summary>The fixed finding of a command that names more distinct template ids than one command looks up.</summary>
    internal const string TemplatesLimit = "/: The request names more templates than the server checks per request.";

    // The attribute names of every registered RM type: fixed vocabulary, the only names a reported path may contain. An
    // OPT's rm_attribute_name outside it is template text.
    private static readonly FrozenSet<string> RmAttributeNames = RmTypeRegistry.All
        .SelectMany(type => type.Attributes, (_, attribute) => attribute.Name)
        .ToFrozenSet(StringComparer.Ordinal);

    // Findings whose path includes raw OPT text (internal-reference, unknown-attribute), about the constrained graph as
    // a whole, or about parser warnings, are reported at the template level. So are the validator's limit findings
    // (TemplateValidationIssue.LimitReason), whatever their code.
    private static readonly FrozenSet<string> TemplateLevelCodes = new[]
    {
        "internal-reference", "unknown-attribute", "cycle", "depth-limit", UnaddressableChildrenCode,
        OperationalTemplateIssue.UnappliedTemplateConstraintCode,
    }.ToFrozenSet(StringComparer.Ordinal);

    private readonly TemplateCatalog _templates;
    private readonly ITenantCodeMembershipRegistry _codeMemberships;
    private readonly TemplateValidationOptions _perComposition;
    private readonly int _maxWorkUnitsPerCommand;
    private readonly int _maxFindingsPerCommand;
    private readonly int _maxFindingCharactersPerCommand;
    private readonly int _maxTemplatesPerCommand;

    /// <summary>
    /// Initializes a new instance of the <see cref="TemplateGate"/> class with the work, finding and template limits of
    /// <paramref name="options"/>, and the tenants' code membership sources of <paramref name="codeMemberships"/>.
    /// </summary>
    public TemplateGate(TemplateCatalog templates, ITenantCodeMembershipRegistry codeMemberships, OpenEhrApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(templates);
        ArgumentNullException.ThrowIfNull(codeMemberships);
        ArgumentNullException.ThrowIfNull(options);
        _templates = templates;
        _codeMemberships = codeMemberships;

        // Fail-closed for a tenant without a membership source (F94): a value-set reference is then an unsupported
        // constraint, never a lexical pass.
        _perComposition = new TemplateValidationOptions
        {
            MaxWorkUnits = options.TemplateValidationMaxWorkUnitsPerComposition,
            ValueSetMembershipPolicy = ValueSetMembershipPolicy.RequireProvider,
        };
        _maxWorkUnitsPerCommand = options.TemplateValidationMaxWorkUnitsPerCommand;
        _maxFindingsPerCommand = options.TemplateValidationMaxFindingsPerCommand;
        _maxFindingCharactersPerCommand = options.TemplateValidationMaxFindingCharactersPerCommand;
        _maxTemplatesPerCommand = options.TemplateValidationMaxTemplatesPerCommand;
    }

    /// <summary>
    /// Returns the content errors of <paramref name="plans"/>' COMPOSITIONs, the plans of one command, in their order
    /// (<see cref="TemplateCheck.Findings"/>, empty when every COMPOSITION conforms), and the revision of each template
    /// the check looked up and the tenant has (<see cref="TemplateCheck.Revisions"/>), from the same catalog entry as the
    /// parse it validated against. Given <paramref name="label"/>, each finding of the plan at index <c>i</c>
    /// is reported as <c>{label(i)}: {finding}</c>. The plans share one work budget, spent in their order. Each
    /// COMPOSITION is validated as it will be stored: its uid is first set to the version uid the commit assigns
    /// (<see cref="VersionPlan.VersionUid"/> with <paramref name="systemId"/>, the tenant's system id read once for the
    /// command and given to the committer too), replacing an absent uid (a create) or the caller's (an update). A plan
    /// with no such uid (its preceding version is the last a version uid can number) is not checked, since it never
    /// commits. The check stops at the first terminal finding, and no later plan's template is read or validated: a
    /// COMPOSITION's work-limit finding, reported as its own finding (the command is already unprocessable, and once the
    /// command's budget is spent no later COMPOSITION could pass); a finding that would take the reported findings past
    /// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand"/> or their characters, labels
    /// included, past <see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand"/>, which is
    /// replaced by one fixed finding at <c>/</c>; or a template id that would take the distinct template ids looked up
    /// (each once, whether or not the tenant has it) past
    /// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand"/>, which is not looked up, its
    /// COMPOSITION going unchecked, and adds one fixed finding at <c>/</c>. A fixed finding at <c>/</c> is never labelled
    /// and not counted against either finding limit.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="StoredTemplateUnparseableException">
    /// The stored text of a template looked up does not parse: a server fault, never a finding.
    /// </exception>
    public Task<TemplateCheck> CheckAsync(
        TenantId tenantId,
        string systemId,
        IReadOnlyList<VersionPlan> plans,
        Func<int, string>? label,
        CancellationToken cancellationToken) =>
        CheckAsync(new TemplatePins(_templates, tenantId, _maxTemplatesPerCommand), systemId, plans, label, cancellationToken);

    /// <summary>
    /// As the overload that looks the templates up itself, but with the templates <paramref name="pins"/> holds: an id
    /// already pinned (by the attempt that prepared the plans) is validated against that entry and never looked up again,
    /// and an id not yet pinned is looked up and pinned within the pins' bound, which replaces
    /// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand"/> as the bound on the distinct ids.
    /// <see cref="TemplateCheck.Revisions"/> is every pinned template the tenant has.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="StoredTemplateUnparseableException">
    /// The stored text of a template looked up does not parse: a server fault, never a finding.
    /// </exception>
    public Task<TemplateCheck> CheckAsync(
        TemplatePins pins,
        string systemId,
        IReadOnlyList<VersionPlan> plans,
        Func<int, string>? label,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pins);
        return CheckAsync(pins, systemId, plans, label, ValidationFor(pins.TenantId), NewCommandBudget(), cancellationToken);
    }

    /// <summary>
    /// The validation policy the gate applies to <paramref name="tenantId"/>'s COMPOSITIONs: the per-COMPOSITION work
    /// bound, value-set references fail-closed, and the tenant's code membership source when it has one. Resolved once
    /// per call, so a caller that validates the same command itself resolves it once for both.
    /// </summary>
    internal TemplateValidationOptions ValidationFor(TenantId tenantId) =>
        _codeMemberships.TryGet(tenantId, out ICodeReferenceMembership? membership)
            ? _perComposition with { CodeReferenceMembership = membership }
            : _perComposition;

    /// <summary>A fresh budget of <see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand"/>, one command's.</summary>
    internal TemplateValidationWorkBudget NewCommandBudget() => new(_maxWorkUnitsPerCommand);

    /// <summary>
    /// As the overload that takes the pinned templates, but under the caller's <paramref name="validation"/> policy
    /// (<see cref="ValidationFor"/>) and spending the caller's <paramref name="commandBudget"/>, which other validation of
    /// the same command may already have spent: so a command checked in more than one pass stays within one
    /// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="StoredTemplateUnparseableException">
    /// The stored text of a template looked up does not parse: a server fault, never a finding.
    /// </exception>
    internal async Task<TemplateCheck> CheckAsync(
        TemplatePins pins,
        string systemId,
        IReadOnlyList<VersionPlan> plans,
        Func<int, string>? label,
        TemplateValidationOptions validation,
        TemplateValidationWorkBudget commandBudget,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pins);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(commandBudget);

        // Each distinct template id the command names is looked up once, known or not (the pins keep an unknown one too):
        // the catalog caches only known templates, so an unknown one named again would be read from the store again.
        List<string> reported = [];
        int characters = 0;

        // Each template's parser warnings are indexed once per check, keyed by the catalog entry validated against, when
        // a COMPOSITION of it first has findings: their text can reach the parser's diagnostic limit, and the warnings
        // are the same for every COMPOSITION of the entry.
        Dictionary<CatalogTemplate, Dictionary<(string Code, string Text), OperationalTemplateIssue>> parserWarnings =
            new(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < plans.Count; i++)
        {
            if (ToCheck(plans[i], systemId) is not { } composition)
            {
                continue;
            }

            string? templateId = composition.ArchetypeDetails?.TemplateId?.Value;
            IReadOnlyList<string> findings;
            bool workLimit = false;
            if (string.IsNullOrWhiteSpace(templateId))
            {
                findings = [$"{TemplateIdPath}: The composition names no template."];
            }
            else
            {
                (bool withinLimit, CatalogTemplate? template) = await pins.GetAsync(templateId, cancellationToken);
                if (!withinLimit)
                {
                    reported.Add(TemplatesLimit);
                    return Result(reported, pins);
                }

                if (template is null)
                {
                    findings = [$"{TemplateIdPath}: The composition's template is not known."];
                }
                else
                {
                    (findings, workLimit) = Validate(composition, template, parserWarnings, validation, commandBudget, cancellationToken);
                }
            }

            foreach (string finding in findings)
            {
                string text = label is null ? finding : $"{label(i)}: {finding}";
                if (reported.Count == _maxFindingsPerCommand || text.Length > _maxFindingCharactersPerCommand - characters)
                {
                    reported.Add(FindingsLimit);
                    return Result(reported, pins);
                }

                reported.Add(text);
                characters += text.Length;
            }

            if (workLimit)
            {
                return Result(reported, pins);
            }
        }

        return Result(reported, pins);
    }

    private static TemplateCheck Result(List<string> findings, TemplatePins pins) => new(findings, pins.Revisions);

    // The plan's COMPOSITION, with the uid the commit assigns, or null when it has none to check. It is the plan's own
    // copy, which the committer gives this same uid; so a template constraint on COMPOSITION.uid judges the stored uid.
    // A plan whose preceding version no version can follow has no uid and never commits: it is not checked, and the
    // committer answers it from the store.
    private static Composition? ToCheck(VersionPlan plan, string systemId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Data is not Composition composition || plan.VersionUid(systemId) is not { } uid)
        {
            return null;
        }

        composition.Uid = uid;
        return composition;
    }

    // The findings of the COMPOSITION against its template, and whether its validation was denied a work charge. The
    // template's parser warnings are indexed into parserWarnings, the check's, unless already there.
    private static (IReadOnlyList<string> Findings, bool WorkLimit) Validate(
        Composition composition,
        CatalogTemplate template,
        Dictionary<CatalogTemplate, Dictionary<(string Code, string Text), OperationalTemplateIssue>> parserWarnings,
        TemplateValidationOptions validation,
        TemplateValidationWorkBudget commandBudget,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<TemplateValidationIssue> issues = TemplateValidator.Validate(
            commandBudget, composition, template.Template, validation, cancellationToken);
        if (issues.Count == 0)
        {
            return ([], false);
        }

        if (!parserWarnings.TryGetValue(template, out Dictionary<(string Code, string Text), OperationalTemplateIssue>? warnings))
        {
            warnings = ParserWarnings(template.Template);
            parserWarnings.Add(template, warnings);
        }

        return ([.. issues.Select(issue => Describe(issue, warnings))], issues.Any(IsTerminal));
    }

    // The validator reports each parser warning at "/" as "OPT {line}:{position}: {message}". Indexed by that text once
    // per check, so recognising a warning costs one lookup, not a scan of the template's warnings.
    private static Dictionary<(string Code, string Text), OperationalTemplateIssue> ParserWarnings(OperationalTemplate template)
    {
        Dictionary<(string Code, string Text), OperationalTemplateIssue> byText = new(template.Issues.Count);
        foreach (OperationalTemplateIssue warning in template.Issues)
        {
            // Two warnings with the same text have the same code and position, so they render the same.
            byText.TryAdd((warning.Code, ValidatorText(warning)), warning);
        }

        return byText;
    }

    // A limit finding is recognised by the validator's typed LimitReason, never by its code or message text.
    internal static string Describe(TemplateValidationIssue issue, Dictionary<(string Code, string Text), OperationalTemplateIssue> warnings)
    {
        switch (issue.LimitReason)
        {
            case TemplateValidationLimitReason.WorkBudgetExceeded:
                // Core can exhaust while walking declarations, before a raw OPT attribute name in the path is validated.
                return $"/: The composition exceeds the server's template validation work limit. ({issue.Code})";
            case TemplateValidationLimitReason.DiagnosticBudgetExceeded:
                return $"/: The findings exceed the diagnostic text limit; the remaining findings are not reported. ({issue.Code})";
        }

        // A parser warning is recognised by the validator's exact text, so only its numbers are reported; were the format
        // to change, the warning would still be reported by its code alone.
        if (issue.Path == "/" && warnings.TryGetValue((issue.Code, issue.Message), out OperationalTemplateIssue? warning))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"/: OPT line {warning.LineNumber}, position {warning.LinePosition}: {TemplateWarning(warning.Code)} ({warning.Code})");
        }

        string path = TemplateLevelCodes.Contains(issue.Code) ? "/" : PublicPath(issue.Path);
        return $"{path}: {Sentence(issue.Code)} ({issue.Code})";
    }

    // The validator's work-limit finding, which replaces every other finding of its COMPOSITION and ends the check.
    internal static bool IsTerminal(TemplateValidationIssue issue) =>
        issue.LimitReason == TemplateValidationLimitReason.WorkBudgetExceeded;

    private static string ValidatorText(OperationalTemplateIssue warning) => $"OPT {warning.LineNumber}:{warning.LinePosition}: {warning.Message}";

    private static string TemplateWarning(string code) => code switch
    {
        UnaddressableChildrenCode => "The template has a constraint outside any attribute, which is not applied.",
        OperationalTemplateIssue.UnappliedTemplateConstraintCode => "The template has a template-level constraint that is not applied to its definition.",
        _ => "The template has an issue that makes it unusable for validation.",
    };

    /// <summary>The fixed message of a validator issue with <paramref name="code"/>; never text from the OPT or the composition.</summary>
    private static string Sentence(string code) => code switch
    {
        "archetype-details" => "The archetype details are missing or incomplete.",
        "archetype-id" => "The archetype details do not identify the expected archetype.",
        "cardinality" => "The collection does not satisfy the OPT cardinality.",
        "code-phrase" => "The terminology or code is not permitted.",
        "cycle" => "The constrained graph contains a cycle.",
        "depth-limit" => "The constrained graph exceeds the maximum validation depth.",
        "existence" => "The presence of the attribute does not satisfy the OPT existence.",
        "internal-reference" => "The template has an internal reference that cannot be resolved.",
        "node-id" => "The node id does not match the OPT constraint.",
        "null-member" => "A collection member must not be null.",
        "occurrences" => "The members do not satisfy the OPT occurrence bounds.",
        "ordinal" => "The ordinal value and symbol are not permitted together.",
        "primitive" => "The value does not satisfy the OPT primitive constraint.",
        "quantity" => "The quantity units, magnitude or precision are not permitted together.",
        "rm-type" => "The RM type is not one the OPT permits.",
        "slot" => "The archetype is not permitted in this slot.",
        "temporal" => "The value is not valid ISO 8601 text or does not satisfy the OPT date and time constraint.",
        "template-id" => "The template id does not match the OPT.",
        "unknown-attribute" => "The OPT constrains an attribute the RM type does not have.",
        "unsupported-constraint" => "The OPT uses a constraint this server cannot validate.",
        UnaddressableChildrenCode or OperationalTemplateIssue.UnappliedTemplateConstraintCode => TemplateWarning(code),
        _ => "The composition does not satisfy the template.",
    };

    /// <summary>
    /// Renders <paramref name="path"/> from RM vocabulary alone: its leading run of attribute names that are attributes of
    /// some registered RM type, with the list positions (<c>[n]</c>) between them. Every other predicate is dropped, and so
    /// is a position right after one (Core numbers the members sharing a node id, so that position is relative to the
    /// dropped id). The run stops at the first attribute name outside the vocabulary, or text that is no path segment.
    /// Returns <c>/</c> when nothing remains.
    /// </summary>
    private static string PublicPath(string path)
    {
        StringBuilder rendered = new();
        bool afterPredicate = false;
        for (Match segment = PathSegment().Match(path); segment.Success; segment = segment.NextMatch())
        {
            if (segment.Groups["name"] is { Success: true } name)
            {
                if (!RmAttributeNames.Contains(name.Value))
                {
                    break;
                }

                rendered.Append('/').Append(name.Value);
            }
            else if (segment.Groups["position"] is { Success: true } position && !afterPredicate)
            {
                rendered.Append('[').Append(position.Value).Append(']');
            }

            afterPredicate = segment.Groups["predicate"].Success;
        }

        return rendered.Length == 0 ? "/" : rendered.ToString();
    }

    // \G keeps the segments contiguous from the start: matching stops at the first text that is not one.
    [GeneratedRegex(@"\G(?:/(?<name>[^/\[\]]+)|\[(?<position>[0-9]+)\]|(?<predicate>\[[^\[\]]*\]))", RegexOptions.CultureInvariant)]
    private static partial Regex PathSegment();
}
