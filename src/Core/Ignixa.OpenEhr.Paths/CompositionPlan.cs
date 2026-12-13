// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Resolves occurrence identity and constraints without creating or mutating RM instances.</summary>
internal sealed class CompositionPlan(OperationalTemplate template, ConstructionContext context, BuildDiagnostics diagnostics)
{
    private readonly Dictionary<OccurrenceHandle, PlannedOccurrence> _bindings = [];
    private readonly Dictionary<OccurrenceHandle, Dictionary<int, string>> _keys = [];
    private int _revision;

    public BuildResult Build(List<ConstructionRequest> requests)
    {
        int staged = diagnostics.Issues.Count;
        foreach (var issue in template.Issues)
        {
            if (issue.Code == OperationalTemplateIssue.UnappliedTemplateConstraintCode)
            {
                diagnostics.Add(DiagnosticPath.Root,
                    $"Cannot build from a template with an unapplied constraint at {issue.LineNumber}:{issue.LinePosition}: {DiagnosticText.FromProse(issue.Message)}");
            }
        }

        if (diagnostics.Truncated || diagnostics.Issues.Count > staged)
        {
            return Result(null);
        }

        var inputs = new CompositionMaterializer(template, context, diagnostics);
        inputs.CheckContext();
        var definition = TemplateNode.Root(template);
        if (!RmTypeRegistry.TryGet(definition.Effective.RmTypeName, out var type) || type.ClrType != typeof(Composition))
        {
            diagnostics.Add(DiagnosticPath.Root, "The template definition must be a COMPOSITION.");
            return Result(null);
        }

        var root = new PlannedOccurrence(DiagnosticPath.Root, definition, new RmValueTypeResolution(type, type), null, null, null, SelectName(definition, DiagnosticPath.Root, null));
        var pending = new List<Route>();
        foreach (var request in requests)
        {
            if (diagnostics.Truncated)
            {
                return Result(null);
            }

            if (!Prepare(request.Handle, definition))
            {
                continue;
            }

            var route = new Route(request, root);
            if (!Advance(route))
            {
                pending.Add(route);
            }
        }

        // A write can resolve a choice that stopped an earlier binding or write. Replay only blocked
        // cursors, never completed assignments, and stop when a pass adds no structural decisions.
        while (pending.Count > 0 && !diagnostics.Truncated)
        {
            var revision = _revision;
            pending.RemoveAll(Advance);
            if (revision == _revision)
            {
                foreach (var route in pending)
                {
                    if (diagnostics.Truncated)
                    {
                        break;
                    }

                    var finding = route.Pending!();
                    diagnostics.Add(finding.Path, finding.Description);
                }
                break;
            }
        }

        return Result(diagnostics.Issues.Count == 0 ? inputs.Materialize(root) : null);
    }

    private BuildResult Result(Composition? composition) =>
        new(diagnostics.Issues.Count == 0 ? composition : null, [.. diagnostics.Issues.Distinct()]);

    private bool Prepare(OccurrenceHandle handle, TemplateNode root)
    {
        if (!handle.Path.IsAbsolute || handle.Path.Segments.Any(s => s.IsParent))
        {
            return Error(ConstructionRequest.Location(handle.Path), "A binding must be absolute and cannot contain a parent step.");
        }

        if (_keys.ContainsKey(handle))
        {
            return true;
        }

        var keys = new Dictionary<int, string>();
        if (handle.Key is not null)
        {
            var repeatable = RepeatableSteps(handle.Path, root);
            var index = repeatable.Count - 1;
            for (var key = handle.Key; key is not null; key = key.Parent)
            {
                if (index < 0 || string.IsNullOrWhiteSpace(key.Value))
                {
                    return Error(ConstructionRequest.Location(handle.Path), "Occurrence keys must be nonblank and target repeatable steps on the binding path.");
                }

                keys.Add(repeatable[index--], key.Value);
            }
        }

        _keys.Add(handle, keys);
        return true;
    }

