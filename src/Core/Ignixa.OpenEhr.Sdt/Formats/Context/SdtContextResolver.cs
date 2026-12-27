// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// Resolves a staged document's context after every field has bound (design section 5). For each slot of each staged
/// object the precedence is: an explicit field, then targeted context (<c>ctx/action_time</c>), general context
/// (<c>ctx/time</c>), a value the template fixes uniquely, a stated default, a value derived from the document, and last
/// the operation's single clock snapshot. Parties, codes and lists default as units. A shadowed context value is reported
/// <c>context-overridden</c> and a family without any target <c>context-unused</c>, each once per code and target class.
/// An event context is created for explicit context fields, a context-specific default, a template that requires it or an
/// event category, never for a persistent composition just because a clock or a default setting exists. A canonical
/// fragment is complete: it takes no default. Required values that nothing supplies are refused. Call-local.
/// </summary>
internal sealed class SdtContextResolver
{
    private const string Context = "context";
    private const string EventCategory = "433";
    private const string Origin = "origin";
    private const string Time = "time";
    private const string CurrentState = "current_state";
    private const string IsmTransition = "ism_transition";
    private const string Setting = "setting";

    private static readonly string[] ParticipationFamilies = ["participation_name", "participation_function", "participation_mode", "participation_id", "participation_identifiers"];
    private static readonly string[] ContextSpecificFamilies = [Setting, "end_time", "location", "health_care_facility"];

    private readonly SdtStagedDocument _document;
    private readonly SdtLedger _ledger;
    private readonly SdtContextFields _fields;
    private readonly SdtValueScope _scope;
    private readonly SdtContextValues _values;
    private readonly string? _contextLanguage;
    private readonly string _language;
    private readonly bool _inDefaultLanguage;
    private readonly List<SdtContextTarget> _targets = [];
    private readonly Dictionary<SdtStagedObject, List<SdtContextDefault>> _nested = new(ReferenceEqualityComparer.Instance);
    private readonly List<SdtIssue> _warnings = [];
    private readonly HashSet<(string Code, string TargetClass)> _warned = [];
    private string? _clock;

    private SdtContextResolver(SdtStagedDocument document, SdtLedger ledger)
    {
        _document = document;
        _ledger = ledger;
        _fields = new SdtContextFields(document.Context, ledger);
        var terminology = new SdtTerminologyIndex(ledger);
        var bootstrap = new SdtValueScope(ledger) { Terminology = terminology };
        _contextLanguage = _fields.Identifier("language", bootstrap);
        _language = ExplicitLanguage(bootstrap) ?? _contextLanguage ?? throw Missing("/language");
        var references = new SdtReferenceDefaults(
            _fields.Text("id_namespace", bootstrap), _fields.Text("id_scheme", bootstrap), _fields.Ordinal("id_namespace"), _fields.Ordinal("id_scheme"));
        // Whether a reference takes id_namespace or id_scheme is known only once every reference is read, explicit ones too:
        // they are reported by SdtContextPlan.UnusedReferenceWarnings, not with the families resolution leaves unused.
        _fields.Use("language", "id_namespace", "id_scheme", "composer_self");
        _scope = new SdtValueScope(ledger, _language) { References = references, Terminology = terminology };
        // An unlocalized label stands for the template's default language: compared once here, not per listed item.
        ledger.ChargeKey(_language);
        _inDefaultLanguage = _language == document.Template.DefaultLanguage;
        _values = SdtContextValues.Read(_fields, _scope, SettingNode(), _inDefaultLanguage);
        foreach (SdtIssue warning in _scope.Warnings)
        {
            Warn(warning.Code, warning.Message, "ctx:" + warning.FieldOrdinal?.ToString(CultureInfo.InvariantCulture), warning.Path, warning.FieldOrdinal);
        }
    }

