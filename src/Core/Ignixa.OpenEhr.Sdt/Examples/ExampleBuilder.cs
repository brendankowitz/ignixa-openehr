// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Walks a web template from its root and plans the fields of its required example: the context (language, territory,
/// composer and time), then every occurrence <see cref="ExampleOccurrence"/> requires, in template order, each with the
/// fields <see cref="ExampleValues"/> chooses. An element takes its first feasible value choice; a child chosen only to
/// fill a requirement that turns out to have no example is replaced by the next candidate. The keys are built as parsed
/// key expressions; nothing is spelled. Call-local; the ledger is the call's.
/// </summary>
internal sealed class ExampleBuilder
{
    private const string EventCategory = "433";

    private readonly WebTemplate _template;
    private readonly SdtLedger _ledger;
    private readonly CancellationToken _cancellationToken;
    private readonly FlatSegment _root;
    private readonly List<ExampleField> _fields = [];
    private readonly ExampleTerms _terms;
    private readonly ExampleValues _values;
    private readonly string _language;
    private readonly string _territory;
    private readonly DateTime _now;
    private readonly WebTemplateNode? _categoryNode;

    // The field marks of the observations and actions planned so far: their history and action times come from ctx/time.
    // Each is appended at the fields planned when its occurrence starts, and a rollback removes those at or past its mark
    // with the fields, so the marks never decrease.
    private readonly List<int> _timeOwners = [];

    private IReadOnlyList<ExampleLeaf> _category = [];
    private string? _categoryCode;
    private bool _hasContext;

    public ExampleBuilder(WebTemplate template, SdtLedger ledger, CancellationToken cancellationToken)
    {
        _template = template;
        _ledger = ledger;
        _cancellationToken = cancellationToken;
        _root = ExamplePath.SegmentOf(template.Tree.Id, null);
        _now = ledger.Options.Clock.GetUtcNow().UtcDateTime;
        _language = ListedCode(ledger, Attribute(template.Tree, "language")) ?? template.DefaultLanguage;
        _territory = ListedCode(ledger, Attribute(template.Tree, "territory")) ?? "US";
        _categoryNode = Attribute(template.Tree, "category");
        _terms = new ExampleTerms(ledger, _language, template.DefaultLanguage);
        _values = new ExampleValues(ledger, _terms, _now);
    }

    /// <summary>Time owners probed or removed by all rollbacks so far; read only by tests, which pin the rollback's cost.</summary>
    internal long RollbackOwnersExamined { get; private set; }

    /// <summary>Plans every field of the example; refuses (<see cref="SdtRefusalException"/>) when a requirement has no example.</summary>
    public IReadOnlyList<ExampleField> Build()
    {
        Context("language", _language);
        Context("territory", _territory);
        Context("composer_name", ExampleValues.SyntheticComposer);
        if (_categoryNode is not null)
        {
            _category = _values.Choose(_categoryNode, ExampleTerms.GroupOf("COMPOSITION", "category"));
            _categoryCode = _category.FirstOrDefault(leaf => leaf.Suffix == "code")?.Value.Text;
        }

        Occurrence(_template.Tree, null, _template.Source!.Definition);

        // An unlisted setting is not a field of the composition (see ExampleRules.Disposition): it is chosen as category and
        // states are, from the caller's rows, and given to reading as ctx/setting, which resolves it through the same rows.
        if (_hasContext && !Listed(SettingNode()))
        {
            Context("setting", _terms.Unlisted(Formats.Context.SdtContextTerms.SettingGroup).Code);
        }

        // Every time of the example is the one frozen instant: given only where some slot takes it, so it is never unused.
        if (_hasContext || _timeOwners.Count > 0)
        {
            Context("time", _now.ToString("O", CultureInfo.InvariantCulture));
        }

        return _fields;
    }

    private static bool Listed(WebTemplateNode? node) => node?.Inputs.Any(input => input.Suffix == "code" && input.List.Count > 0) == true;

    private WebTemplateNode? SettingNode() => Attribute(_template.Tree, "context") is { } context ? Attribute(context, "setting") : null;

    private static WebTemplateNode? Attribute(WebTemplateNode node, string attribute) =>
        node.Children.FirstOrDefault(child => child.Route is [{ Attribute: var name }] && name == attribute);