    private List<int> RepeatableSteps(ArchetypePath path, TemplateNode root)
    {
        var steps = new List<int>();
        List<TemplateNode> frontier = [root];
        for (var i = 0; i < path.Segments.Length && frontier.Count > 0; i++)
        {
            var segment = path.Segments[i];
            var next = new List<TemplateNode>();
            var repeatable = false;
            foreach (var parent in frontier)
            {
                var nodes = TemplateConstraintResolver.Children(parent, segment.Attribute!, segment.NodeId?.Value).Nodes;
                var declarations = Declarations(parent, segment.Attribute!);
                var matching = nodes.Where(n => n.Effective is not ArchetypeSlot && IsSelectable(n, segment, declarations)).ToList();
                repeatable |= matching.Any(n => IsRepeatable(n, declarations));
                next.AddRange(matching);
            }

            if (repeatable)
            {
                steps.Add(i);
            }

            // This is only a key-placement scan. It must never commit to one of the branches.
            frontier = next.DistinctBy(n => n.UseSite).ToList();
        }

        return steps;
    }

    private bool Advance(Route route)
    {
        var request = route.Request;
        var path = request.Handle.Path;
        if (route.BindIndex < path.Segments.Length && _bindings.TryGetValue(request.Handle, out var bound))
        {
            route.Node = bound;
            route.BindIndex = path.Segments.Length;
            route.Prefix = ConstructionRequest.Location(path);
        }

        while (route.BindIndex < path.Segments.Length)
        {
            var step = path.Segments[route.BindIndex];
            var key = _keys[request.Handle].GetValueOrDefault(route.BindIndex);
            var prefix = ConstructionRequest.Append(route.Prefix, path, step);
            if (!Step(route, step, key, prefix, terminalWrite: false))
            {
                return route.Pending is null;
            }

            route.Prefix = prefix;
            route.BindIndex++;
        }

        if (route.RelativeIndex == 0)
        {
            _bindings.TryAdd(request.Handle, route.Node);
        }

        if (request.RelativePath is not { } relative)
        {
            return true;
        }

        while (route.RelativeIndex < relative.Segments.Length)
        {
            var step = relative.Segments[route.RelativeIndex];
            var stepPath = ConstructionRequest.Append(route.Prefix, relative, step);
            if (!Step(route, step, null, stepPath, route.RelativeIndex == relative.Segments.Length - 1))
            {
                return route.Pending is null;
            }

            route.Prefix = stepPath;
            route.RelativeIndex++;
        }

        Assign(route);
        return true;
    }

