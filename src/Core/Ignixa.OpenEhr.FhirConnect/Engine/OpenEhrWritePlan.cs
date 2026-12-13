// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The openEHR side of one FHIR → openEHR conversion: resolves mapping targets, preflights each group of typed writes
/// before anything reaches the composition builder, and builds and validates one composition from the accepted groups.
/// </summary>
/// <remarks>
/// <para>
/// <b>Driving it.</b> The engine walk (11.9) resolves each mapping's absolute openEHR path with <see cref="Resolve"/>
/// (a target absent from the template and the RM is reported once per mapping position and yields null), enters an
/// <see cref="OpenEhrScope"/> frame for every FHIR match that drives an openEHR occurrence, and stages the values one
/// mapping occurrence produces as one atomic group with <see cref="Stage"/>. It then calls <see cref="Build"/> once.
/// </para>
/// <para>
/// <b>Preflight.</b> <see cref="Stage"/> accepts a group only if every write fits: its target takes a value, the value's
/// type selects exactly one template alternative and its populated members are admitted (<see cref="OpenEhrValueAdmission"/>),
/// every new occurrence fits its template and RM counts, and it does not contradict a value already staged at the same
/// singleton or managed field (identical values merge; otherwise the first is kept). A refused group stages nothing and
/// is reported once, positioned at its mapping and value-free, with fidelity Unmapped. Repeating template nodes are
/// keyed by the source occurrence that owns them, so distinct source occurrences never alias; singletons are never
/// keyed, and a singleton filled by one source occurrence refuses a competing one unless it only repeats values already
/// there (<see cref="OpenEhrScope"/>). <see cref="Build"/> then omits, again before
/// construction, every group whose occurrence lacks a mandatory RM member or a template-required member (an event
/// without its time, a history without its origin), repeating until nothing more is missing.
/// </para>
/// <para>
/// <b>Construction.</b> Managed fields mapped by an accepted group replace the caller's value in a copy of its
/// <see cref="ConstructionContext"/> (DECISION D4); the caller's context is never changed, and nothing implicit (locale,
/// time or identifier) is added. Accepted writes are replayed depth first: distinct template siblings in template
/// order, repeats of one node in source order, and on each occurrence first the write that carries the node's own type
/// hint (an event's time), so each builder hint resolves exactly one pending choice. A builder rejection, an RM rule
/// broken by the result, or any template validation finding is fatal: no composition is returned (DECISION D1). The
/// template is validated with value-set references checked lexically (<see cref="ValueSetMembershipPolicy.LexicalOnly"/>,
/// p7j-C001): this is the conformance of a conversion's output, not admission to a record, which stays fail-closed
/// without a membership provider.
/// </para>
/// <para>
/// <b>Bounds.</b> At most <see cref="MaxWrites"/> writes may be staged and <see cref="MaxOccurrences"/> occurrences
/// created per plan; the first group past either limit is refused with one <c>mapping-limit</c> issue for that limit,
/// and every later group that needs more silently. Owned by one conversion; not thread-safe; it holds staged values by
/// reference until <see cref="Build"/> copies them.
/// </para>
/// </remarks>
internal sealed class OpenEhrWritePlan
{
    /// <summary>The most openEHR occurrences (template nodes below the composition) one plan creates.</summary>
    public const int MaxOccurrences = 8_192;

    /// <summary>The most writes one plan accepts for staging, merged and refused ones included.</summary>
    public const int MaxWrites = 32_768;

    private static readonly TemplateValidationOptions ConversionValidation = new() { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly };

    private readonly OperationalTemplate _template;
    private readonly SourceDiagnostics _diagnostics;
    private readonly Dictionary<string, OpenEhrTargetResolution> _resolutions = new(StringComparer.Ordinal);
    private readonly HashSet<(string File, int Line, int Column, string MappingName, string Path)> _reported = [];
    private readonly Node _root = new(null, null, null, [], 0);
    private readonly List<Group> _groups = [];
    private readonly Dictionary<ManagedContextField, Managed> _managed = [];
    private int _occurrences;
    private int _writes;
    private int _sequence;
    private bool _writeLimitReported;
    private bool _occurrenceLimitReported;
    private bool _built;

