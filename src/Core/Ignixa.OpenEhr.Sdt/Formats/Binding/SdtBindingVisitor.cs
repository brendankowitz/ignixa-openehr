// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// Binds one parsed key to the web template (design section 3): the root (the template id, or the root archetype's
/// term, one spelling per document), then each segment as a final child by exact id with its index discipline, an
/// allowlisted <c>_</c> attribute, or the start of a value's descriptor-owned sub-path, which must follow the closed
/// table of <see cref="SdtValueTails"/>; finally the suffixes. Under the
/// archetype-term root only, the read-only aliases apply: root <c>start_time</c>, <c>setting</c> and
/// <c>_participation:i</c> address the context, and <c>base2</c> addresses the second of two generated same-named
/// siblings. The visitor is stateless and folds an immutable <see cref="SdtBindingState"/> through the key.
/// </summary>
internal sealed class SdtBindingVisitor : IFlatKeyExpressionVisitor<SdtBindingState, SdtBindingState>
{
    private const string ContextStartTime = "start_time";
    private const string ContextSetting = "setting";
    private const string Participation = "participation";
    private const string HistoryOrigin = "history_origin";
    private const string Origin = "origin";
    private const string OtherSuffix = "other";
    private const string ElementType = "ELEMENT";

    private static readonly FrozenSet<string> CodedParts = FrozenSet.Create(StringComparer.Ordinal, "code", "value", "terminology", "preferred_term");

    private SdtBindingVisitor()
    {
    }

    public static SdtBindingVisitor Instance { get; } = new();

    /// <summary>Binds <paramref name="field"/>; the returned state carries <see cref="SdtBindingState.Bound"/> or <see cref="SdtBindingState.ContextField"/>.</summary>
    public static SdtBindingState Bind(SdtField field, SdtContext context, SdtTemplateIndex index, string? documentRoot) =>
        field.Key.Accept(Instance, new SdtBindingState(context, index, field, documentRoot));

    public SdtBindingState VisitCompositionKey(FlatCompositionKey key, SdtBindingState context)
    {
        ArgumentNullException.ThrowIfNull(key);
        SdtBindingState state = key.Root.Accept(this, context);
        for (int segment = 0; segment < key.Segments.Length; segment++)
        {
            state = key.Segments[segment].Accept(this, state with { Part = segment + 1 });
        }

        state = state with { Part = key.Segments.Length + 1 };
        foreach (FlatSuffix suffix in key.Suffixes)
        {
            state = suffix.Accept(this, state);
        }

        return Complete(key, state);
    }

    public SdtBindingState VisitContextKey(FlatContextKey key, SdtBindingState context)
    {
        ArgumentNullException.ThrowIfNull(key);
        FlatSegment field = key.Field;
        Charge(context, field.Name);
        if (!SdtContextFamilies.TryGet(field.Name, out bool indexed))
        {
            throw context.Refuse(SdtIssueCodes.UnknownContext, SdtIssueCodes.UnknownContextMessage, SdtIssueKind.Segment, field.Span);
        }

        int? index = indexed ? Required(field, context) : Prohibited(field, context.Field.IsIndexImplied(0), context);
        if (context.Field.IsRaw)
        {
            throw (context with { Part = 1 }).Refuse(SdtIssueCodes.InvalidRaw, SdtIssueCodes.InvalidRawMessage, SdtIssueKind.Suffix, key.Suffixes[0].Span);
        }

        return context with { ContextField = SdtStagedContextField.Create(field.Name, index, key.Suffixes, context.Field.Value, context.Field.Ordinal, context.Context.Ledger) };
    }

    public SdtBindingState VisitSegment(FlatSegment segment, SdtBindingState context)
    {
        ArgumentNullException.ThrowIfNull(segment);
        Charge(context, segment.Name);
        return context switch
        {
            { Part: 0 } => Root(segment, context),
            { Phase: SdtBindingPhase.Nodes } => segment.IsRmAttribute ? AttributeSegment(segment, context) : NodeSegment(segment, context),
            { TailStart: < 0 } => context with { TailStart = context.Part - 1 },
            _ => context,
        };
    }