    private bool Step(Route route, ArchetypePathSegment step, string? key, DiagnosticPath path, bool terminalWrite)
    {
        route.Pending = null;
        var parent = route.Node;
        var name = step.Attribute!;
        if (parent.Assignment is not null)
        {
            return Error(route.Request.Path, "A write cannot descend into a whole value already supplied by the caller.");
        }

        var logical = parent.Type?.Logical.FindAttribute(name);
        var storage = parent.Type?.Storage.FindAttribute(name);
        if (logical is null || storage is null || IsManaged(parent.Type!.Logical, name))
        {
            return Error(route.Request.Path, $"Attribute '{name}' is not a writable attribute on this RM owner.");
        }

        if (logical.IsContainer && (storage.ContainerType is not "List" || !terminalWrite && !RmTypeRegistry.TryGet(logical.RmTypeName, out _)))
        {
            return Error(route.Request.Path, $"Attribute '{name}' is not a supported list of RM occurrences.");
        }

        var declarations = Declarations(parent.Constraint, name);
        if (declarations.Count != 0 && declarations.All(a => Upper(a.Existence) == 0))
        {
            return Error(route.Request.Path, $"The template prohibits attribute '{name}'.");
        }

        var descent = parent.Constraint is { } constraint
            ? TemplateConstraintResolver.Children(constraint, name, step.NodeId?.Value)
            : TemplateDescent.Success([]);
        if (descent.Issue is { } issue)
        {
            return Error(route.Request.Path, issue.Describe());
        }

        var candidates = descent.Nodes.Where(n => IsAdmitted(n, declarations)).ToList();
        if (step.Name is { } selectedName)
        {
            foreach (var candidate in candidates.ToArray())
            {
                var names = Names(candidate, out var nameIssue, out _);
                if (nameIssue is not null)
                {
                    return Error(path.Child(nameIssue.Relative), nameIssue.Description);
                }

                if (!names.Any(name => string.Equals(name.Text, selectedName.Value, StringComparison.Ordinal)))
                {
                    candidates.Remove(candidate);
                }
            }
        }

        if (candidates.RemoveAll(n => n.Effective is ArchetypeSlot) != 0 && candidates.Count == 0)
        {
            return Error(route.Request.Path, "The path reaches an unfilled archetype slot. Supply a template with that slot filled.");
        }

        var implicitTerminal = terminalWrite && step.Predicates.IsEmpty
            && AllowsTerminalWithoutChild(parent.Type.Logical, logical, parent.Constraint, declarations);
        if (candidates.Count == 0 && !implicitTerminal)
        {
            return Error(route.Request.Path, $"No permitted template constraint matches '{name}' and its predicates.");
        }

        if (key is not null && (step.Position is not null || !candidates.Any(n => IsRepeatable(n, declarations))))
        {
            return Error(route.Request.Path, "A key requires a repeatable step without a position predicate.");
        }

        if (!storage.IsContainer && step.Position is { Value: > 1 })
        {
            return Error(route.Request.Path, "A single-valued attribute can only match position [1].");
        }

        var siblings = parent.Children.GetValueOrDefault(name) ?? [];
        var matching = siblings.Where(s => Matches(s, candidates)
            && (step.Name is null || string.Equals(s.Name?.Text, step.Name.Value, StringComparison.Ordinal))).ToList();
        if (key is not null && siblings.Any(s => string.Equals(s.Key, key, StringComparison.Ordinal) && !matching.Contains(s)))
        {
            return Error(route.Request.Path, "The occurrence key is already bound to a sibling that does not match these predicates.");
        }

        var previous = Existing(route, step, key, matching);
        if (previous is not null)
        {
            route.Node = previous;
            return true;
        }

        if (route.Pending is not null)
        {
            return false;
        }

        if (step.Position is { } position && position.Value != matching.Count + 1)
        {
            return Error(route.Request.Path, "The position would leave a gap among matching siblings.");
        }

        return AddOccurrence(route, path, key, step.Name?.Value, logical, storage, candidates, siblings, declarations);
    }

    private bool AddOccurrence(
        Route route,
        DiagnosticPath path,
        string? key,
        string? selectedName,
        RmAttributeInfo logical,
        RmAttributeInfo storage,
        List<TemplateNode> candidates,
        List<PlannedOccurrence> siblings,
        IReadOnlyList<CAttribute> declarations)
    {
        var options = candidates.Count == 0
            ? [Option(null, logical.RmTypeName, logical, storage)]
            : candidates.Select(n => Option(n, n.Effective.RmTypeName, logical, storage)).ToArray();
        if (options.Any(o => !o.IsUsable))
        {
            return Error(route.Request.Path, $"A template type for '{logical.Name}' cannot be stored on this RM owner.");
        }

        var choice = options[0];
        if (options.Length > 1 || choice.Type?.Logical.IsAbstract == true)
        {
            var hinted = options.Select(o => WithHint(o, route.Hint, logical, storage)).OfType<Choice>().ToArray();
            if (hinted.Length != 1)
            {
                route.Pending = () =>
                {
                    var types = DiagnosticText.JoinNames(options.Select(o => o.Type?.Logical.RmName ?? logical.RmTypeName));
                    return new BuildFinding(path, $"Supply a concrete RM type hint selecting exactly one of these template alternatives: {types}.");
                };
                return false;
            }

            choice = hinted[0];
            route.Hint = null;
        }

        if (key is not null && !IsRepeatable(choice.Node, declarations))
        {
            return Error(route.Request.Path, "The selected template alternative is not repeatable.");
        }

        if (!HasRoom(storage, choice.Node, siblings, declarations))
        {
            return Error(route.Request.Path, $"The requested occurrence would exceed the allowed count for '{logical.Name}'.");
        }

        var childPath = OccurrencePath(route.Node, storage.Name, choice.Node, siblings, key);
        if (NullFlavour.Counterpart(route.Node.Type!.Logical, logical.Name) is { } counterpart
            && route.Node.Children.GetValueOrDefault(counterpart) is [{ } other, ..])
        {
            var (flavourPath, valuePath) = logical.Name == NullFlavour.Attribute ? (childPath, other.Path) : (other.Path, childPath);
            return Error(flavourPath, $"ELEMENT.null_flavour and ELEMENT.value are mutually exclusive; this conflicts with {valuePath}.");
        }

        var child = new PlannedOccurrence(childPath, choice.Node, choice.Type, storage, logical, key, SelectName(choice.Node, childPath, selectedName));
        siblings.Add(child);
        route.Node.Children[storage.Name] = siblings;
        route.Node = child;
        _revision++;
        return true;
    }