    public OpenEhrWritePlan(OperationalTemplate template, SourceDiagnostics diagnostics)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(diagnostics);
        _template = template;
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// Resolves a mapping's absolute openEHR path (D3). When it cannot be written, reports one positioned, value-free
    /// issue per mapping position and path, and returns null; the mapping's contribution is then omitted.
    /// </summary>
    public OpenEhrTarget? Resolve(ArchetypePath path, SourceReadOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(origin);
        var resolution = Lookup(path);
        if (resolution.Target is null
            && _reported.Add((origin.Location.File, origin.Location.Line, origin.Location.Column, origin.MappingName, path.Text)))
        {
            _diagnostics.Add(FhirConnectIssueSeverity.Warning, resolution.Code!, resolution.Message!, null, Fidelity.Unmapped, origin, path.Text);
        }

        return resolution.Target;
    }

    /// <summary>
    /// Preflights and stages the writes of one mapping occurrence as one atomic group under <paramref name="scope"/>.
    /// </summary>
    /// <returns>True when the group is staged (writes identical to staged ones merge); false when it was refused and reported.</returns>
    /// <exception cref="InvalidOperationException">The plan was already built.</exception>
    public bool Stage(SourceReadOrigin origin, OpenEhrScope scope, IReadOnlyList<OpenEhrWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(writes);
        if (_built)
        {
            throw new InvalidOperationException("A write plan is built once; stage every write before building it.");
        }

        if (writes.Count == 0)
        {
            return true;
        }

        if (writes.Count > MaxWrites - _writes)
        {
            Limit(ref _writeLimitReported, origin, writes[0].Target, "the conversion stages more openEHR writes than allowed; this and later writes are not mapped");
            return false;
        }

        _writes += writes.Count;
        var staged = new List<Staged>(writes.Count);
        foreach (var write in writes)
        {
            if (Admit(write, scope, out var failure) is not { } admitted)
            {
                Refuse(origin, write.Target, failure.Code, failure.Message);
                return false;
            }

            staged.Add(admitted);
        }

        var created = new List<Node>();
        var claims = new List<(Node Node, string Claim)>();
        if (!Place(staged, created, claims, out var refusal, out var competing) || !Merge(staged, out refusal))
        {
            Rollback(created);
            Refuse(origin, refusal.Write.Target, refusal.Code, refusal.Message);
            return false;
        }

        if (competing is not null && staged.Any(write => !write.Merged))
        {
            Rollback(created);
            Refuse(origin, competing.Write.Target, FhirConnectIssueCodes.OpenEhrConflict,
                "another FHIR source occurrence already fills this openEHR singleton, and no aggregation rule merges them");
            return false;
        }

        if (created.Count > MaxOccurrences - _occurrences)
        {
            Rollback(created);
            Limit(ref _occurrenceLimitReported, origin, writes[0].Target,
                "the conversion creates more openEHR occurrences than allowed; this and later writes that need another occurrence are not mapped");
            return false;
        }

        _occurrences += created.Count;
        if (competing is null)
        {
            foreach (var (node, claim) in claims)
            {
                node.Claim = claim.Length > node.Claim!.Length ? claim : node.Claim;
            }
        }

        var group = new Group(origin, _groups.Count);
        _groups.Add(group);
        foreach (var write in staged)
        {
            // A merged write is one more producer of the value already staged: the value stays while any producer does.
            if (write.Merged)
            {
                if (write.MergedInto is Terminal existing && !existing.Producers.Contains(group))
                {
                    existing.Producers.Add(group);
                    group.Terminals.Add(existing);
                }
                else if (write.MergedInto is Managed managed && !managed.Producers.Contains(group))
                {
                    managed.Producers.Add(group);
                    group.Managed.Add(write.Write.Target.Managed!.Value);
                }

                continue;
            }

            if (write.Write.Target.Managed is { } field)
            {
                _managed[field] = new Managed(write.Write.Value, group);
                group.Managed.Add(field);
                continue;
            }

            var terminal = new Terminal(write.Node!, write.Attribute!, write.Selector!, write.Write.Value, write.Hint, group);
            write.Node!.Terminals[write.Attribute!] = terminal;
            group.Terminals.Add(terminal);
            for (var node = write.Node; node is not null; node = node.Parent)
            {
                node.Live++;
            }
        }

        return true;
    }

