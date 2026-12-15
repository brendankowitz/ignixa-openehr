// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// An absolute archetype path of the FHIR → openEHR direction, resolved against one operational template and the RM
/// (DECISION D3): what it addresses, the template nodes on its route, and how a value reaches it.
/// </summary>
/// <remarks>
/// <para>
/// Resolution walks the template the way <see cref="OperationalTemplate.FindByPath"/> matches it (each segment's RM
/// attribute, then its node id against an archetype root's archetype id or another node's at-code, ordinally), so a
/// template node resolves to the node <c>FindByPath</c> selects. Unlike <c>FindByPath</c> it never throws for the
/// supported grammar, and it also resolves what the template does not constrain: an RM leaf the composition builder
/// writes undeclared (a mandatory atomic member, such as an event's <c>time</c> or a history's <c>origin</c>) and the
/// fields the construction context supplies (<see cref="ManagedContextField"/>).
/// </para>
/// <para>
/// A path that names neither a template node nor an RM attribute (a node id the template does not define, or an RM
/// attribute its owner does not have) is <see cref="FhirConnectIssueCodes.UnresolvedPath"/>; a real RM attribute that
/// construction cannot write (an optional member the template does not declare, a member the builder sets itself, an
/// unfilled slot, an internal reference, a name or position predicate, a member inside a data value) is
/// <see cref="FhirConnectIssueCodes.UnsupportedConstruct"/>. A node-id predicate never falls back to the RM.
/// </para>
/// <para>Immutable. Targets hold template nodes, so they belong to the template they were resolved against.</para>
/// </remarks>
internal sealed class OpenEhrTarget
{
    private OpenEhrTarget(
        ArchetypePath path,
        OpenEhrTargetKind kind,
        ImmutableArray<OpenEhrTargetStep> steps,
        string rmTypeName,
        CObject? constraint,
        RmValueTypeResolution? ownerType,
        RmAttributeInfo? leafAttribute,
        ImmutableArray<CObject> leafCandidates,
        ManagedContextField? managed)
    {
        Path = path;
        Kind = kind;
        Steps = steps;
        RmTypeName = rmTypeName;
        Constraint = constraint;
        OwnerType = ownerType;
        LeafAttribute = leafAttribute;
        LeafCandidates = leafCandidates;
        Managed = managed;
    }

    /// <summary>The path as resolved.</summary>
    public ArchetypePath Path { get; }

    public OpenEhrTargetKind Kind { get; }

    /// <summary>
    /// The template nodes from the composition to the node addressed (<see cref="OpenEhrTargetKind.Occurrence"/>) or to
    /// the node that owns a leaf or managed field; empty for the root, its own fields, and fields of an undeclared context.
    /// </summary>
    public ImmutableArray<OpenEhrTargetStep> Steps { get; }

    /// <summary>
    /// The RM type addressed, without generic arguments: the concrete type the builder creates for an occurrence
    /// (<c>POINT_EVENT</c> for a template <c>EVENT</c>), or the RM attribute's declared type for a leaf or a managed field.
    /// </summary>
    public string RmTypeName { get; }

    /// <summary>The template node of an occurrence, or the node owning a leaf; null for a managed field.</summary>
    public CObject? Constraint { get; }

    /// <summary>The archetype id of an occurrence that is an archetype root (the composition or a filled slot); otherwise null.</summary>
    public string? ArchetypeId => Kind == OpenEhrTargetKind.Occurrence && Constraint is CArchetypeRoot root ? root.ArchetypeId : null;

    /// <summary>The construction-context field of a <see cref="OpenEhrTargetKind.Managed"/> target.</summary>
    public ManagedContextField? Managed { get; }

    /// <summary>The resolved RM type of the occurrence, or of the occurrence owning a leaf.</summary>
    internal RmValueTypeResolution? OwnerType { get; }

    /// <summary>The leaf's RM attribute on <see cref="OwnerType"/>'s logical type.</summary>
    internal RmAttributeInfo? LeafAttribute { get; }