    private bool Error(DiagnosticPath path, DiagnosticText message)
    {
        diagnostics.Add(path, message);
        return false;
    }

    private void Assign(Route route)
    {
        var request = route.Request;
        var node = route.Node;
        WholeValueShape? shape = null;
        if (route.Hint is not null)
        {
            Error(request.Path, "The hint does not resolve any pending choice on this path (or conflicts with one already selected).");
        }
        else if (node.Children.Count != 0 || node.Type?.Logical.Conforms("PATHABLE") == true)
        {
            Error(request.Path, "A whole value cannot replace a template-built node or overlap existing child writes.");
        }
        else if (request.Value is null || (node.Type is null && !FitsScalarSlot(node, request.Value)))
        {
            Error(request.Path, $"Supply a non-null value of the selected type '{node.Type?.Logical.RmName ?? node.LogicalAttribute!.RmTypeName}'.");
        }
        else if (node.Type is { } type && (shape = new WholeValueShape()).Check(request.Value, type, node.Constraint, request.Path) is { } issue)
        {
            diagnostics.Add(issue.Path, issue.Description);
        }
        else if (node.Assignment is null || node.Assignment.Order < request.Order)
        {
            node.Assignment = request;
            node.StorageTypes = shape?.StorageTypes;
        }
    }

    private static bool FitsScalarSlot(PlannedOccurrence node, object value) =>
        node.Attribute!.ElementClrType.IsInstanceOfType(value)
        && (node.Attribute.ElementClrType != typeof(object) || RmInputCopy.FitsObjectSlot(node.LogicalAttribute!, value));

    private bool IsSelectable(TemplateNode node, ArchetypePathSegment segment, IReadOnlyList<CAttribute> declarations) =>
        IsAdmitted(node, declarations)
        && (segment.Name is null || Names(node, out var issue, out _).Any(name => string.Equals(name.Text, segment.Name.Value, StringComparison.Ordinal))
            || issue is not null);

    internal static bool IsAdmitted(TemplateNode node, IReadOnlyList<CAttribute> declarations) =>
        Upper(node.Occurrences) > 0 && declarations.Any(a => Upper(a.Existence) > 0 && Owns(a, node));

    internal static bool AllowsTerminalWithoutChild(
        RmTypeInfo owner, RmAttributeInfo attribute, TemplateNode? parent, IReadOnlyList<CAttribute> declarations) =>
        !attribute.IsContainer && (declarations.Count == 0
            ? AllowsUndeclaredTerminal(owner, attribute) || HasQuantityMember(parent, attribute.Name)
            : declarations.Any(a => Upper(a.Existence) > 0 && a.Children.Count == 0)
                && !RmTypeRegistry.TryGet(attribute.RmTypeName, out _));

    // C_DV_QUANTITY encodes these scalar declarations in list records, not C_ATTRIBUTE children.
    // Admission is about presence in the shape, not selecting a units row or interpreting a range.
    private static bool HasQuantityMember(TemplateNode? parent, string name) =>
        parent?.Effective is CDvQuantity quantity && name switch
        {
            "units" => quantity.List.Count > 0,
            "magnitude" => quantity.List.Any(item => item.Magnitude is not null),
            "precision" => quantity.List.Any(item => item.Precision is not null),
            "units_system" => quantity.List.Any(item => item.UnitsSystem is not null),
            "units_display_name" => quantity.List.Any(item => item.UnitsDisplayName is not null),
            _ => false,
        };