    /// <summary>
    /// Omits groups whose occurrences lack mandatory members, builds the composition from the remaining groups with the
    /// effective construction context, and validates it (see the type remarks). Call once.
    /// </summary>
    /// <returns>The composition, or null when the build or its validation failed; fatal issues then say why.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="InvalidOperationException">The plan was already built.</exception>
    public Composition? Build(ConstructionContext caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (_built)
        {
            throw new InvalidOperationException("A write plan is built once.");
        }

        _built = true;
        cancellationToken.ThrowIfCancellationRequested();
        Settle(caller);
        var context = Effective(caller);
        if (!CheckContext(context))
        {
            return null;
        }

        var builder = new CompositionBuilder(_template, context);
        Emit(builder, _root);
        var result = builder.Finalize();
        if (result.Composition is not { } composition)
        {
            foreach (var issue in result.Issues)
            {
                Fatal("the composition builder rejected the planned writes", issue.Path);
            }

            return null;
        }

        if (RmValidator.Validate(composition) is { Count: > 0 } broken)
        {
            foreach (var issue in broken)
            {
                Fatal($"the composition breaks the RM rule '{issue.Rule}'", null);
            }

            return null;
        }

        var findings = TemplateValidator.Validate(composition, _template, ConversionValidation, cancellationToken);
        foreach (var finding in findings)
        {
            Fatal($"the composition does not conform to its template ({finding.Code})", finding.Path);
        }

        return findings.Count == 0 ? composition : null;
    }

    // The RM invariant of ELEMENT (Is_null_valid): it has a null flavour exactly when it has no value.
    private static string? Exclusive(Node node, string attribute) =>
        node.Step?.Type.Logical.Conforms("ELEMENT") != true ? null
        : attribute switch
        {
            "value" => "null_flavour",
            "null_flavour" => "value",
            _ => null,
        };