    /// <summary>The default or first code a node's code list holds, or <see langword="null"/> when it lists none.</summary>
    private static string? ListedCode(SdtLedger ledger, WebTemplateNode? node) =>
        node?.Inputs.FirstOrDefault(input => input.Suffix == "code" && input.List.Count > 0) is { } input
            ? input.DefaultValue is { Kind: WebTemplateScalarKind.Text } preset && ExampleTerms.Listed(ledger, input, preset.TextValue) is not null ? preset.TextValue : input.List[0].Value
            : null;

    private static bool IsRefusalOfExample(SdtRefusalException refusal) => refusal.Issue.Kind != SdtIssueKind.Limit;

    /// <summary>Plans one structural occurrence and writes its children, replacing a filler child that has no example.</summary>
    private void Occurrence(WebTemplateNode node, ExamplePath? path, CObject? site)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if ((path?.Depth ?? 0) + 1 > _ledger.Options.MaxDepth)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal: null);
        }

        bool isRoot = ReferenceEquals(node, _template.Tree);
        RmTypeInfo? type = ExampleRules.Type(_ledger, node.RmType);
        var occurrence = new ExampleOccurrence(_ledger, node, type, site, isRoot ? RootMinimum : null);
        int mark = _fields.Count;
        if (ExampleRules.Conforms(type, "OBSERVATION") || ExampleRules.Conforms(type, "ACTION"))
        {
            _timeOwners.Add(mark);
        }

        while (true)
        {
            occurrence.Plan();
            int? failed = Children(node, path, occurrence);
            if (failed is not { } excluded)
            {
                break;
            }

            Truncate(mark);
            occurrence.Exclude(excluded);
        }

        if (isRoot)
        {
            // Reading creates the event context the plan holds (an event composition's, or a required one) even when no
            // field of it is written.
            _hasContext = Enumerable.Range(0, node.Children.Count).Any(index => node.Children[index].Route is [{ Attribute: "context" }] && occurrence.Count(index) > 0);
        }
        else if (_fields.Count == mark && path is not null)
        {
            Name(node, type, path);
        }
    }

    /// <summary>
    /// Keeps an occurrence that requires none of its children: an empty locatable has no field to be read from, so it is
    /// given its own derived name explicitly (the name its node already implies, never another).
    /// </summary>
    private void Name(WebTemplateNode node, RmTypeInfo? type, ExamplePath path)
    {
        if (!ExampleRules.Conforms(type, "LOCATABLE"))
        {
            return;
        }

        string name = node.LocalizedName ?? node.Name ?? throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsupportedBranch);
        _ledger.ChargeText(name.Length);
        ImmutableArray<FlatSegment> segments = ExamplePath.Segments(path).Add(new FlatSegment("name", isRmAttribute: true, index: null, new SdtSpan(0, 5), indexSpan: null));
        if (node.NameCode is { } code)
        {
            // A coded name is its code and terminology too, charged as its text is before any of them is queued.
            _ledger.ChargeText((long)code.Length + SdtTerms.Local.Length);
            _fields.Add(Field(segments, "code", SdtValueToken.String(code)));
            _fields.Add(Field(segments, "value", SdtValueToken.String(name)));
            _fields.Add(Field(segments, "terminology", SdtValueToken.String(SdtTerms.Local)));
        }
        else
        {
            _fields.Add(Field(segments, null, SdtValueToken.String(name)));
        }
    }

    /// <summary>
    /// Rolls the plan back to <paramref name="mark"/>: the fields planned since, and the time owners at or past it. The
    /// owners' marks are ordered, so the first to remove is found by halving them, not by scanning every owner planned
    /// before the failure (a failed filler or choice would otherwise pay for all of them, uncharged).
    /// </summary>
    private void Truncate(int mark)
    {
        _fields.RemoveRange(mark, _fields.Count - mark);
        int low = 0;
        int high = _timeOwners.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            RollbackOwnersExamined++;
            if (_timeOwners[middle] < mark)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        RollbackOwnersExamined += _timeOwners.Count - low;
        _timeOwners.RemoveRange(low, _timeOwners.Count - low);
    }

    /// <summary>The composition's event context occurs for an event composition, which reading creates it for anyway.</summary>
    private long RootMinimum(WebTemplateNode child) =>
        child.Route is [{ Attribute: "context" }] && _categoryCode == EventCategory ? 1 : 0;

    /// <summary>Writes the planned children in template order; returns the index of a filler child that has no example, else null.</summary>
    private int? Children(WebTemplateNode node, ExamplePath? path, ExampleOccurrence occurrence)
    {
        for (int index = 0; index < node.Children.Count; index++)
        {
            long count = occurrence.Count(index);
            if (count == 0 || !occurrence.IsEmitted(index))
            {
                continue;
            }

            WebTemplateNode child = node.Children[index];
            ChargeNodes(count);
            try
            {
                for (int position = 0; position < count; position++)
                {
                    Emit(node, child, ExamplePath.Child(path, child.Id, child.Max == 1 ? null : position));
                }
            }
            catch (SdtRefusalException refusal) when (IsRefusalOfExample(refusal) && !occurrence.IsForced(index))
            {
                return index;
            }
        }

        return null;
    }

    private void Emit(WebTemplateNode parent, WebTemplateNode child, ExamplePath path)
    {
        if (ReferenceEquals(child, _categoryNode))
        {
            Leaves(path, _category);
        }
        else if (ExampleRules.IsChoiceElement(child))
        {
            Choice(child, path);
        }
        else if (ExampleRules.IsStructural(_ledger, child))
        {
            Occurrence(child, path, child.Route[Formats.Binding.SdtRmPath.ObjectStep(child)].Effective);
        }
        else
        {
            (string owner, string attribute) = ExampleRules.Owner(parent, child);
            Leaves(path, _values.Choose(child, ExampleTerms.GroupOf(owner, attribute)));
        }
    }

    /// <summary>An element's value: its first value choice that has an example.</summary>
    private void Choice(WebTemplateNode element, ExamplePath path)
    {
        SdtRefusalException? last = null;
        foreach (WebTemplateNode choice in element.Children)
        {
            _ledger.ChargeWork(1);
            if (choice.Max == 0)
            {
                continue;
            }

            int mark = _fields.Count;
            try
            {
                Emit(element, choice, ExamplePath.Child(path, choice.Id, choice.Max == 1 ? null : 0));
                return;
            }
            catch (SdtRefusalException refusal) when (IsRefusalOfExample(refusal))
            {
                Truncate(mark);
                last = refusal;
            }
        }

        throw last ?? ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsupportedBranch);
    }

    /// <summary>Charges <paramref name="count"/> occurrences before any of them is planned: a count past the node limit is refused unexpanded.</summary>
    private void ChargeNodes(long count)
    {
        if (count > _ledger.Options.MaxNodes - _ledger.Nodes)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.NodeLimit, ordinal: null);
        }

        for (long node = 0; node < count; node++)
        {
            _ledger.ChargeNode();
        }
    }

    private void Leaves(ExamplePath path, IReadOnlyList<ExampleLeaf> leaves)
    {
        ImmutableArray<FlatSegment> segments = ExamplePath.Segments(path);
        foreach (ExampleLeaf leaf in leaves)
        {
            _ledger.ChargeWork(1 + segments.Length);
            ImmutableArray<FlatSegment> keySegments = leaf.Child is { } child ? segments.Add(ExamplePath.SegmentOf(child, null)) : segments;
            _fields.Add(Field(keySegments, leaf.Suffix, leaf.Value));
        }
    }

    // The fields are AST keys built here, never parsed: each part is held to the width a reader admits (key-length-limit).
    private ExampleField Field(ImmutableArray<FlatSegment> segments, string? suffix, SdtValueToken value)
    {
        SdtIdentifiers.CheckKeyPart(_root.Name.Length);
        foreach (FlatSegment segment in segments)
        {
            SdtIdentifiers.CheckKeyPart(segment.Name.Length);
        }

        SdtIdentifiers.CheckKeyPart(suffix?.Length ?? 0);
        ImmutableArray<FlatSuffix> suffixes = suffix is null ? [] : [new FlatSuffix(suffix, null, new SdtSpan(0, suffix.Length), null)];
        return new ExampleField(new FlatCompositionKey(_root, segments, suffixes, new SdtSpan(0, 0)), value);
    }

    private void Context(string name, string value)
    {
        _ledger.ChargeText(value.Length);
        SdtIdentifiers.CheckKeyPart(name.Length);
        var field = new FlatSegment(name, isRmAttribute: false, index: null, new SdtSpan(0, name.Length), indexSpan: null);
        _fields.Add(new ExampleField(new FlatContextKey(field, [], new SdtSpan(0, 0)), SdtValueToken.String(value)));
    }
}