    private PlannedOccurrence.LocatableName? SelectName(TemplateNode? node, DiagnosticPath path, string? selectedName)
    {
        var names = Names(node, out var issue, out var hasUnresolvedCode);
        if (issue is not null)
        {
            Error(path.Child(issue.Relative), issue.Description);
            return null;
        }

        if (selectedName is null && hasUnresolvedCode)
        {
            Error(path.Child("name"), "A listed defining code has no known label. Use a name/value predicate to select a known coded name.");
            return null;
        }

        var matches = names.Where(name => selectedName is null || string.Equals(name.Text, selectedName, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private IReadOnlyList<PlannedOccurrence.LocatableName> Names(TemplateNode? node, out NameFailure? issue, out bool hasUnresolvedCode)
    {
        issue = null;
        hasUnresolvedCode = false;
        if (node is null)
        {
            return [];
        }

        var names = AdmittedChildren(node, "name");
        if (names.Issue is { } nameIssue)
        {
            issue = new NameFailure("name", nameIssue.Describe());
            return [];
        }

        var explicitNames = new HashSet<PlannedOccurrence.LocatableName>();
        var hasCodedName = false;
        foreach (var name in names.Nodes.Where(name => name.Effective.RmTypeName is "DV_TEXT" or "DV_CODED_TEXT"))
        {
            var values = AdmittedChildren(name, "value");
            if (values.Issue is { } valueIssue)
            {
                issue = new NameFailure("name/value", valueIssue.Describe());
                return [];
            }

            var labels = values.Nodes.SelectMany(value =>
                value.Effective is CPrimitiveObject { Item: CString text } ? text.List : []).ToHashSet(StringComparer.Ordinal);
            if (name.Effective.RmTypeName == "DV_TEXT")
            {
                explicitNames.UnionWith(labels.Select(label => new PlannedOccurrence.LocatableName(label)));
                continue;
            }

            hasCodedName = true;
            var codes = AdmittedChildren(name, "defining_code");
            if (codes.Issue is { } codeIssue)
            {
                issue = new NameFailure("name", codeIssue.Describe());
                return [];
            }

            hasUnresolvedCode |= AddCodedNames(explicitNames, labels, codes.Nodes);
        }

        if (explicitNames.Count != 0)
        {
            return [.. explicitNames];
        }

        if (hasCodedName)
        {
            issue = new NameFailure("name", "The coded name has no explicit label or scoped local term with a defining code.");
            return [];
        }

        return Term(node) is { } term ? [new PlannedOccurrence.LocatableName(term)] : [];
    }

    private bool AddCodedNames(
        HashSet<PlannedOccurrence.LocatableName> choices, HashSet<string> labels, IReadOnlyList<TemplateNode> codes)
    {
        if (labels.Count != 0 && codes is [{ Effective: CCodePhrase { TerminologyId.Length: > 0, CodeList: [var code] } fixedCode }])
        {
            choices.UnionWith(labels.Select(label => new PlannedOccurrence.LocatableName(label, fixedCode.TerminologyId, code)));
            return false;
        }

        var language = context.Language?.CodeString;
        var hasUnresolvedCode = false;
        foreach (var codeNode in codes)
        {
            if (codeNode.Effective is not CCodePhrase phrase)
            {
                continue;
            }

            foreach (var codeValue in phrase.CodeList)
            {
                // A node's own term labels the structural slot, not any of its allowed defining codes.
                var label = phrase.TerminologyId == "local" && language is not null
                    ? template.TermText(codeNode.Archetype, codeValue, language)
                    : null;
                // A missing label is unresolved; a known label excluded by the literal list is not.
                if (string.IsNullOrWhiteSpace(label))
                {
                    hasUnresolvedCode = true;
                }
                else if (labels.Count == 0 || labels.Contains(label))
                {
                    choices.Add(new PlannedOccurrence.LocatableName(label, phrase.TerminologyId, codeValue));
                }
            }
        }

        return hasUnresolvedCode;
    }

    private static TemplateDescent AdmittedChildren(TemplateNode node, string attribute)
    {
        var declarations = Declarations(node, attribute);
        var descent = TemplateConstraintResolver.Children(node, attribute, null);
        return descent.Issue is not null
            ? descent
            : TemplateDescent.Success(descent.Nodes.Where(child => IsAdmitted(child, declarations)).ToArray());
    }

    private string? Term(TemplateNode node)
    {
        var code = node.UseSite is CArchetypeRoot root ? root.NodeId : node.NodeId;
        return code is not null && context.Language?.CodeString is { } language
            ? template.TermText(node.Archetype, code, language)
            : null;
    }

    private static PlannedOccurrence? Existing(Route route, ArchetypePathSegment step, string? key, List<PlannedOccurrence> matching)
    {
        if (step.Position is { } position)
        {
            return position.Value <= matching.Count ? matching[position.Value - 1] : null;
        }

        var byKey = matching.Where(s => string.Equals(s.Key, key, StringComparison.Ordinal)).Take(2).ToArray();
        if (byKey.Length > 1)
        {
            route.Pending = () => new BuildFinding(route.Request.Path, "Multiple existing occurrences match. Specify an occurrence key, node ID, name or position.");
            return null;
        }

        return byKey.Length == 1 ? byKey[0] : null;
    }

    internal static IReadOnlyList<CAttribute> Declarations(TemplateNode? parent, string name) =>
        parent?.Effective.FindAttributes(name) ?? [];

    private static bool Matches(PlannedOccurrence occurrence, List<TemplateNode> candidates) =>
        occurrence.Constraint is null ? candidates.Count == 0 : candidates.Any(n => ReferenceEquals(n.UseSite, occurrence.Constraint.UseSite));

    private static bool IsRepeatable(TemplateNode? node, IReadOnlyList<CAttribute> declarations) =>
        node is not null && Upper(node.Occurrences) > 1
        && declarations.Any(a => Owns(a, node) && a.Cardinality is { } c && Upper(c.Interval) > 1);

    private static bool HasRoom(RmAttributeInfo attribute, TemplateNode? node, List<PlannedOccurrence> siblings, IReadOnlyList<CAttribute> declarations)
    {
        var rmCapacity = attribute.IsContainer ? attribute.CardinalityUpper ?? int.MaxValue : 1;
        if (siblings.Count >= rmCapacity)
        {
            return false;
        }

        return node is null || (siblings.Count(s => ReferenceEquals(s.Constraint?.UseSite, node.UseSite)) < Upper(node.Occurrences)
            && declarations.Any(a => Owns(a, node) && (a.Cardinality is not { } c
                || siblings.Count(s => s.Constraint is { } constraint && Owns(a, constraint)) < Upper(c.Interval))));
    }

    internal static bool Owns(CAttribute declaration, TemplateNode node) =>
        declaration.Children.Any(child => ReferenceEquals(child, node.UseSite));

    private static DiagnosticPath OccurrencePath(
        PlannedOccurrence parent, string attribute, TemplateNode? node, List<PlannedOccurrence> siblings, string? key)
    {
        var nodeId = node?.NodeId;
        var path = parent.Path.Child(attribute);
        if (nodeId is not null)
        {
            path = path.Predicate(nodeId);
        }
        var position = (nodeId is null ? siblings.Count : siblings.Count(s => s.Constraint?.NodeId == nodeId)) + 1;
        if (position > 1 || key is not null)
        {
            path = path.Position(position);
        }

        return path;
    }

    internal static int Upper(Interval<int> interval) =>
        interval.Upper is { } upper ? Math.Max(0, interval.UpperIncluded ? upper : upper - 1) : int.MaxValue;

    private static Choice Option(TemplateNode? node, string type, RmAttributeInfo logical, RmAttributeInfo storage)
    {
        if (logical.TryResolveValueType(type, out var logicalValue)
            && storage.TryResolveValueType(logicalValue.Logical.RmName, out var storageValue))
        {
            return new Choice(node, new RmValueTypeResolution(logicalValue.Logical, storageValue.Storage), true);
        }

        // Primitive constraints use RM primitive names, which have no registered object factory.
        return new Choice(node, null, IsScalarType(logical, node, type) && storage.ElementClrType == logical.ElementClrType);
    }

    internal static bool IsScalarType(RmAttributeInfo attribute, TemplateNode? node, string type) =>
        ((string.Equals(PrimitiveStorageName(type), attribute.RmTypeName, StringComparison.Ordinal)
            || (type, attribute.RmTypeName) is ("INTEGER", "Integer64") or ("REAL", "Double"))
            && !RmTypeRegistry.TryGet(attribute.RmTypeName, out _))
        // The RM stores ISO temporal primitives in their lexical form.
        || (attribute.RmTypeName == "String" && attribute.ElementClrType == typeof(string)
            && (node?.Effective is CPrimitiveObject { Item: CDate or CDateTime or CTime or CDuration }
                || (node?.Effective is CComplexObject { Children.Count: 0 }
                    && type.ToUpperInvariant() is "ISO8601_DATE" or "ISO8601_DATE_TIME" or "ISO8601_TIME"
                        or "ISO8601_DURATION" or "ISO8601_TIMEZONE" or "ISO8601_TYPE")));

    private static string PrimitiveStorageName(string name) => name switch
    {
        "REAL" => "Real",
        "DOUBLE" => "Double",
        "INTEGER" => "Integer",
        "INTEGER64" => "Integer64",
        "BOOLEAN" => "Boolean",
        "STRING" or "DATE" or "DATE_TIME" or "TIME" or "DURATION" => "String",
        "CHARACTER" => "Character",
        "OCTET" => "Octet",
        "URI" => "Uri",
        _ => name,
    };

    private static Choice? WithHint(Choice choice, string? hint, RmAttributeInfo logical, RmAttributeInfo storage)
    {
        if (hint is null || choice.Type is not { } allowed)
        {
            return null;
        }

        var hinted = Option(choice.Node, hint, logical, storage);
        if (hinted.Type is not { Logical.IsAbstract: false, Logical.IsEnumeration: false } type)
        {
            return null;
        }

        // A fixed concrete constraint is not extensible; an abstract constraint permits a conforming subtype.
        var constraintName = choice.Node?.Effective.RmTypeName ?? allowed.Logical.RmName;
        return (allowed.Logical.IsAbstract ? RmTypeConformance.ConformsTo(type.Logical, constraintName) : type.Logical == allowed.Logical)
            ? hinted
            : null;
    }

    private static bool IsManaged(RmTypeInfo owner, string name) =>
        (owner.Conforms("LOCATABLE") && name is "name" or "archetype_node_id" or "archetype_details")
        || (owner.Conforms("COMPOSITION") && name is "language" or "territory" or "category" or "composer")
        || (owner.Conforms("ENTRY") && name is "language" or "subject")
        || (owner.Conforms("EVENT_CONTEXT") && name is "start_time" or "setting");

    // Ask the selected logical owner, never the value or an attribute name shared by another owner.
    // A required scalar or atomic RM value can be supplied, but this cannot create an unplanned subtree.
    private static bool AllowsUndeclaredTerminal(RmTypeInfo type, RmAttributeInfo attribute) =>
        !IsManaged(type, attribute.Name)
        && (NullFlavour.Is(type, attribute)
            || attribute.IsMandatory
            && (RmTypeRegistry.TryGet(attribute.RmTypeName, out var member)
                ? !member.Conforms("PATHABLE")
                : attribute.ElementClrType == typeof(string) || attribute.ElementClrType.IsValueType));

    private sealed record Choice(TemplateNode? Node, RmValueTypeResolution? Type, bool IsUsable);

    private sealed record NameFailure(string Relative, DiagnosticText Description);

    private sealed class Route(ConstructionRequest request, PlannedOccurrence root)
    {
        public ConstructionRequest Request { get; } = request;

        public PlannedOccurrence Node { get; set; } = root;

        public int BindIndex { get; set; }

        public int RelativeIndex { get; set; }

        public string? Hint { get; set; } = request.Hint;

        public DiagnosticPath Prefix { get; set; } = DiagnosticPath.Root;

        public Func<BuildFinding>? Pending { get; set; }
    }
}