    private static int CompareOrdinals(IReadOnlyList<int> left, IReadOnlyList<int> right)
    {
        for (var i = 0; i < Math.Min(left.Count, right.Count); i++)
        {
            if (left[i] != right[i])
            {
                return left[i].CompareTo(right[i]);
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    private static bool HasRoom(Node parent, OpenEhrTargetStep step)
    {
        var capacity = step.Member.IsContainer ? step.Member.CardinalityUpper ?? int.MaxValue : 1;
        return parent.Count(step.Attribute) < capacity
            && parent.Count(step.Constraint) < OpenEhrTarget.Upper(step.Constraint.Occurrences)
            && (step.Declaration.Cardinality is not { } cardinality || parent.Count(step.Declaration) < OpenEhrTarget.Upper(cardinality.Interval));
    }

    private static Type ManagedType(ManagedContextField field) => field switch
    {
        ManagedContextField.Composer => typeof(PartyProxy),
        ManagedContextField.Language or ManagedContextField.Territory => typeof(RmCodePhrase),
        ManagedContextField.Category or ManagedContextField.Setting => typeof(DvCodedText),
        ManagedContextField.StartTime => typeof(DvDateTime),
        _ => typeof(PartyIdentified),
    };

    private static void Rollback(List<Node> created)
    {
        for (var i = created.Count - 1; i >= 0; i--)
        {
            created[i].Parent!.Remove(created[i]);
        }
    }

    private OpenEhrTargetResolution Lookup(ArchetypePath path)
    {
        if (!_resolutions.TryGetValue(path.Text, out var resolution))
        {
            resolution = OpenEhrTarget.Resolve(_template, path);
            _resolutions.Add(path.Text, resolution);
        }

        return resolution;
    }

    private Staged? Admit(OpenEhrWrite write, OpenEhrScope scope, out (string Code, string Message) failure)
    {
        failure = default;
        var target = write.Target;
        if (target.Managed is { } field)
        {
            if (!ManagedType(field).IsInstanceOfType(write.Value) || !RmTypeRegistry.TryGetByClrType(write.Value.GetType(), out _))
            {
                failure = (FhirConnectIssueCodes.TemplateConstraint, "the value is not of the type this construction-context field holds");
                return null;
            }

            if (RmValidator.Validate(write.Value).Count != 0)
            {
                failure = (FhirConnectIssueCodes.TemplateConstraint, "the value breaks an RM rule of its type");
                return null;
            }

            return new Staged(write, null, null, null);
        }

        var leaf = target;
        if (target.Kind == OpenEhrTargetKind.Occurrence)
        {
            var member = target.OwnerType!.Logical.Conforms("ELEMENT") ? "value"
                : target.OwnerType.Logical.Conforms("EVENT") && write.Value is DvDateTime ? "time"
                : null;
            var resolution = member is null ? null
                : ArchetypePath.TryParse(target.Path.IsRoot ? "/" + member : target.Path.Text + "/" + member, out var memberPath) ? Lookup(memberPath)
                : OpenEhrTargetResolution.Failure(FhirConnectIssueCodes.UnsupportedConstruct, "the target path is too long to address its value");
            if (resolution?.Target is not { } resolved)
            {
                failure = resolution is null
                    ? (FhirConnectIssueCodes.TemplateConstraint, "a value cannot replace this structural openEHR node")
                    : (resolution.Code!, resolution.Message!);
                return null;
            }

            leaf = resolved;
        }

        if (OpenEhrValueAdmission.Check(leaf, write.Value, out var hint) is { } refused)
        {
            failure = refused;
            return null;
        }

        var route = leaf.Steps;
        var owners = new OpenEhrScope[route.Length];
        var keys = new string?[route.Length];
        for (var i = 0; i < route.Length; i++)
        {
            owners[i] = scope.Owner(route, i);
            keys[i] = route[i].Repeatable
                ? string.Create(CultureInfo.InvariantCulture, $"{route[i].Discriminator}|{owners[i].Identity}")
                : null;
        }

        // The leaf's own node-id predicate selects its template alternative; replay must send it too.
        var attribute = leaf.LeafAttribute!.Name;
        var selector = leaf.Path.Segments[^1].NodeId is { } nodeId ? $"{attribute}[{nodeId.Value}]" : attribute;
        return new Staged(write, leaf, hint, attribute) { Keys = keys, Owners = owners, Selector = selector };
    }

    private bool Place(List<Staged> staged, List<Node> created, List<(Node Node, string Claim)> claims, out Refusal refusal, out Staged? competing)
    {
        refusal = default;
        competing = null;
        foreach (var write in staged.Where(write => write.Leaf is not null))
        {
            var node = _root;
            var route = write.Leaf!.Steps;
            for (var i = 0; i < route.Length; i++)
            {
                var owner = write.Owners[i];
                if (node.Find(route[i], write.Keys[i]) is not { } child)
                {
                    if (!HasRoom(node, route[i]))
                    {
                        refusal = new Refusal(write.Write, FhirConnectIssueCodes.TemplateConstraint, "the template allows no further occurrence of this node here");
                        return false;
                    }

                    child = new Node(node, route[i], write.Keys[i], owner.Ordinals(), ++_sequence) { Claim = owner.Identity };
                    node.Add(child);
                    created.Add(child);
                }
                else if (!route[i].Repeatable && !child.Claim!.StartsWith(owner.Identity, StringComparison.Ordinal))
                {
                    // A singleton another source occurrence fills: a descendant of its owner refines the claim; a
                    // competing occurrence may only repeat values that are already there.
                    if (owner.Identity.StartsWith(child.Claim, StringComparison.Ordinal))
                    {
                        claims.Add((child, owner.Identity));
                    }
                    else
                    {
                        competing ??= write;
                    }
                }

                node = child;
            }

            write.Node = node;
        }

        return true;
    }

    private bool Merge(List<Staged> staged, out Refusal refusal)
    {
        refusal = default;
        for (var i = 0; i < staged.Count; i++)
        {
            var write = staged[i];
            object? existing = write.Write.Target.Managed is { } field
                ? _managed.GetValueOrDefault(field)?.Value
                : write.Node!.Terminals.GetValueOrDefault(write.Attribute!)?.Value;
            for (var j = 0; existing is null && j < i; j++)
            {
                if (!staged[j].Merged && (staged[j].Write.Target.Managed is { } other
                    ? other == write.Write.Target.Managed
                    : staged[j].Node == write.Node && staged[j].Attribute == write.Attribute))
                {
                    existing = staged[j].Write.Value;
                }
            }

            if (write.Node is { } element && Exclusive(element, write.Attribute!) is { } excluded
                && (element.Terminals.ContainsKey(excluded) || staged.Take(i).Any(earlier => earlier.Node == element && earlier.Attribute == excluded)))
            {
                refusal = new Refusal(write.Write, FhirConnectIssueCodes.OpenEhrConflict,
                    "an ELEMENT takes either a value or a null flavour, and the other is already mapped");
                return false;
            }

            if (existing is null)
            {
                continue;
            }

            if (!RmValueEquality.Equal(existing, write.Write.Value))
            {
                refusal = new Refusal(write.Write, FhirConnectIssueCodes.OpenEhrConflict,
                    "a different value is already mapped to this openEHR singleton; the first value is kept");
                return false;
            }

            write.Merged = true;
            write.MergedInto = write.Write.Target.Managed is { } mergedField
                ? _managed.GetValueOrDefault(mergedField)
                : write.Node!.Terminals.GetValueOrDefault(write.Attribute!);
        }

        return true;
    }

    private void Refuse(SourceReadOrigin origin, OpenEhrTarget target, string code, string message) =>
        _diagnostics.Add(FhirConnectIssueSeverity.Warning, code, message, null, Fidelity.Unmapped, origin, target.Path.Text);

    private void Limit(ref bool reported, SourceReadOrigin origin, OpenEhrTarget target, string message)
    {
        if (!reported)
        {
            reported = true;
            Refuse(origin, target, FhirConnectIssueCodes.MappingLimit, message);
        }
    }

    private void Fatal(string message, string? openEhrPath) =>
        _diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateConstraint, message, null, Fidelity.Unmapped, null, openEhrPath);

    // Omits, before construction, every group whose occurrence lacks a member the RM or the template requires. Omitting a
    // group can leave an ancestor without a member it needed, so affected ancestors are checked again until none lacks one.
    private void Settle(ConstructionContext caller)
    {
        var queue = new Queue<Node>();
        var queued = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        foreach (var node in _root.Descendants())
        {
            queued.Add(node);
            queue.Enqueue(node);
        }

        while (queue.TryDequeue(out var node))
        {
            queued.Remove(node);
            if (node.Live == 0 || Missing(node, caller) is not { } missing)
            {
                continue;
            }

            var groups = node.Descendants().Prepend(node)
                .SelectMany(member => member.Terminals.Values).Where(terminal => terminal.Live)
                .SelectMany(terminal => terminal.Producers).Where(group => !group.Dropped).Distinct().OrderBy(group => group.Sequence).ToList();
            foreach (var group in groups)
            {
                Drop(group, missing, queue, queued);
            }
        }
    }

    private void Drop(Group group, string missing, Queue<Node> queue, HashSet<Node> queued)
    {
        if (group.Dropped)
        {
            return;
        }

        group.Dropped = true;
        _diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.TemplateConstraint,
            "a mandatory member of an enclosing openEHR occurrence is never written, so this write cannot be constructed",
            null, Fidelity.Unmapped, group.Origin, missing);
        foreach (var terminal in group.Terminals.Where(terminal => terminal.Live && terminal.Producers.All(producer => producer.Dropped)))
        {
            terminal.Live = false;
            for (var node = terminal.Node; node.Parent is not null; node = node.Parent)
            {
                node.Live--;
                if (queued.Add(node))
                {
                    queue.Enqueue(node);
                }
            }
        }

        // A context member supplied only by this group's managed value is missing now: check the contexts again.
        if (group.Managed.Contains(ManagedContextField.HealthCareFacility) && !IsLive(ManagedContextField.HealthCareFacility))
        {
            foreach (var context in _root.Descendants().Where(node => node.Live > 0 && node.Step!.Type.Logical.Conforms("EVENT_CONTEXT")))
            {
                if (queued.Add(context))
                {
                    queue.Enqueue(context);
                }
            }
        }
    }

    // The first member the RM or the template requires of a live occurrence that no live write supplies, as a path.
    private string? Missing(Node node, ConstructionContext caller)
    {
        var step = node.Step!;
        var type = step.Type.Logical;
        foreach (var attribute in type.Attributes)
        {
            if (Supplied(type, attribute.Name, caller))
            {
                continue;
            }

            var count = node.LiveCount(attribute.Name);
            if ((attribute.IsMandatory && count == 0)
                || (attribute.IsContainer && count > 0 && attribute.CardinalityLower is { } lower && count < lower))
            {
                return node.Path + "/" + attribute.Name;
            }
        }

        foreach (var declaration in step.Constraint.Children)
        {
            var name = declaration.RmAttributeName;
            if (type.FindAttribute(name) is null || Supplied(type, name, caller))
            {
                continue;
            }

            var count = node.LiveCount(name);
            if (count == 0)
            {
                if (OpenEhrTarget.Lower(declaration.Existence) > 0)
                {
                    return node.Path + "/" + name;
                }

                continue;
            }

            if (declaration.Cardinality is { } cardinality && count < OpenEhrTarget.Lower(cardinality.Interval))
            {
                return node.Path + "/" + name;
            }

            // In an RM collection every declared child must occur at least as often as its template lower bound.
            if (type.FindAttribute(name)!.IsContainer
                && declaration.Children.FirstOrDefault(child => child is not ArchetypeSlot && OpenEhrTarget.Lower(child.Occurrences) > 0
                    && node.LiveCount(child) < OpenEhrTarget.Lower(child.Occurrences)) is { } required)
            {
                return node.Path + "/" + name + (required is CArchetypeRoot root ? $"[{root.ArchetypeId}]" : required.NodeId is { } id ? $"[{id}]" : string.Empty);
            }
        }

        // An abstract template node is resolved by the hint of a write on it that needs no hint of its own.
        return step.StructureHint is not null && !node.Terminals.Values.Any(terminal => terminal.Live && terminal.Hint is null) ? node.Path : null;
    }

    // Members the builder supplies itself, or takes from the effective construction context: the caller's, as replaced
    // by managed values that still have a live producer.
    private bool Supplied(RmTypeInfo type, string name, ConstructionContext caller) =>
        OpenEhrTarget.IsSetByConstruction(type, name)
        || (type.Conforms("ENTRY") && name == "encoding" && caller.DefaultEncoding is not null)
        || (type.Conforms("EVENT_CONTEXT") && name == "health_care_facility"
            && (caller.HealthCareFacility is not null || IsLive(ManagedContextField.HealthCareFacility)));

    private bool IsLive(ManagedContextField field) =>
        _managed.TryGetValue(field, out var managed) && managed.Producers.Any(producer => !producer.Dropped);

    private ConstructionContext Effective(ConstructionContext caller)
    {
        var context = caller;
        foreach (var (field, managed) in _managed.Where(entry => entry.Value.Producers.Any(producer => !producer.Dropped)).OrderBy(entry => entry.Key))
        {
            context = field switch
            {
                ManagedContextField.Composer => context with { Composer = (PartyProxy)managed.Value },
                ManagedContextField.Language => context with { Language = (RmCodePhrase)managed.Value },
                ManagedContextField.Territory => context with { Territory = (RmCodePhrase)managed.Value },
                ManagedContextField.Category => context with { Category = (DvCodedText)managed.Value },
                ManagedContextField.StartTime => context with { StartTime = (DvDateTime)managed.Value },
                ManagedContextField.Setting => context with { Setting = (DvCodedText)managed.Value },
                _ => context with { HealthCareFacility = (PartyIdentified)managed.Value },
            };
        }

        return context;
    }

    private bool CheckContext(ConstructionContext context)
    {
        (object? Value, string Path)[] required =
        [
            (context.Composer, "/composer"),
            (context.Subject, "/subject"),
            (context.Language, "/language"),
            (context.Territory, "/territory"),
            (context.Category, "/category"),
            (context.StartTime, "/context/start_time"),
            (context.Setting, "/context/setting"),
        ];
        var complete = true;
        foreach (var (_, path) in required.Where(field => field.Value is null))
        {
            complete = false;
            Fatal("the construction context lacks a required field, and no mapping supplies it", path);
        }

        if (string.IsNullOrWhiteSpace(context.TemplateId) || !string.Equals(context.TemplateId, _template.TemplateId, StringComparison.Ordinal))
        {
            complete = false;
            Fatal("the construction context names a different template", "/archetype_details/template_id");
        }

        return complete;
    }

    private void Emit(CompositionBuilder builder, Node node)
    {
        var type = node.Step?.Type.Logical;
        var structureHint = node.Step?.StructureHint;
        var terminals = node.Terminals.Values.Where(terminal => terminal.Live)
            .OrderBy(terminal => terminal.Hint is not null)
            .ThenBy(terminal => type is null ? 0 : IndexOf(type, terminal.Attribute));
        foreach (var terminal in terminals)
        {
            node.Handle ??= builder.Bind(ArchetypePath.Parse(node.Path.Length == 0 ? "/" : node.Path).Path!, node.BindKey);
            var hint = terminal.Hint;
            if (hint is null && structureHint is not null)
            {
                hint = structureHint;
                structureHint = null;
            }

            builder.SetValue(node.Handle, ArchetypePath.Parse(terminal.Selector).Path!, terminal.Value, hint);
        }

        var children = node.Children.Where(child => child.Live > 0).ToList();
        children.Sort((left, right) =>
        {
            var order = string.CompareOrdinal(left.Step!.Attribute, right.Step!.Attribute);
            order = order != 0 ? order : left.Step.Discriminator.CompareTo(right.Step.Discriminator);
            order = order != 0 ? order : CompareOrdinals(left.Ordinals, right.Ordinals);
            return order != 0 ? order : left.Sequence.CompareTo(right.Sequence);
        });
        foreach (var child in children)
        {
            Emit(builder, child);
        }

        static int IndexOf(RmTypeInfo type, string attribute)
        {
            for (var i = 0; i < type.Attributes.Count; i++)
            {
                if (type.Attributes[i].Name == attribute)
                {
                    return i;
                }
            }

            return int.MaxValue;
        }
    }

    /// <summary>One planned openEHR occurrence: a template node at a key under its parent occurrence.</summary>
    private sealed class Node
    {
        private readonly Dictionary<(CObject, string?), Node> _byKey = [];
        private readonly Dictionary<object, int> _counts = [];

        public Node(Node? parent, OpenEhrTargetStep? step, string? key, IReadOnlyList<int> ordinals, int sequence)
        {
            Parent = parent;
            Step = step;
            Key = key;
            Ordinals = ordinals;
            Sequence = sequence;
            Path = step is null ? string.Empty
                : parent!.Path + "/" + step.Attribute + (step.Segment.NodeId is { } id ? "[" + id.Value + "]" : string.Empty);
            BindKey = step is { Repeatable: true } ? new OccurrenceKey(key!, parent!.BindKey) : parent?.BindKey;
        }

        public Node? Parent { get; }

        public OpenEhrTargetStep? Step { get; }

        public string? Key { get; }

        /// <summary>The ordinals of the node's owner, outermost first; they order repeats of one template node.</summary>
        public IReadOnlyList<int> Ordinals { get; }

        public int Sequence { get; }

        /// <summary>The template path of the node, without positions; empty for the composition.</summary>
        public string Path { get; }

        /// <summary>The builder key chain: one key per repeating node on the route, innermost first.</summary>
        public OccurrenceKey? BindKey { get; }

        public List<Node> Children { get; } = [];

        public Dictionary<string, Terminal> Terminals { get; } = new(StringComparer.Ordinal);

        /// <summary>The live writes at or below this node; a node without any is not constructed.</summary>
        public int Live { get; set; }

        public OccurrenceHandle? Handle { get; set; }

        /// <summary>
        /// The identity of the source occurrence that fills a singleton: its first owner, refined by later owners that
        /// descend from it (see <see cref="OpenEhrScope"/>).
        /// </summary>
        public string? Claim { get; set; }

        public Node? Find(OpenEhrTargetStep step, string? key) => _byKey.GetValueOrDefault((step.Constraint, key));

        /// <summary>The children under an attribute name, a template node or a template attribute declaration.</summary>
        public int Count(object group) => _counts.GetValueOrDefault(group);

        public void Add(Node child)
        {
            var step = child.Step!;
            Children.Add(child);
            _byKey.Add((step.Constraint, child.Key), child);
            Adjust(child, +1);
        }

        public void Remove(Node child)
        {
            Children.Remove(child);
            _byKey.Remove((child.Step!.Constraint, child.Key));
            Adjust(child, -1);
        }

        public int LiveCount(string attribute) =>
            Children.Count(child => child.Live > 0 && child.Step!.Attribute == attribute)
            + (Terminals.TryGetValue(attribute, out var terminal) && terminal.Live ? 1 : 0);

        public int LiveCount(CObject constraint) => Children.Count(child => child.Live > 0 && ReferenceEquals(child.Step!.Constraint, constraint));

        public IEnumerable<Node> Descendants()
        {
            var pending = new Stack<Node>(Children);
            while (pending.TryPop(out var node))
            {
                yield return node;
                foreach (var child in node.Children)
                {
                    pending.Push(child);
                }
            }
        }

        private void Adjust(Node child, int delta)
        {
            var step = child.Step!;
            foreach (var group in new object[] { step.Attribute, step.Constraint, step.Declaration })
            {
                _counts[group] = _counts.GetValueOrDefault(group) + delta;
            }
        }
    }

    /// <summary>One staged value at an RM attribute of an occurrence; it lives while any group producing it does.</summary>
    private sealed class Terminal(Node node, string attribute, string selector, object value, string? hint, Group group)
    {
        public Node Node { get; } = node;

        public string Attribute { get; } = attribute;

        /// <summary>The relative path replayed to the builder: the attribute with the node id that selected its template alternative, if any.</summary>
        public string Selector { get; } = selector;

        public object Value { get; } = value;

        public string? Hint { get; } = hint;

        /// <summary>The groups that staged this value, the first and every one merged into it.</summary>
        public List<Group> Producers { get; } = [group];

        public bool Live { get; set; } = true;
    }

    /// <summary>The accepted writes of one mapping occurrence, omitted together.</summary>
    private sealed class Group(SourceReadOrigin origin, int sequence)
    {
        public SourceReadOrigin Origin { get; } = origin;

        public int Sequence { get; } = sequence;

        public List<Terminal> Terminals { get; } = [];

        /// <summary>The construction-context fields this group produced a value for.</summary>
        public List<ManagedContextField> Managed { get; } = [];

        public bool Dropped { get; set; }
    }

    /// <summary>A mapped construction-context value; it applies while any group producing it does.</summary>
    private sealed class Managed(object value, Group group)
    {
        public object Value { get; } = value;

        public List<Group> Producers { get; } = [group];
    }

    private sealed class Staged(OpenEhrWrite write, OpenEhrTarget? leaf, string? hint, string? attribute)
    {
        public OpenEhrWrite Write { get; } = write;

        /// <summary>The leaf written; null for a managed field.</summary>
        public OpenEhrTarget? Leaf { get; } = leaf;

        public string? Hint { get; } = hint;

        public string? Attribute { get; } = attribute;

        public string? Selector { get; init; }

        public string?[] Keys { get; init; } = [];

        /// <summary>The owner of each step of the route (see <see cref="OpenEhrScope"/>).</summary>
        public OpenEhrScope[] Owners { get; init; } = [];

        public Node? Node { get; set; }

        public bool Merged { get; set; }

        /// <summary>The staged <see cref="Terminal"/> or <see cref="Managed"/> value a merged write repeats; null when it repeats one of its own group.</summary>
        public object? MergedInto { get; set; }
    }

    private readonly record struct Refusal(OpenEhrWrite Write, string Code, string Message);
}