    /// <summary>
    /// The template alternatives a leaf admits, in document order; empty for an RM member the template does not declare
    /// (the builder then writes the RM attribute's own type).
    /// </summary>
    internal ImmutableArray<CObject> LeafCandidates { get; }

    /// <summary>Resolves <paramref name="path"/> against <paramref name="template"/> and the RM. Never throws for a parsed path.</summary>
    public static OpenEhrTargetResolution Resolve(OperationalTemplate template, ArchetypePath path)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(path);
        if (!path.IsAbsolute || path.Segments.Any(segment => segment.IsParent))
        {
            return Failure(FhirConnectIssueCodes.UnresolvedPath, "an openEHR target must be an absolute archetype path without parent steps");
        }

        if (!RmTypeRegistry.TryGet(template.Definition.RmTypeName, out var root) || !root.Conforms("COMPOSITION"))
        {
            return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "the template definition is not a COMPOSITION");
        }

        var steps = ImmutableArray.CreateBuilder<OpenEhrTargetStep>();
        CObject? node = template.Definition;
        var type = new RmValueTypeResolution(root, root);
        for (var i = 0; i < path.Segments.Length; i++)
        {
            var segment = path.Segments[i];
            var name = segment.Attribute!;
            var terminal = i == path.Segments.Length - 1;
            if (type.Logical.FindAttribute(name) is not { } attribute || type.Storage.FindAttribute(name) is null)
            {
                return Failure(FhirConnectIssueCodes.UnresolvedPath, "the path names an RM attribute that its owner does not have");
            }

            // EVENT_CONTEXT has no RM node id. Even a constraint deep under other_context could be masked
            // by a sibling at validation, so reject selection at the common prefix of *all* such writes.
            if (i == 0 && name == "context" && (segment.NodeId is not null || segment.Name is not null || segment.Position is not null)
                && template.Definition.Children.Where(declaration => declaration.RmAttributeName == "context")
                    .SelectMany(declaration => declaration.Children).Where(child => child.RmTypeName == "EVENT_CONTEXT").Skip(1).Any())
            {
                return Failure(FhirConnectIssueCodes.UnsupportedConstraint, "a write cannot select among EVENT_CONTEXT alternatives without branch-specific template validation");
            }

            if (segment.Name is not null || segment.Position is not null)
            {
                return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "name and position predicates are not supported in an openEHR target");
            }

            if (ManagedField(type.Logical, name, i, path) is { } field)
            {
                return terminal && segment.NodeId is null
                    ? Success(new OpenEhrTarget(path, OpenEhrTargetKind.Managed, steps.ToImmutable(), GenericName(attribute.RmTypeName), null, null, attribute, [], field))
                    : Failure(FhirConnectIssueCodes.UnsupportedConstruct, "a construction-context field is mapped whole, without predicates or members");
            }

            if (IsSetByConstruction(type.Logical, name))
            {
                return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "the composition builder sets this RM attribute itself");
            }

            if (attribute.IsContainer && attribute.ContainerType is not "List")
            {
                return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "only RM lists of occurrences can be written");
            }

            if (node is null)
            {
                // Only the composition's own context is entered without a template node, and only for its managed fields.
                return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "RM structure the template does not declare cannot be written");
            }

            var declarations = node.Children.Where(declaration => string.Equals(declaration.RmAttributeName, name, StringComparison.Ordinal)).ToList();
            if (declarations.Count != 0 && declarations.All(declaration => Upper(declaration.Existence) == 0))
            {
                return Failure(FhirConnectIssueCodes.TemplateConstraint, "the template prohibits this RM attribute");
            }

            var children = Children(declarations);
            TemplateChild chosen;
            if (segment.NodeId is { } nodeId)
            {
                var matching = children.Where(child => MatchesId(child.Node, nodeId.Value)).ToList();
                if (matching.Count == 0)
                {
                    return Failure(FhirConnectIssueCodes.UnresolvedPath, "no template node at this RM attribute has the node id the path names");
                }

                if (matching.All(child => !child.IsAdmitted))
                {
                    return Failure(FhirConnectIssueCodes.TemplateConstraint, "the template prohibits the node the path names");
                }

                if (Select(matching.Where(child => child.IsAdmitted).ToList(), out var failure) is not { } selected)
                {
                    return failure!;
                }

                chosen = selected;
            }
            else if (declarations.Count == 0)
            {
                // Paths admits a whole DV_CODED_TEXT here when the template neither declares nor prohibits it (p7k);
                // a path below it names a member, and values are written whole.
                if (name == "null_flavour" && type.Logical.Conforms("ELEMENT"))
                {
                    return terminal
                        ? Success(Leaf(path, steps, node, type, attribute, []))
                        : Failure(FhirConnectIssueCodes.NullFlavour, "an undeclared null flavour is written whole, not by member");
                }

                if (!terminal)
                {
                    if (i == 0 && name == "context" && RmTypeRegistry.TryGet(attribute.RmTypeName, out var eventContext))
                    {
                        node = null;
                        type = new RmValueTypeResolution(eventContext, eventContext);
                        continue;
                    }

                    return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "RM structure the template does not declare cannot be written");
                }

                return AllowsUndeclaredTerminal(type.Logical, attribute) || HasQuantityMember(node, name)
                    ? Success(Leaf(path, steps, node, type, attribute, []))
                    : Failure(FhirConnectIssueCodes.UnsupportedConstruct,
                        "the template does not declare this RM attribute, and the builder writes only mandatory atomic members it does not declare");
            }
            else
            {
                var admitted = children.Where(child => child.IsAdmitted).ToList();
                var filled = admitted.Where(child => child.Node is not ArchetypeSlot).ToList();
                if (filled.Count == 0)
                {
                    if (admitted.Count != 0)
                    {
                        return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "the path reaches an archetype slot that the template does not fill");
                    }

                    return terminal && !attribute.IsContainer && !RmTypeRegistry.TryGet(attribute.RmTypeName, out _)
                        && declarations.Any(declaration => Upper(declaration.Existence) > 0 && declaration.Children.Count == 0)
                        ? Success(Leaf(path, steps, node, type, attribute, []))
                        : Failure(FhirConnectIssueCodes.TemplateConstraint, "the template admits nothing at this RM attribute");
                }

                if (filled.Any(child => child.Node is ArchetypeInternalRef))
                {
                    return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "a template internal reference is not followed by FHIR → openEHR targets");
                }

                if (terminal && !filled.Any(child => IsStructural(attribute, child.Node)))
                {
                    return attribute.IsContainer
                        ? Failure(FhirConnectIssueCodes.UnsupportedConstruct, "a list of data values is not written by a FHIR → openEHR target")
                        : Success(Leaf(path, steps, node, type, attribute, [.. filled.Select(child => child.Node)]));
                }

                if (filled.Count > 1)
                {
                    return Failure(FhirConnectIssueCodes.UnsupportedConstruct,
                        "the RM attribute has several template alternatives; a write below it must select one with a node id, or write the whole value");
                }

                chosen = filled[0];
            }

            if (!attribute.TryResolveValueType(chosen.Node.RmTypeName, out var logical)
                || type.Storage.FindAttribute(name) is not { } storageAttribute
                || !storageAttribute.TryResolveValueType(logical.Logical.RmName, out var storage))
            {
                return Failure(FhirConnectIssueCodes.TemplateConstraint, "the template type cannot be stored in this RM attribute");
            }

            var resolved = new RmValueTypeResolution(logical.Logical, storage.Storage);
            if (!resolved.Logical.Conforms("PATHABLE"))
            {
                return terminal
                    ? Success(Leaf(path, steps, node, type, attribute, [chosen.Node]))
                    : InsideValue(resolved.Logical, path, i + 1);
            }

            string? hint = null;
            if (resolved.Logical.IsAbstract)
            {
                // The builder resolves an abstract template node only by a hint; a point event is the event a FHIR instant
                // or date-time describes. An interval event needs a width and a math function no v0.1 mapping supplies.
                if (!resolved.Logical.Conforms("EVENT")
                    || !attribute.TryResolveValueType("POINT_EVENT", out var point)
                    || !storageAttribute.TryResolveValueType(point.Logical.RmName, out var pointStorage))
                {
                    return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "an abstract template node other than an event cannot be constructed");
                }

                resolved = new RmValueTypeResolution(point.Logical, pointStorage.Storage);
                hint = "POINT_EVENT";
            }

            steps.Add(new OpenEhrTargetStep(segment, chosen.Node, resolved, attribute, chosen.Declaration,
                Upper(chosen.Node.Occurrences) > 1 && chosen.Declaration.Cardinality is { } cardinality && Upper(cardinality.Interval) > 1,
                chosen.Discriminator, hint));
            node = chosen.Node;
            type = resolved;
        }

        return node is null
            ? Failure(FhirConnectIssueCodes.UnsupportedConstruct, "RM structure the template does not declare cannot be written")
            : Success(new OpenEhrTarget(path, OpenEhrTargetKind.Occurrence, steps.ToImmutable(), type.Logical.RmGenericName, node, type, null, [], null));
    }

    /// <summary>The upper bound of an interval; unbounded is <see cref="int.MaxValue"/>.</summary>
    internal static int Upper(Interval<int> interval) =>
        interval.Upper is { } upper ? Math.Max(0, interval.UpperIncluded ? upper : upper - 1) : int.MaxValue;

    /// <summary>The lower bound of an interval; unbounded is zero.</summary>
    internal static int Lower(Interval<int> interval) =>
        interval.Lower is { } lower ? Math.Max(0, interval.LowerIncluded ? lower : lower + 1) : 0;

    /// <summary>
    /// The RM attributes the composition builder sets itself: a locatable's identity and name, an entry's language and
    /// subject, and the composition and event-context fields taken from the construction context (mirrors the builder).
    /// </summary>
    internal static bool IsSetByConstruction(RmTypeInfo owner, string name) =>
        (owner.Conforms("LOCATABLE") && name is "name" or "archetype_node_id" or "archetype_details")
        || (owner.Conforms("COMPOSITION") && name is "language" or "territory" or "category" or "composer")
        || (owner.Conforms("ENTRY") && name is "language" or "subject")
        || (owner.Conforms("EVENT_CONTEXT") && name is "start_time" or "setting");

    /// <summary>
    /// Whether the builder writes <paramref name="attribute"/> when the template does not declare it: a mandatory scalar
    /// or atomic (non-pathable) RM member it does not set itself (mirrors the builder).
    /// </summary>
    internal static bool AllowsUndeclaredTerminal(RmTypeInfo owner, RmAttributeInfo attribute) =>
        !attribute.IsContainer && attribute.IsMandatory && !IsSetByConstruction(owner, attribute.Name)
        && (RmTypeRegistry.TryGet(attribute.RmTypeName, out var member)
            ? !member.Conforms("PATHABLE")
            : attribute.ElementClrType == typeof(string) || attribute.ElementClrType.IsValueType);

    /// <summary>
    /// Whether a <c>C_DV_QUANTITY</c> declares the scalar member in its list records rather than as an attribute; only
    /// presence counts, not a units row or a range (mirrors the builder).
    /// </summary>
    internal static bool HasQuantityMember(CObject? owner, string name) =>
        owner is CDvQuantity quantity && name switch
        {
            "units" => quantity.List.Count > 0,
            "magnitude" => quantity.List.Any(item => item.Magnitude is not null),
            "precision" => quantity.List.Any(item => item.Precision is not null),
            "units_system" => quantity.List.Any(item => item.UnitsSystem is not null),
            "units_display_name" => quantity.List.Any(item => item.UnitsDisplayName is not null),
            _ => false,
        };

    private static OpenEhrTarget Leaf(
        ArchetypePath path, ImmutableArray<OpenEhrTargetStep>.Builder steps, CObject owner, RmValueTypeResolution ownerType,
        RmAttributeInfo attribute, ImmutableArray<CObject> candidates) =>
        new(path, OpenEhrTargetKind.Leaf, steps.ToImmutable(), GenericName(attribute.RmTypeName), owner, ownerType, attribute, candidates, null);

    private static ManagedContextField? ManagedField(RmTypeInfo owner, string name, int index, ArchetypePath path)
    {
        if (index == 0 && owner.Conforms("COMPOSITION"))
        {
            return name switch
            {
                "composer" => ManagedContextField.Composer,
                "language" => ManagedContextField.Language,
                "territory" => ManagedContextField.Territory,
                "category" => ManagedContextField.Category,
                _ => null,
            };
        }

        // The composition's own context: COMPOSITION.context is single-valued, so /context is the only route to it.
        return index == 1 && owner.Conforms("EVENT_CONTEXT") && path.Segments[0].Attribute == "context"
            ? name switch
            {
                "start_time" => ManagedContextField.StartTime,
                "setting" => ManagedContextField.Setting,
                "health_care_facility" => ManagedContextField.HealthCareFacility,
                _ => null,
            }
            : null;
    }

    private static List<TemplateChild> Children(List<CAttribute> declarations)
    {
        var children = new List<TemplateChild>();
        foreach (var declaration in declarations)
        {
            foreach (var child in declaration.Children)
            {
                children.Add(new TemplateChild(child, declaration, children.Count,
                    Upper(child.Occurrences) > 0 && Upper(declaration.Existence) > 0));
            }
        }

        return children;
    }

    private static TemplateChild? Select(List<TemplateChild> matching, out OpenEhrTargetResolution? failure)
    {
        failure = null;
        if (matching.Any(child => child.Node is ArchetypeInternalRef))
        {
            failure = Failure(FhirConnectIssueCodes.UnsupportedConstruct, "a template internal reference is not followed by FHIR → openEHR targets");
            return null;
        }

        var filled = matching.Where(child => child.Node is not ArchetypeSlot).ToList();
        if (filled.Count == 0)
        {
            failure = Failure(FhirConnectIssueCodes.UnsupportedConstruct, "the path reaches an archetype slot that the template does not fill");
            return null;
        }

        if (filled.Count > 1)
        {
            failure = Failure(FhirConnectIssueCodes.UnsupportedConstruct, "several template nodes have the node id the path names; they cannot be told apart");
            return null;
        }

        return filled[0];
    }

    private static bool MatchesId(CObject node, string id) =>
        string.Equals(node is CArchetypeRoot root ? root.ArchetypeId : node.NodeId, id, StringComparison.Ordinal);

    private static bool IsStructural(RmAttributeInfo attribute, CObject node) =>
        attribute.TryResolveValueType(node.RmTypeName, out var resolution) && resolution.Logical.Conforms("PATHABLE");

    // A member inside a data value: name it precisely when it does not exist, otherwise refuse it, since values are written whole.
    private static OpenEhrTargetResolution InsideValue(RmTypeInfo value, ArchetypePath path, int start)
    {
        RmTypeInfo? type = value;
        for (var i = start; i < path.Segments.Length; i++)
        {
            if (type?.FindAttribute(path.Segments[i].Attribute!) is not { } member)
            {
                return Failure(FhirConnectIssueCodes.UnresolvedPath, "the path names an RM attribute that its owner does not have");
            }

            type = RmTypeRegistry.TryGet(member.RmTypeName, out var next) ? next : null;
        }

        return Failure(FhirConnectIssueCodes.UnsupportedConstruct, "a data value is written whole; a target cannot address a member inside it");
    }

    private static string GenericName(string rmTypeName) =>
        RmTypeRegistry.TryGet(rmTypeName, out var type) ? type.RmGenericName : rmTypeName;

    private static OpenEhrTargetResolution Success(OpenEhrTarget target) => OpenEhrTargetResolution.Success(target);

    private static OpenEhrTargetResolution Failure(string code, string message) => OpenEhrTargetResolution.Failure(code, message);

    private sealed record TemplateChild(CObject Node, CAttribute Declaration, int Discriminator, bool IsAdmitted);
}
