// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The call-local driver of staging: binds each field as the reader yields it, places it on its RM object (expanding
/// each node's route from the nearest retained ancestor and interning shared levels), records context fields, and on
/// completion checks what only the whole document can show and freezes the result. It owns all mutable state of the
/// call; nothing outlives it.
/// </summary>
internal sealed class SdtStagingDriver
{
    private readonly SdtContext _context;
    private readonly SdtTemplateIndex _index;
    private readonly SdtStagingObject _root;
    private readonly Dictionary<string, SdtStagedContextField> _contextFields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SdtIndexGroup> _contextGroups = new(StringComparer.Ordinal);
    private readonly HashSet<(string Group, int Index)> _contextIndices = [];
    private string? _rootName;
    private bool _usesArchetypeRoot;

    public SdtStagingDriver(SdtContext context)
    {
        _context = context;
        _index = SdtTemplateIndex.Create(context);
        _root = SdtStagingObject.Root(context.Template.Tree);
        context.Ledger.ChargeNode();
    }

    public SdtLedger Ledger => _context.Ledger;

    /// <summary>Gets the property visit of the field being staged.</summary>
    public int Ordinal { get; private set; }

    /// <summary>Binds and places one field.</summary>
    public void Stage(SdtField field)
    {
        Ordinal = field.Ordinal;
        Ledger.ChargeLeaf(field.Ordinal);
        SdtBindingState bound = SdtBindingVisitor.Bind(field, _context, _index, _rootName);
        if (bound.ContextField is { } contextField)
        {
            Ledger.ChargeWork(1 + SdtLedger.ScanUnits(contextField.Key.Length), field.Ordinal);
            if (!_contextFields.TryAdd(contextField.Key, contextField))
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.DuplicateField, SdtIssueCodes.DuplicateFieldMessage, field.Ordinal);
            }

            if (contextField.Index is { } index && field.Key is FlatContextKey { Field: var spelled })
            {
                AddContextIndex(SdtContextFamilies.IndexGroupOf(contextField.Name), index, spelled.IndexSpan ?? new SdtSpan(spelled.Span.End, 0), field.Ordinal);
            }

            return;
        }

        (_rootName, _usesArchetypeRoot) = (bound.RootName, bound.UsesArchetypeRoot);
        SdtBoundField composition = bound.Bound!;
        Place(composition).Assign(composition, this);
    }

    /// <summary>Checks the whole document and freezes it; a document without a composition field is refused.</summary>
    public SdtStagedDocument Complete()
    {
        if (_rootName is null)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal: null);
        }

        CheckContextDensity();
        SdtStagedObject root = _root.Freeze(this);
        SdtStagedContextField[] context = [.. _contextFields.Values];
        Ledger.ChargeWork(context.Length);
        Array.Sort(context, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
        return new SdtStagedDocument(_context.Template, _usesArchetypeRoot, root, [.. context]);
    }

    /// <summary>A refusal of two assignments that cannot both hold, at <paramref name="at"/>.</summary>
    public SdtRefusalException Conflict(SdtStagingObject at, int? ordinal = null) =>
        SdtRefusals.Refuse(SdtIssueCodes.Conflict, SdtIssueCodes.ConflictMessage, ordinal ?? Ordinal, at.Path());

    /// <summary>Refuses an RM object nested deeper than <see cref="SdtFormatOptions.MaxDepth"/> (<c>depth-limit</c>).</summary>
    public void CheckDepth(int depth)
    {
        if (depth > _context.Options.MaxDepth)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, Ordinal);
        }
    }

    /// <summary>
    /// Returns the object the bound field assigns: each occurrence on its route is reached from its parent's object (an
    /// element-value occurrence's children from its value), through levels the template does not retain.
    /// </summary>
    private SdtStagingObject Place(SdtBoundField bound)
    {
        SdtStagingObject current = _root;
        current.Touch(Ordinal);
        WebTemplateNode parentNode = _context.Template.Tree;
        if (bound.Occurrence is { } last)
        {
            foreach (SdtBoundOccurrence occurrence in last.Chain())
            {
                current = Attach(Anchor(current), parentNode, occurrence);
                parentNode = occurrence.Node;
            }
        }

        SdtStagingObject target = bound.Target switch
        {
            SdtBoundTarget.Value => current.Value(bound.Branch, this),
            SdtBoundTarget.History => current.Level(bound.History!, int.MaxValue, this),
            _ => current,
        };
        target.Touch(Ordinal);
        return target;
    }

    /// <summary>Records a newly seen index of a context index group; repeats within one group (several families of one participation) count once.</summary>
    private void AddContextIndex(string group, int index, SdtSpan span, int ordinal)
    {
        Ledger.ChargeWork(1, ordinal);
        if (_contextIndices.Add((group, index)))
        {
            (_contextGroups.TryGetValue(group, out SdtIndexGroup? indices) ? indices : _contextGroups[group] = new SdtIndexGroup()).Add(index, span, ordinal);
        }
    }

    /// <summary>Refuses a context index group whose indices are not exactly 0 to the highest (<c>cardinality</c>).</summary>
    private void CheckContextDensity()
    {
        Ledger.ChargeWork(_contextGroups.Count);
        foreach (SdtIndexGroup group in _contextGroups.Values)
        {
            if (!group.IsDense)
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Cardinality, SdtIssueCodes.CardinalityMessage, group.HighestOrdinal, kind: SdtIssueKind.Index, span: group.HighestSpan);
            }
        }
    }

    private SdtStagingObject Anchor(SdtStagingObject occurrence)
    {
        if (occurrence.Role == SdtStagedObjectRole.Occurrence && occurrence.Node!.Kind == WebTemplateNodeKind.ElementValue)
        {
            SdtStagingObject value = occurrence.Value(SdtValueBranch.Either, this);
            value.Touch(Ordinal);
            return value;
        }

        return occurrence;
    }

    private SdtStagingObject Attach(SdtStagingObject anchor, WebTemplateNode parentNode, SdtBoundOccurrence occurrence)
    {
        WebTemplateNode node = occurrence.Node;
        IReadOnlyList<WebTemplateRouteStep> route = node.Route;
        int objectStep = SdtRmPath.ObjectStep(node);
        if (objectStep < 0)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, Ordinal, anchor.Path());
        }

        int position = _index.PositionOf(parentNode, node, Ordinal);
        SdtStagingObject current = anchor;
        for (int step = 0; step < objectStep; step++)
        {
            current = current.Level(route[step], position, this);
            current.Touch(Ordinal);
        }

        current = current.Occurrence(route[objectStep], node, occurrence.Index, occurrence, position, this);
        current.Touch(Ordinal);
        return current;
    }
}