    public SdtBindingState VisitSuffix(FlatSuffix suffix, SdtBindingState context)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        Charge(context, suffix.Name);
        return context;
    }

    public SdtBindingState VisitIdentifierList(FlatIdentifierList list, SdtBindingState context) =>
        throw new UnreachableException("Binding visits field keys only; identifier lists are context values.");

    public SdtBindingState VisitIdentifierRow(FlatIdentifierRow row, SdtBindingState context) =>
        throw new UnreachableException("Binding visits field keys only; identifier lists are context values.");

    private static SdtBindingState Root(FlatSegment root, SdtBindingState state)
    {
        bool isArchetypeRoot = root.Name == state.Index.ArchetypeRoot;
        bool isKnown = isArchetypeRoot || root.Name == state.Index.TemplateRoot;
        if (!isKnown || (state.DocumentRoot is { } spelled && spelled != root.Name))
        {
            throw state.Refuse(SdtIssueCodes.UnknownRoot, SdtIssueCodes.UnknownRootMessage, SdtIssueKind.Segment, root.Span);
        }

        return state with { RootName = root.Name, UsesArchetypeRoot = isArchetypeRoot };
    }

    private static SdtBindingState NodeSegment(FlatSegment segment, SdtBindingState state)
    {
        if (state.Index.Child(state.Node, segment.Name, state.Ordinal) is { } child)
        {
            if (IsEventOffset(state.Node, child))
            {
                throw state.Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, segment.Span);
            }

            return Enter(state, child, segment);
        }

        if (state.UsesArchetypeRoot)
        {
            if (state.Occurrence is null && segment.Name is ContextStartTime or ContextSetting
                && InContext(state, segment) is { } inContext
                && state.Index.Child(inContext.Node, segment.Name, state.Ordinal) is { } contextField)
            {
                return Enter(inContext, contextField, segment);
            }

            SdtSiblingAlias alias = state.Index.SecondSibling(state.Node, segment.Name, state.Ordinal);
            if (alias.IsAmbiguous)
            {
                throw state.Refuse(SdtIssueCodes.AmbiguousRoute, SdtIssueCodes.AmbiguousRouteMessage, SdtIssueKind.Segment, segment.Span);
            }

            if (alias.Node is { } sibling)
            {
                return Enter(state, sibling, segment);
            }
        }

        if (segment.Name == HistoryOrigin && Conforms(state.Node, "OBSERVATION")
            && state.Index.History(state.Node, state.Ordinal, () => state.Refuse(SdtIssueCodes.AmbiguousRoute, SdtIssueCodes.AmbiguousRouteMessage, SdtIssueKind.Segment, segment.Span)) is { } history)
        {
            _ = Prohibited(segment, state.Field.IsIndexImplied(state.Part - 1), state);
            return state with { Phase = SdtBindingPhase.Attribute, Target = SdtBoundTarget.History, Attribute = Origin, History = history, AttributeSpan = segment.Span };
        }

        throw state.Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, segment.Span);
    }

    private static SdtBindingState AttributeSegment(FlatSegment segment, SdtBindingState state)
    {
        if (state.Occurrence is null && state.UsesArchetypeRoot && segment.Name == Participation
            && SdtRmAttributes.Resolve(Participation, state.Node.RmType) is null
            && InContext(state, segment) is { } inContext)
        {
            state = inContext;
        }

        WebTemplateNode node = state.Node;
        if (node.Kind == WebTemplateNodeKind.ElementChoice && SdtRmAttributes.Resolve(segment.Name, ElementType) is not null)
        {
            // Design section 3: element metadata spelled on a retained choice belongs to the parent element, the choice's
            // own occurrence parent, so it meets the element's other metadata and its null-flavour check.
            state = state with { Occurrence = state.Occurrence!.Parent };
            node = state.Node;
        }

        RmAttributeInfo? attribute = node.Kind == WebTemplateNodeKind.ElementChoice ? null : SdtRmAttributes.Resolve(segment.Name, MetadataOwner(node));
        if (attribute is not null)
        {
            if (node.Kind != WebTemplateNodeKind.ElementValue && state.Index.AttributeChild(node, attribute.Name, state.Ordinal) is { } templateNode)
            {
                return Enter(state, templateNode, segment);
            }

            int? index = CheckIndex(attribute.IsContainer ? attribute.CardinalityUpper ?? -1 : 1, segment, state);
            return state with
            {
                Phase = SdtBindingPhase.Attribute,
                Target = SdtBoundTarget.Occurrence,
                Attribute = attribute.Name,
                AttributeIndex = index,
                AttributeSpan = segment.Span,
                AttributeIndexSpan = segment.IndexSpan ?? new SdtSpan(segment.Span.End, 0),
                TailType = SdtRmAttributes.SubPathOf(segment.Name),
            };
        }

        if (!IsStructural(node))
        {
            return state with
            {
                Phase = SdtBindingPhase.Tail,
                Target = node.Kind == WebTemplateNodeKind.ElementValue ? SdtBoundTarget.Value : SdtBoundTarget.Occurrence,
                TailStart = state.Part - 1,
                TailType = SdtValueTails.Of(node.RmType),
            };
        }

        throw state.Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, segment.Span);
    }

    /// <summary>Completes the binding once every segment and suffix is visited: decides the target object and slot.</summary>
    private static SdtBindingState Complete(FlatCompositionKey key, SdtBindingState state)
    {
        ImmutableArray<FlatSuffix> suffixes = key.Suffixes;
        bool raw = state.Field.IsRaw;
        if (raw)
        {
            suffixes = [];
        }

        return state.Phase switch
        {
            SdtBindingPhase.Nodes when state.Occurrence is null => throw RootValue(key, state),
            SdtBindingPhase.Nodes when IsStructural(state.Node) => Bound(state, StructureSlot(key, state, raw)),
            SdtBindingPhase.Nodes => ValueSlot(state, suffixes, raw),
            SdtBindingPhase.Attribute => Bound(state, AttributeSlot(key, state, suffixes, raw)),
            _ => Bound(state, Address(state, null, null, Tail(key, state), suffixes, raw)),
        };
    }

    private static SdtRefusalException RootValue(FlatCompositionKey key, SdtBindingState state)
    {
        if (state.Field.IsRaw)
        {
            return state.Refuse(SdtIssueCodes.InvalidRaw, SdtIssueCodes.InvalidRawMessage, SdtIssueKind.Suffix, key.Suffixes[0].Span);
        }

        return key.Suffixes.IsEmpty
            ? (state with { Part = 0 }).Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, key.Root.Span)
            : state.Refuse(SdtIssueCodes.UnknownSuffix, SdtIssueCodes.UnknownSuffixMessage, SdtIssueKind.Suffix, key.Suffixes[0].Span);
    }

    /// <summary>A structure takes only a fragment of itself, or, on an interval event, <c>|sample_count</c>.</summary>
    private static SdtFieldAddress StructureSlot(FlatCompositionKey key, SdtBindingState state, bool raw)
    {
        if (raw)
        {
            return Address(state, null, null, [], [], isRaw: true);
        }

        if (key.Suffixes is [{ Name: SdtRmAttributes.SampleCount, Index: null }] && SdtRmAttributes.SampleCountOf(state.Node.RmType) is { } sampleCount)
        {
            return Address(state, sampleCount.Name, null, [], [], isRaw: false);
        }

        throw key.Suffixes.IsEmpty
            ? (state with { Part = key.Segments.Length }).Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, key.Segments[^1].Span)
            : state.Refuse(SdtIssueCodes.UnknownSuffix, SdtIssueCodes.UnknownSuffixMessage, SdtIssueKind.Suffix, key.Suffixes[0].Span);
    }

    /// <summary>
    /// A value takes its suffixes, which its descriptor checks later; here only <c>|other</c> is checked (it needs the
    /// <c>other</c> input, which only a merged coded text has, and stands alone) and a sole <c>|value</c> that carries a bare value is removed.
    /// </summary>
    private static SdtBindingState ValueSlot(SdtBindingState state, ImmutableArray<FlatSuffix> suffixes, bool raw)
    {
        WebTemplateNode node = state.Node;
        bool merged = IsMerged(node);
        foreach (FlatSuffix suffix in suffixes)
        {
            if (suffix.Name == OtherSuffix && !(suffixes.Length == 1 && suffix.Index is null && node.Inputs.Any(input => input.Suffix == OtherSuffix)))
            {
                throw state.Refuse(SdtIssueCodes.UnknownSuffix, SdtIssueCodes.UnknownSuffixMessage, SdtIssueKind.Suffix, suffix.Span);
            }
        }

        if (suffixes is [{ Name: SdtValueCarriers.ValueSuffix, Index: null }] && SdtValueCarriers.IsBareValue(node.RmType, state.Context.Shape))
        {
            suffixes = [];
        }

        SdtValueBranch branch = merged ? Classify(suffixes, raw) : SdtValueBranch.Either;
        SdtBoundTarget target = node.Kind == WebTemplateNodeKind.ElementValue ? SdtBoundTarget.Value : SdtBoundTarget.Occurrence;
        return Bound(state with { Target = target }, Address(state, null, null, [], suffixes, raw), branch);
    }

    private static SdtFieldAddress AttributeSlot(FlatCompositionKey key, SdtBindingState state, ImmutableArray<FlatSuffix> suffixes, bool raw)
    {
        ImmutableArray<SdtFieldStep> tail = Tail(key, state);
        if (state.Attribute == SdtRmAttributes.ArchetypeDetails && (!raw || !tail.IsEmpty || !IsArchetypeRoot(state.Occurrence)))
        {
            throw (state with { Part = state.TailStart < 0 ? key.Segments.Length : state.TailStart }).Refuse(
                SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, state.AttributeSpan);
        }

        return Address(state, state.Attribute, state.AttributeIndex, tail, suffixes, raw);
    }

    private static SdtFieldAddress Address(SdtBindingState state, string? attribute, int? attributeIndex, ImmutableArray<SdtFieldStep> tail, ImmutableArray<FlatSuffix> suffixes, bool isRaw) =>
        SdtFieldAddress.Create(attribute, attributeIndex, tail, suffixes, isRaw, state.Context.Ledger, state.Field.Ordinal);

    private static SdtBindingState Bound(SdtBindingState state, SdtFieldAddress address, SdtValueBranch branch = SdtValueBranch.Either) =>
        state with { Bound = new SdtBoundField(state.Field, state.Occurrence, state.Target, address, branch, state.History, state.AttributeIndexSpan) };

    /// <summary>
    /// The descriptor-owned sub-path, walked through <see cref="SdtValueTails"/>' closed table: a segment it does not list
    /// below the type reached so far is an unknown field, a repeated segment requires an index and a single one refuses it
    /// (a sole STRUCTURED item of a single segment has none).
    /// </summary>
    private static ImmutableArray<SdtFieldStep> Tail(FlatCompositionKey key, SdtBindingState state)
    {
        if (state.TailStart < 0)
        {
            return [];
        }

        state.Context.Ledger.ChargeWork(key.Segments.Length - state.TailStart, state.Ordinal);
        var tail = ImmutableArray.CreateBuilder<SdtFieldStep>(key.Segments.Length - state.TailStart);
        SdtTailType? type = state.TailType;
        for (int position = state.TailStart; position < key.Segments.Length; position++)
        {
            FlatSegment segment = key.Segments[position];
            SdtBindingState at = state with { Part = position + 1 };
            if (type is not { } owner || !SdtValueTails.TryStep(owner, segment, out SdtTailType reached, out bool repeats))
            {
                throw at.Refuse(SdtIssueCodes.UnknownKey, SdtIssueCodes.UnknownKeyMessage, SdtIssueKind.Segment, segment.Span);
            }

            bool implied = state.Field.IsIndexImplied(position);
            int? index = repeats ? Required(segment, at) : Prohibited(segment, implied, at);
            SdtSpan indexSpan = segment.IndexSpan ?? new SdtSpan(segment.Span.End, 0);
            tail.Add(new SdtFieldStep(segment.Name, segment.IsRmAttribute, index, implied, segment.Span, indexSpan, state.Field.OrdinalOf(position + 1)));
            type = reached;
        }

        return tail.MoveToImmutable();
    }

    private static SdtValueBranch Classify(ImmutableArray<FlatSuffix> suffixes, bool raw) => suffixes switch
    {
        _ when raw => SdtValueBranch.Coded,
        [] => SdtValueBranch.Coded,
        [{ Name: OtherSuffix }] => SdtValueBranch.Text,
        [var first, ..] when CodedParts.Contains(first.Name) => SdtValueBranch.Coded,
        _ => SdtValueBranch.Either,
    };

    private static SdtBindingState Enter(SdtBindingState state, WebTemplateNode child, FlatSegment segment)
    {
        int? index = CheckIndex(child.Max, segment, state);
        SdtSpan indexSpan = segment.IndexSpan ?? new SdtSpan(segment.Span.End, 0);
        return state with { Occurrence = new SdtBoundOccurrence(state.Occurrence, child, index, indexSpan, state.Ordinal) };
    }

    /// <summary>The state moved into the composition's context occurrence, for a root context alias; <see langword="null"/> when there is none.</summary>
    private static SdtBindingState? InContext(SdtBindingState state, FlatSegment segment) =>
        state.Index.ContextNode(state.Ordinal) is { Max: 1 } context
            ? state with { Occurrence = new SdtBoundOccurrence(null, context, null, new SdtSpan(segment.Span.End, 0), state.Ordinal) }
            : null;

    /// <summary>
    /// Applies the index discipline of a node or list attribute with maximum <paramref name="max"/> (-1 unbounded): an
    /// index is required when more than one occurrence is allowed and below a finite maximum, prohibited otherwise; a
    /// prohibited node takes no field. A STRUCTURED array position of a single node is accepted only as the sole item.
    /// </summary>
    private static int? CheckIndex(int max, FlatSegment segment, SdtBindingState state)
    {
        if (max == 0)
        {
            throw state.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, SdtIssueKind.Segment, segment.Span);
        }

        if (max is -1 or > 1)
        {
            int index = Required(segment, state);
            return max > 0 && index >= max
                ? throw state.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, SdtIssueKind.Index, segment.IndexSpan)
                : index;
        }

        return Prohibited(segment, state.Field.IsIndexImplied(state.Part - 1), state);
    }

    private static int Required(FlatSegment segment, SdtBindingState state) =>
        segment.Index ?? throw state.Refuse(SdtIssueCodes.InvalidIndex, SdtIssueCodes.InvalidIndexMessage, SdtIssueKind.Index, new SdtSpan(segment.Span.End, 0));

    private static int? Prohibited(FlatSegment segment, bool implied, SdtBindingState state) => segment.Index switch
    {
        null => null,
        0 when implied => null,
        _ when implied => throw state.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, SdtIssueKind.Index, segment.IndexSpan),
        _ => throw state.Refuse(SdtIssueCodes.InvalidIndex, SdtIssueCodes.InvalidIndexMessage, SdtIssueKind.Index, segment.IndexSpan),
    };

    /// <summary>The RM type whose metadata an <c>_</c> segment on <paramref name="node"/> addresses: an element-value node's element.</summary>
    private static string MetadataOwner(WebTemplateNode node) =>
        node.Kind == WebTemplateNodeKind.ElementValue ? (node.Route is [.., { RmType: { } element }, _] ? element : ElementType) : node.RmType;

    private static bool IsStructural(WebTemplateNode node) =>
        node.Kind is not (WebTemplateNodeKind.ElementValue or WebTemplateNodeKind.ElementChoice) && SdtRmAttributes.IsStructural(node.RmType);

    private static bool IsMerged(WebTemplateNode node) => node.Kind == WebTemplateNodeKind.ElementValue && node.ValueBranches.Count == 2;

    private static bool IsArchetypeRoot(SdtBoundOccurrence? occurrence) =>
        occurrence is null || occurrence.Node.Route.ElementAtOrDefault(SdtRmPath.ObjectStep(occurrence.Node))?.UseSite is Templates.CArchetypeRoot;

    /// <summary>
    /// True when <paramref name="child"/> is the node the template generates for an event's <c>offset</c> constraint: the
    /// offset is a function of the event's time and its history's origin, not an RM attribute, so it takes no field (its
    /// minimum only derives a missing event time, design section 5).
    /// </summary>
    private static bool IsEventOffset(WebTemplateNode parent, WebTemplateNode child) =>
        child.Route is [.., var owner, { Attribute: "offset" }]
            ? owner.RmType is { } type && RmTypeRegistry.TryGet(type, out RmTypeInfo? info) && info.Conforms("EVENT")
            : child.Route is [{ Attribute: "offset" }] && Conforms(parent, "EVENT");

    private static bool Conforms(WebTemplateNode node, string rmType) => RmTypeRegistry.TryGet(node.RmType, out RmTypeInfo? info) && info.Conforms(rmType);

    private static void Charge(SdtBindingState state, string name) => state.Context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(name.Length), state.Ordinal);
}