    /// <summary>Resolves the context of <paramref name="document"/>, charging <paramref name="ledger"/>; refusals are thrown.</summary>
    public static SdtContextPlan Resolve(SdtStagedDocument document, SdtLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ledger);
        return new SdtContextResolver(document, ledger).Run();
    }

    private SdtContextPlan Run()
    {
        ValidateCurrentState();
        Visit(_document.Root, SdtIssueCodes.RootPath);
        foreach ((string _, int ordinal) in _fields.Unused())
        {
            _ledger.ChargeWork(1);
            Record(new SdtIssue(SdtIssueCodes.RootPath, SdtIssueCodes.ContextUnused, SdtIssueCodes.ContextUnusedMessage, SdtIssueSeverity.Warning, FieldOrdinal: ordinal));
        }

        ImmutableArray<SdtContextDefault> created = _values.Links is { } links
            ? [new SdtContextDefault(["links"], SdtContextSource.Context, links, Attribute("LOCATABLE", "links"))]
            : [];
        return new SdtContextPlan(_language, _values.ComposerSelf, _scope.References, _scope.Terminology, [.. _targets], created, [.. _warnings]);
    }

    private void Visit(SdtStagedObject staged, string path)
    {
        _ledger.ChargeWork(1);
        List<SdtContextDefault> defaults = _nested.Remove(staged, out List<SdtContextDefault>? nested) ? nested : [];
        if (staged.Role == SdtStagedObjectRole.Root)
        {
            Composition(staged, defaults);
        }
        else if (staged.Role == SdtStagedObjectRole.Occurrence && staged.Step?.Attribute == Context && Conforms(staged, "EVENT_CONTEXT"))
        {
            EventContext(staged, path, [], defaults);
        }

        if (staged.Role != SdtStagedObjectRole.Value)
        {
            if (Conforms(staged, "ENTRY"))
            {
                Entry(staged, path, defaults);
            }
            else if (Conforms(staged, "ACTIVITY"))
            {
                Activity(staged, path, defaults);
            }

            if (Conforms(staged, "LOCATABLE"))
            {
                Offer(defaults, Explicit(staged, "links"), "LOCATABLE.links", path, ["links"], new Choice(["link"], _values.Links, SdtContextSource.Context, Attribute("LOCATABLE", "links")));
            }
        }

        if (defaults.Count > 0)
        {
            _targets.Add(new SdtContextTarget(staged, path, [.. defaults]));
        }

        foreach (SdtStagedObject child in staged.Children)
        {
            Visit(child, ChildPath(path, child));
        }
    }

    private void Composition(SdtStagedObject root, List<SdtContextDefault> defaults)
    {
        string? category = Category(root, defaults);
        Offer(defaults, Explicit(root, "language"), "COMPOSITION.language", SdtIssueCodes.RootPath, ["language"], new Choice(["language"], Phrase("ISO_639-1", _contextLanguage), SdtContextSource.Context));
        if (!Offer(defaults, Explicit(root, "territory"), "COMPOSITION.territory", SdtIssueCodes.RootPath, ["territory"], new Choice(["territory"], Phrase("ISO_3166-1", _values.Territory), SdtContextSource.Context)))
        {
            throw Missing("/territory");
        }

        if (!Offer(defaults, Explicit(root, "composer"), "COMPOSITION.composer", SdtIssueCodes.RootPath, ["composer"], new Choice(["composer_name", "composer_id"], _values.Composer, SdtContextSource.Context)))
        {
            throw Missing("/composer");
        }

        if (Child(root, Context) is null && CreatesContext(category))
        {
            EventContext(null, SdtIssueCodes.RootPath, [Context], defaults);
        }
    }

    /// <summary>The category: explicit (decoded for its code), else the template's only code with its label (<c>unresolved-term</c> without one), else missing.</summary>
    private string? Category(SdtStagedObject root, List<SdtContextDefault> defaults)
    {
        WebTemplateNode? node = Node(_document.Template.Tree, "category");
        if (Child(root, "category") is { } staged)
        {
            SdtValueSlot slot = SdtValueSlot.Of(Attribute("COMPOSITION", "category"), "DV_CODED_TEXT")! with { Node = node };
            return ((DvCodedText)SdtValueCodec.Read(SdtValueInput.FromStaged(staged, "/category", 1, _ledger), slot, _scope)).DefiningCode?.CodeString;
        }

        DvCodedText fixedCategory = SdtContextTerms.Fixed(node, "composition category", _scope, _inDefaultLanguage, out bool unresolved, out bool assumed)
            ?? throw (unresolved ? Unresolved("/category") : Missing("/category"));
        defaults.Add(new SdtContextDefault(["category"], SdtContextSource.Template, fixedCategory));
        if (assumed)
        {
            WarnAssumed("COMPOSITION.category", "/category", null);
        }

        return fixedCategory.DefiningCode!.CodeString;
    }

    /// <summary>Whether a composition without an explicit context gets one (see the type's summary).</summary>
    private bool CreatesContext(string? category) =>
        Node(_document.Template.Tree, Context) is { } node
        && (node.Min >= 1 || category == EventCategory || ContextSpecificFamilies.Any(_fields.Has));

    /// <summary>The event context's slots, on a staged context or, through <paramref name="prefix"/>, on the composition at <paramref name="path"/>.</summary>
    private void EventContext(SdtStagedObject? staged, string path, ImmutableArray<string> prefix, List<SdtContextDefault> defaults)
    {
        _fields.Use([.. ContextSpecificFamilies, .. ParticipationFamilies]);
        Offer(
            defaults, Explicit(staged, "start_time"), "EVENT_CONTEXT.start_time", path, prefix.Add("start_time"),
            new Choice(["time"], DateTime(_values.Time), SdtContextSource.Context),
            new Choice(null, null, SdtContextSource.Clock));
        bool settingExplicit = Explicit(staged, Setting);
        string settingPath = Join(path, prefix.Add(Setting));
        Offer(
            defaults, settingExplicit, "EVENT_CONTEXT.setting", path, prefix.Add(Setting),
            new Choice([Setting], _values.Setting, SdtContextSource.Context),
            new Choice(null, settingExplicit || _values.Setting is not null ? null : FixedSetting(settingPath), SdtContextSource.Template),
            new Choice(null, SdtContextTerms.Coded(SdtTerms.OpenEhr, SdtContextTerms.OtherCare.Code, SdtContextTerms.OtherCare.Display), SdtContextSource.Default));
        if (!settingExplicit && _values.SettingAssumesTerminology)
        {
            WarnAssumed("EVENT_CONTEXT.setting", settingPath, _fields.Ordinal(Setting));
        }

        Offer(defaults, Explicit(staged, "end_time"), "EVENT_CONTEXT.end_time", path, prefix.Add("end_time"), new Choice(["end_time"], DateTime(_values.EndTime), SdtContextSource.Context));
        Offer(defaults, Explicit(staged, "location"), "EVENT_CONTEXT.location", path, prefix.Add("location"), new Choice(["location"], _values.Location, SdtContextSource.Context));
        Offer(
            defaults, Explicit(staged, "health_care_facility"), "EVENT_CONTEXT.health_care_facility", path, prefix.Add("health_care_facility"),
            new Choice(["health_care_facility"], _values.Facility, SdtContextSource.Context));
        Offer(
            defaults, Explicit(staged, "participations"), "EVENT_CONTEXT.participations", path, prefix.Add("participations"),
            new Choice(ParticipationFamilies, _values.Participations, SdtContextSource.Context, Attribute("EVENT_CONTEXT", "participations")));
    }

    /// <summary>The setting the template fixes uniquely, applied as the default: reported when its terminology is assumed.</summary>
    private DvCodedText? FixedSetting(string slotPath)
    {
        DvCodedText? setting = SdtContextTerms.Fixed(SettingNode(), SdtContextTerms.SettingGroup, _scope, _inDefaultLanguage, out bool unresolved, out bool assumed)
            ?? (unresolved ? throw Unresolved(slotPath) : null);
        if (assumed)
        {
            WarnAssumed("EVENT_CONTEXT.setting", slotPath, null);
        }

        return setting;
    }

    private void Entry(SdtStagedObject entry, string path, List<SdtContextDefault> defaults)
    {
        _fields.Use(["provider_name", "provider_id", "work_flow_id", .. ParticipationFamilies]);
        Offer(
            defaults, Explicit(entry, "language"), "ENTRY.language", path, ["language"],
            new Choice(["language"], Phrase("ISO_639-1", _contextLanguage), SdtContextSource.Context),
            new Choice(null, Phrase("ISO_639-1", _language), SdtContextSource.Derived));
        Offer(defaults, Explicit(entry, "encoding"), "ENTRY.encoding", path, ["encoding"], new Choice(null, Phrase("IANA_character-sets", "UTF-8"), SdtContextSource.Default));
        Offer(defaults, Explicit(entry, "subject"), "ENTRY.subject", path, ["subject"], new Choice(null, new PartySelf(), SdtContextSource.Default));
        Offer(defaults, Explicit(entry, "provider"), "ENTRY.provider", path, ["provider"], new Choice(["provider_name", "provider_id"], _values.Provider, SdtContextSource.Context));
        Offer(
            defaults, Explicit(entry, "other_participations"), "ENTRY.other_participations", path, ["other_participations"],
            new Choice(ParticipationFamilies, _values.Participations, SdtContextSource.Context, Attribute("ENTRY", "other_participations")));
        Offer(defaults, Explicit(entry, "workflow_id"), "ENTRY.workflow_id", path, ["workflow_id"], new Choice(["work_flow_id"], _values.WorkflowId, SdtContextSource.Context));
        if (Conforms(entry, "ACTION"))
        {
            Action(entry, path, defaults);
        }
        else if (Conforms(entry, "INSTRUCTION"))
        {
            _fields.Use("instruction_narrative");
            if (!Offer(defaults, Explicit(entry, "narrative"), "INSTRUCTION.narrative", path, ["narrative"], new Choice(["instruction_narrative"], _values.Narrative, SdtContextSource.Context)))
            {
                throw Missing(Join(path, ["narrative"]));
            }
        }
        else if (Conforms(entry, "OBSERVATION"))
        {
            History(entry, path, defaults);
        }
    }

    /// <summary>The action's time and its transition's current state: context by code or display, else the template's only state; never a default state.</summary>
    private void Action(SdtStagedObject action, string path, List<SdtContextDefault> defaults)
    {
        _fields.Use("action_time", "time", "action_ism_transition_current_state");
        Offer(
            defaults, Explicit(action, Time), "ACTION.time", path, [Time],
            new Choice(["action_time"], DateTime(_values.ActionTime), SdtContextSource.Context),
            new Choice(["time"], DateTime(_values.Time), SdtContextSource.Context),
            new Choice(null, null, SdtContextSource.Clock));

        SdtStagedObject? transition = Child(action, IsmTransition);
        bool hasState = IsRaw(action) || (transition is not null && Explicit(transition, CurrentState));
        string transitionPath = Join(path, [IsmTransition]);
        WebTemplateNode? node = Node(Node(action.Node, IsmTransition), CurrentState);
        bool assumed = false;
        DvCodedText? state = hasState || _values.CurrentState is not { } text
            ? null
            : SdtContextTerms.Resolve(text, node, SdtContextTerms.StateGroup, null, _scope, _inDefaultLanguage, out assumed)
                ?? throw SdtContextValues.Unresolved(_fields.Ordinal("action_ism_transition_current_state"));
        if (assumed)
        {
            WarnAssumed("ISM_TRANSITION.current_state", Join(transitionPath, [CurrentState]), _fields.Ordinal("action_ism_transition_current_state"));
        }

        List<SdtContextDefault> target = transition is null ? defaults : Nested(transition);
        if (!Offer(
            target, hasState, "ISM_TRANSITION.current_state", transition is null ? path : transitionPath, transition is null ? [IsmTransition, CurrentState] : [CurrentState],
            new Choice(["action_ism_transition_current_state"], state, SdtContextSource.Context),
            new Choice(null, hasState || state is not null ? null : FixedState(node, transitionPath), SdtContextSource.Template)))
        {
            throw Missing(Join(transitionPath, [CurrentState]));
        }
    }

    /// <summary>The state the template fixes uniquely, applied as the default: reported when its terminology is assumed.</summary>
    private DvCodedText? FixedState(WebTemplateNode? node, string transitionPath)
    {
        string slotPath = Join(transitionPath, [CurrentState]);
        DvCodedText? state = SdtContextTerms.Fixed(node, SdtContextTerms.StateGroup, _scope, _inDefaultLanguage, out bool unresolved, out bool assumed)
            ?? (unresolved ? throw Unresolved(slotPath) : null);
        if (assumed)
        {
            WarnAssumed("ISM_TRANSITION.current_state", slotPath, null);
        }

        return state;
    }

    /// <summary>
    /// Validates <c>ctx/action_ism_transition_current_state</c> before anything is applied, whether an action later takes
    /// it, shadows it or none exists: it must resolve against the state list of some action the template defines (each
    /// falling back to the caller's rows), or against the rows alone when the template defines no action; otherwise
    /// <c>unresolved-term</c> at the field. Each action still resolves it against its own list where it applies.
    /// </summary>
    private void ValidateCurrentState()
    {
        if (_values.CurrentState is not { } text)
        {
            return;
        }

        List<WebTemplateNode?> states = [];
        var pending = new Stack<WebTemplateNode>([_document.Template.Tree]);
        while (pending.TryPop(out WebTemplateNode? node))
        {
            _ledger.ChargeWork(1 + node.Children.Count);
            if (RmTypeRegistry.TryGet(node.RmType, out RmTypeInfo? info) && info.Conforms("ACTION"))
            {
                states.Add(Node(Node(node, IsmTransition), CurrentState));
            }

            foreach (WebTemplateNode child in node.Children)
            {
                pending.Push(child);
            }
        }

        if (states.Count == 0)
        {
            states.Add(null);
        }

        if (!states.Any(node => SdtContextTerms.Resolve(text, node, SdtContextTerms.StateGroup, null, _scope, _inDefaultLanguage, out _) is not null))
        {
            throw SdtContextValues.Unresolved(_fields.Ordinal("action_ism_transition_current_state"));
        }
    }

    /// <summary>The activity's timing from context and its action archetype id: the template's only value, else <c>/.*/</c> (Simplified Formats 5.12).</summary>
    private void Activity(SdtStagedObject activity, string path, List<SdtContextDefault> defaults)
    {
        _fields.Use("activity_timing");
        Offer(defaults, Explicit(activity, "timing"), "ACTIVITY.timing", path, ["timing"], new Choice(["activity_timing"], _values.ActivityTiming, SdtContextSource.Context));
        string? fixedId = Node(activity.Node, "action_archetype_id")?.Inputs.FirstOrDefault(input => input.Suffix is null)?.List is [var only] ? only.Value : null;
        Offer(
            defaults, Explicit(activity, "action_archetype_id"), "ACTIVITY.action_archetype_id", path, ["action_archetype_id"],
            new Choice(null, fixedId, SdtContextSource.Template),
            new Choice(null, "/.*/", SdtContextSource.Default));
    }

    /// <summary>
    /// The observation's histories: its data history, staged or hidden, and its state history when one is staged (a state
    /// history is optional, so none is created for a default). Each takes its origin and its events' times on its own,
    /// with the same precedence: an explicit origin, else <c>ctx/history_origin</c>, else <c>ctx/time</c>, else the
    /// earliest explicit time among its own events (incomparable times are refused), else the clock; then every event
    /// without an explicit time takes that origin plus its template's minimum offset. A raw observation takes nothing.
    /// </summary>
    private void History(SdtStagedObject observation, string path, List<SdtContextDefault> defaults)
    {
        _fields.Use("history_origin", "time");
        HistoryTimes(observation, StagedHistory(observation, "data"), "data", path, defaults);
        if (!IsRaw(observation) && StagedHistory(observation, "state") is { } state)
        {
            HistoryTimes(observation, state, "state", path, defaults);
        }
    }

    /// <summary>The origin and event times of <paramref name="observation"/>'s history through <paramref name="attribute"/>, staged or (<see langword="null"/>) hidden.</summary>
    private void HistoryTimes(SdtStagedObject observation, SdtStagedObject? history, string attribute, string path, List<SdtContextDefault> defaults)
    {
        string historyPath = history is null ? Join(path, [attribute]) : ChildPath(path, history);
        SdtStagedObject[] events = history is null ? [] : [.. history.Children.Where(child => child.Step?.Attribute == "events")];
        _ledger.ChargeWork(events.Length);
        string? origin;
        if (IsRaw(observation) || (history is not null && Explicit(history, Origin)))
        {
            Offer([], true, "HISTORY.origin", historyPath, [Origin], new Choice(["history_origin"], null, SdtContextSource.Context), new Choice(["time"], null, SdtContextSource.Context));
            origin = history is null || IsRaw(observation) ? null : ExplicitOrigin(history, historyPath);
        }
        else
        {
            origin = DerivedOrigin(history is null ? defaults : Nested(history), history is null ? path : historyPath, historyPath, history is null ? [attribute, Origin] : [Origin], events);
        }

        foreach (SdtStagedObject staged in events.Where(staged => origin is not null && !Explicit(staged, Time)))
        {
            string time = SdtHistoryTimes.EventTime(origin!, staged.Step?.Effective, _document.Template.Source, Join(ChildPath(historyPath, staged), [Time]), _ledger);
            Nested(staged).Add(new SdtContextDefault([Time], SdtContextSource.Derived, new DvDateTime { Value = time }));
        }
    }

    private string DerivedOrigin(List<SdtContextDefault> target, string targetPath, string historyPath, ImmutableArray<string> slot, SdtStagedObject[] events)
    {
        string? earliest = null;
        if (_values.HistoryOrigin is null && _values.Time is null)
        {
            string[] times = [.. events.Where(staged => !IsRaw(staged)).Select(staged => ExplicitTime(staged, ChildPath(historyPath, staged))).OfType<string>()];
            int position = times.Length == 0 ? -1 : SdtHistoryTimes.Earliest(times, _ledger);
            earliest = times.Length == 0 ? null : position >= 0 ? times[position] : throw Missing(Join(historyPath, [Origin]));
        }

        Offer(
            target, false, "HISTORY.origin", targetPath, slot,
            new Choice(["history_origin"], DateTime(_values.HistoryOrigin), SdtContextSource.Context),
            new Choice(["time"], DateTime(_values.Time), SdtContextSource.Context),
            new Choice(null, DateTime(earliest), SdtContextSource.Derived),
            new Choice(null, null, SdtContextSource.Clock));
        if (target[^1].Source == SdtContextSource.Derived)
        {
            Warn(SdtIssueCodes.DefaultedTime, SdtIssueCodes.DefaultedTimeMessage, "HISTORY.origin", Join(historyPath, [Origin]), null);
        }

        return _values.HistoryOrigin ?? _values.Time ?? earliest ?? Clock();
    }

    /// <summary>
    /// Offers a slot its candidates in precedence order. An explicit slot takes none, and the first supplied context
    /// family among them is reported overridden; otherwise the first candidate with a value is the default (the clock
    /// read once on first need, with a <c>defaulted-time</c> warning). Returns false when the slot stays empty.
    /// </summary>
    private bool Offer(List<SdtContextDefault> defaults, bool isExplicit, string targetClass, string path, ImmutableArray<string> slot, params ReadOnlySpan<Choice> choices)
    {
        _ledger.ChargeWork(choices.Length);
        string slotPath = Join(path, slot);
        foreach (Choice choice in choices)
        {
            _fields.Use(choice.Families ?? []);
        }

        if (isExplicit)
        {
            foreach (Choice choice in choices)
            {
                if (choice.Families?.Select(_fields.Ordinal).Min() is { } ordinal)
                {
                    Warn(SdtIssueCodes.ContextOverridden, SdtIssueCodes.ContextOverriddenMessage, targetClass, slotPath, ordinal);
                    break;
                }
            }

            return true;
        }

        foreach (Choice choice in choices)
        {
            object? value = choice.Source == SdtContextSource.Clock ? DateTime(Clock()) : choice.Value;
            if (value is null)
            {
                continue;
            }

            defaults.Add(choice.Container is { } container
                ? new SdtContextDefault(slot, choice.Source, (IList)value, container)
                : new SdtContextDefault(slot, choice.Source, value));
            if (choice.Source == SdtContextSource.Clock)
            {
                Warn(SdtIssueCodes.DefaultedTime, SdtIssueCodes.DefaultedTimeMessage, targetClass, slotPath, null);
            }

            return true;
        }

        return false;
    }

    /// <summary>Reports <c>assumed-terminology</c> for an applied term taken as <c>local</c> from a template list without a terminology.</summary>
    private void WarnAssumed(string targetClass, string path, int? ordinal) =>
        Warn(SdtIssueCodes.AssumedTerminology, SdtIssueCodes.AssumedTerminologyMessage, targetClass, path, ordinal);

    private void Warn(string code, string message, string targetClass, string path, int? ordinal)
    {
        _ledger.ChargeWork(1);
        if (_warned.Add((code, targetClass)))
        {
            Record(new SdtIssue(path, code, message, SdtIssueSeverity.Warning, FieldOrdinal: ordinal));
        }
    }

    /// <summary>
    /// Keeps <paramref name="warning"/> within the issue budget: <see cref="SdtFormatOptions.MaxIssues"/> counts the slot
    /// reserved for the final <c>diagnostic-limit</c> refusal, so the plan holds at most one warning fewer and the next
    /// one refuses the operation. Warnings the materializer appends later share the same budget.
    /// </summary>
    private void Record(SdtIssue warning)
    {
        if (_warnings.Count >= _ledger.Options.MaxIssues - 1)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DiagnosticLimit, ordinal: null);
        }

        _warnings.Add(warning);
    }

    /// <summary>The operation's clock snapshot, read once on first need: UTC, invariant ISO 8601 with <c>Z</c>.</summary>
    private string Clock() =>
        _clock ??= _ledger.Options.Clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private string? ExplicitLanguage(SdtValueScope scope)
    {
        if (Child(_document.Root, "language") is not { } staged)
        {
            return null;
        }

        SdtValueSlot slot = SdtValueSlot.Of(Attribute("COMPOSITION", "language"), "CODE_PHRASE")! with { Node = staged.Node };
        return ((CodePhrase)SdtValueCodec.Read(SdtValueInput.FromStaged(staged, "/language", 1, _ledger), slot, scope)).CodeString;
    }

    private string ExplicitOrigin(SdtStagedObject history, string path)
    {
        SdtValueSlot slot = SdtValueSlot.Of(Attribute("HISTORY", Origin), "DV_DATE_TIME")!;
        List<SdtStagedField> fields = history.FieldsByAttribute(_ledger).GetValueOrDefault((Origin, null)) ?? [];
        return ((DvDateTime)SdtValueCodec.Read(SdtValueInput.FromAttribute(fields, Join(path, [Origin]), 1, _ledger), slot, _scope)).Value!;
    }

    private string? ExplicitTime(SdtStagedObject staged, string path)
    {
        if (Child(staged, Time) is not { } time)
        {
            return null;
        }

        SdtValueSlot slot = SdtValueSlot.Of(Attribute("EVENT", Time), "DV_DATE_TIME")! with { Node = time.Node };
        return ((DvDateTime)SdtValueCodec.Read(SdtValueInput.FromStaged(time, Join(path, [Time]), 1, _ledger), slot, _scope)).Value!;
    }

    private WebTemplateNode? SettingNode() => Node(Node(_document.Template.Tree, Context), Setting);

    private List<SdtContextDefault> Nested(SdtStagedObject staged) =>
        _nested.TryGetValue(staged, out List<SdtContextDefault>? defaults) ? defaults : _nested[staged] = [];

    /// <summary>True when <paramref name="staged"/> is a canonical fragment (complete) or assigns <paramref name="attribute"/>.</summary>
    private bool Explicit(SdtStagedObject? staged, string attribute)
    {
        if (staged is null)
        {
            return false;
        }

        _ledger.ChargeWork(1 + staged.Fields.Length + staged.Children.Length);
        return IsRaw(staged)
            || staged.Children.Any(child => child.Step?.Attribute == attribute)
            || staged.Fields.Any(field => field.Address.Attribute == attribute);
    }

    private static bool IsRaw(SdtStagedObject staged) => staged.Fields.Any(field => field.Address is { IsRaw: true, Prefix.Length: 0 });

    private static SdtStagedObject? Child(SdtStagedObject staged, string attribute) => staged.Children.FirstOrDefault(child => child.Step?.Attribute == attribute);

    private static SdtStagedObject? StagedHistory(SdtStagedObject observation, string attribute) =>
        observation.Children.FirstOrDefault(child => child.Step?.Attribute == attribute && Conforms(child, "HISTORY"));

    /// <summary>The child node of <paramref name="node"/> that its route reaches through <paramref name="attribute"/>.</summary>
    private static WebTemplateNode? Node(WebTemplateNode? node, string attribute) =>
        node?.Children.FirstOrDefault(child => child.Route is [.., { Attribute: var last }] && last == attribute);

    private static bool Conforms(SdtStagedObject staged, string rmType) => RmTypeRegistry.TryGet(staged.RmType, out RmTypeInfo? info) && info.Conforms(rmType);

    private static RmAttributeInfo Attribute(string owner, string attribute) => RmTypeRegistry.Get(owner).FindAttribute(attribute)!;

    private static CodePhrase? Phrase(string terminology, string? code) =>
        code is null ? null : new CodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static DvDateTime? DateTime(string? value) => value is null ? null : new DvDateTime { Value = value };

    private static string ChildPath(string path, SdtStagedObject child)
    {
        var builder = new StringBuilder(path == SdtIssueCodes.RootPath ? string.Empty : path);
        SdtRmPath.Append(builder, child.Step?.Attribute ?? "value", child.Role == SdtStagedObjectRole.Value ? null : child.Index);
        return builder.ToString();
    }

    private static string Join(string path, ImmutableArray<string> slot) =>
        (path == SdtIssueCodes.RootPath ? string.Empty : path) + "/" + string.Join('/', slot);

    private static SdtRefusalException Missing(string path) =>
        SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal: null, path);

    private static SdtRefusalException Unresolved(string path) =>
        SdtRefusals.Refuse(SdtIssueCodes.UnresolvedTerm, SdtIssueCodes.UnresolvedTermMessage, ordinal: null, path);

    /// <summary>One candidate of a slot: the context families it stands for (none for a template, stated or derived value), its value and source.</summary>
    private readonly record struct Choice(string[]? Families, object? Value, SdtContextSource Source, RmAttributeInfo? Container = null);
}
