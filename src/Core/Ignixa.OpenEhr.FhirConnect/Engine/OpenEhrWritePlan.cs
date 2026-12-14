// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

// Why a write was refused (F130 category), its issue code and its fixed, value-free message.
using PlanFailure = (Ignixa.OpenEhr.FhirConnect.FhirConnectIssueCategory Category, string Code, string Message);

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
/// mapping occurrence produces as one atomic group with <see cref="Stage"/>, marking each value it converted from FHIR
/// as projectable (<see cref="OpenEhrWrite.Projectable"/>). It then calls <see cref="Build"/> once.
/// </para>
/// <para>
/// <b>Preflight.</b> <see cref="Stage"/> accepts a group only if every write fits: its target takes a value, the value's
/// type selects exactly one template alternative and its populated members are admitted (<see cref="OpenEhrValueAdmission"/>),
/// every new occurrence fits its template and RM counts, and it does not contradict a value already staged at the same
/// singleton or managed field (identical values merge; otherwise the first is kept). A projectable value is admitted
/// without the optional members its constraint does not declare (DECISION p11-value-projection); each dropped member
/// is reported (<c>undeclared-member</c>, Lossy) only if its group survives settlement and the composition is returned
/// (see <see cref="Build"/>). A refused group stages nothing and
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
/// <b>Bounds.</b> At most <see cref="MaxWrites"/> writes may be staged, <see cref="MaxOccurrences"/> occurrences
/// created (charged before each is allocated) and <see cref="MaxWork"/> planning steps spent per plan. The first group
/// past a limit is refused with one <c>mapping-limit</c> issue for it; a spent write or work budget then refuses every
/// later group silently, and a spent occurrence budget every later group that needs another occurrence. Settling
/// before construction has its own <see cref="MaxWork"/>; spending it is a fatal <c>mapping-limit</c>. Caller values
/// spend the remaining value-admission budget before copying; failure there is fatal too. Owned by one conversion;
/// not thread-safe; it holds staged values by reference until <see cref="Build"/> copies them.
/// </para>
/// </remarks>
internal sealed class OpenEhrWritePlan
{
    /// <summary>The most openEHR occurrences (template nodes below the composition) one plan creates.</summary>
    public const int MaxOccurrences = 8_192;

    /// <summary>The most writes one plan accepts for staging, merged and refused ones included.</summary>
    public const int MaxWrites = 32_768;

    /// <summary>
    /// The most planning steps one plan spends staging and admitting caller values (expanded value objects, populated
    /// members, route steps times scope frames, equality pairs, text and merge credits), and again, separately,
    /// settling mandatory members before construction.
    /// </summary>
    public const int MaxWork = 1_048_576;

    /// <summary>
    /// The most path nodes the dropped-member records of one conversion keep until the build (each record counts its
    /// depth; a node is a parent reference, a shared attribute name and a position, about 40 bytes, so the records stay
    /// well under a megabyte). Drops past it are counted, not kept: the issue list can show at most
    /// <see cref="SourceLimits.MaxIssues"/> issues anyway, and its summary still counts the rest.
    /// </summary>
    public const int MaxRetainedDropNodes = 16_384;

    // The code template validation gives its last finding when its findings' text exceeds its diagnostic budget
    // (Ignixa.OpenEhr.Templates, DiagnosticBudget); it is not public there.
    private const string ValidatorDiagnosticLimit = "diagnostic-limit";
    private const string ValidatorDiagnosticLimitMessage = "template validation found more than its diagnostic limit lets it list; the composition does not conform to its template";

    private static readonly TemplateValidationOptions ConversionValidation = new() { ValueSetMembershipPolicy = ValueSetMembershipPolicy.LexicalOnly };

    private readonly OperationalTemplate _template;
    private readonly SourceDiagnostics _diagnostics;
    private readonly Dictionary<string, OpenEhrTargetResolution> _resolutions = new(StringComparer.Ordinal);
    private readonly HashSet<(string File, int Line, int Column, string MappingName, string Path)> _reported = [];
    private readonly Node _root = new(null, null, null, [], 0);

    // The claim on COMPOSITION.context when the template declares no node for it: the RM singleton is still one context.
    private readonly Node _rmContext = new(null, null, null, [], 0);
    private readonly List<Group> _groups = [];
    private readonly Dictionary<ManagedContextField, Terminal> _managed = [];
    private int _occurrences;
    private int _writes;
    private int _sequence;
    private bool _writesExhausted;
    private bool _workExhausted;
    private bool _occurrenceLimitReported;
    private long _work;
    private const string WorkExhausted = "the conversion spends more planning work than allowed on openEHR writes; this and later writes are not mapped";
    private const string UndeclaredMemberDropped = "the template does not declare this optional RM member of the value at its target, so the member is dropped and the rest of the value is kept";

    private long _buildWork;

    // Path nodes kept by the dropped-member records of staged groups (see MaxRetainedDropNodes).
    private int _retainedDropNodes;
    private int _materializedDropPaths;

    /// <summary>The path nodes the dropped-member records of staged groups keep (at most <see cref="MaxRetainedDropNodes"/>).</summary>
    internal int RetainedDropNodes => _retainedDropNodes;

    /// <summary>
    /// The absolute dropped-member paths built so far (see <see cref="DropPath"/>): none while staging, and at the build
    /// only one per drop the issue list can still show.
    /// </summary>
    internal int MaterializedDropPaths => _materializedDropPaths;

    /// <summary>The planning steps spent on staging and caller values (see <see cref="MaxWork"/>).</summary>
    internal long Work => _work;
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
            _diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Configuration, resolution.Code!, resolution.Message!, null, Fidelity.Unmapped, origin, path.Text);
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

        // Spent write and work budgets stay spent: every later group is refused, as the source reader does.
        if (_writesExhausted || _workExhausted)
        {
            return false;
        }

        if (writes.Count > MaxWrites - _writes)
        {
            _writesExhausted = true;
            Refuse(origin, writes[0].Target, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit, "the conversion stages more openEHR writes than allowed; this and later writes are not mapped");
            return false;
        }

        _writes += writes.Count;
        var staged = new List<Staged>(writes.Count);

        // The group's projections share what is left of the conversion's allowance for dropped-member records; it is
        // spent only if the group commits.
        var dropNodes = 0;
        foreach (var write in writes)
        {
            if (Admit(write, scope, MaxRetainedDropNodes - _retainedDropNodes - dropNodes, out var failure, out var failureAt) is not { } admitted)
            {
                Refuse(origin, failureAt ?? write.Target.Path.Text, failure.Category, failure.Code, failure.Message);
                return false;
            }

            dropNodes += admitted.Drops?.RetainedNodes ?? 0;
            staged.Add(admitted);
        }

        var created = new List<Node>();
        var claims = new List<(Node Node, string Claim)>();
        if (!Place(staged, created, claims, out var refusal, out var competing) || !Merge(staged, out refusal))
        {
            Rollback(created);
            if (refusal.Code == FhirConnectIssueCodes.MappingLimit && !_workExhausted)
            {
                Limit(ref _occurrenceLimitReported, origin, refusal.Write.Target, refusal.Message);
            }
            else
            {
                Refuse(origin, refusal.Write.Target, refusal.Category, refusal.Code, refusal.Message);
            }

            return false;
        }

        if (competing is not null && staged.Any(write => !write.Merged))
        {
            Rollback(created);
            Refuse(origin, competing.Write.Target, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.OpenEhrConflict,
                "another FHIR source occurrence already fills this openEHR singleton, and no aggregation rule merges them");
            return false;
        }

        // Every charge of the group is settled before anything commits: crediting merged producers is the last one.
        if (!Charge(staged.Count(write => write.Merged), out var exhausted))
        {
            Rollback(created);
            Refuse(origin, writes[0].Target, exhausted.Category, exhausted.Code, exhausted.Message);
            return false;
        }

        _occurrences += created.Count;
        if (competing is null)
        {
            foreach (var (node, claim) in claims)
            {
                node.Claim = node.Claim is null || claim.Length > node.Claim.Length ? claim : node.Claim;
            }
        }

        var group = new Group(origin, _groups.Count);
        _groups.Add(group);

        // Values this group already counts as a producer of: two merged writes of one group to one value credit it once.
        var credited = new HashSet<Terminal>();
        foreach (var write in staged)
        {
            // A merged write is one more producer of the value already staged: the value stays while any producer does.
            if (write.Merged)
            {
                if (write.MergedInto is { } existing && credited.Add(existing))
                {
                    existing.Producers.Add(group);
                    existing.LiveProducers++;
                    group.Terminals.Add(existing);
                }
                continue;
            }

            var terminal = new Terminal(write.Node!, write.Attribute, write.Selector, write.Write.Value, write.Hint, group) { SourceIdentity = write.Write.SourceIdentity };
            write.Node!.Terminals.Add(write.Attribute, terminal);
            if (write.Write.Target.Managed is { } field)
            {
                _managed.Add(field, terminal);
            }

            group.Terminals.Add(terminal);
            for (var node = write.Node; node.Parent is not null; node = node.Parent)
            {
                node.AddLive(1);
            }
        }

        // A projection's drops wait for the build: settlement may still omit this group, and a value that is not in the
        // returned composition kept nothing of itself. Only the compact records are held, with the write's leaf path once.
        _retainedDropNodes += dropNodes;
        foreach (var write in staged)
        {
            if (write.Drops is { Count: > 0 } drops)
            {
                group.Projections.Add(new HeldDrops(write.Write.FhirPath, write.LeafPath!, drops));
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
        if (!Settle(caller))
        {
            Fatal(FhirConnectIssueCategory.Limit, "the conversion spends more planning work than allowed settling its openEHR writes", null, FhirConnectIssueCodes.MappingLimit);
            return null;
        }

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
                Fatal(FhirConnectIssueCategory.SourceData, "the composition builder rejected the planned writes", issue.Path);
            }

            return null;
        }

        if (RmValidator.Validate(composition) is { Count: > 0 } broken)
        {
            foreach (var issue in broken)
            {
                Fatal(FhirConnectIssueCategory.SourceData, $"the composition breaks the RM rule '{issue.Rule}'", null);
            }

            return null;
        }

        var findings = TemplateValidator.Validate(composition, _template, ConversionValidation, cancellationToken);
        foreach (var finding in findings)
        {
            if (finding.Code == ValidatorDiagnosticLimit)
            {
                // Not a finding about the composition: the validator listed as many as its text budget allows.
                Fatal(FhirConnectIssueCategory.Limit, ValidatorDiagnosticLimitMessage, null);
                continue;
            }

            // Includes the validator's unsupported-constraint, which is either an OPT constraint it cannot evaluate or its
            // own work budget; Templates gives both one code, so they cannot be told apart here (F130 residual).
            Fatal(FhirConnectIssueCategory.SourceData, $"the composition does not conform to its template ({finding.Code})", finding.Path);
        }

        if (findings.Count != 0)
        {
            return null;
        }

        // Only now is every surviving group's value in the result: report what their projections dropped. A path is built
        // only for a kept record the issue list can still show; every other drop is counted by the list's summary.
        var surviving = _groups.Where(group => !group.Dropped).SelectMany(group => group.Projections.Select(held => (group, held))).ToList();
        foreach (var (group, held) in surviving)
        {
            foreach (var member in held.Drops.Retained)
            {
                if (_diagnostics.CanList)
                {
                    _diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UndeclaredMember, UndeclaredMemberDropped, held.FhirPath, Fidelity.Lossy, group.Origin,
                        DropPath(held, member));
                }
                else
                {
                    _diagnostics.CountUnlisted(Fidelity.Lossy);
                }
            }
        }

        if (surviving.Any(entry => entry.held.Drops.Count > entry.held.Drops.Retained.Count))
        {
            _diagnostics.CountUnlisted(Fidelity.Lossy);
        }

        return composition;
    }

    // Whether one occurrence could satisfy more than one of the attribute's alternatives: an anonymous alternative (no
    // node id) or two alternatives with the same node or archetype id. Exact per-alternative counts are then not the
    // validator's assignment, so the planner does not prune on them.
    private static bool CanOverlap(CAttribute declaration)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in declaration.Children.Where(child => child is not ArchetypeSlot))
        {
            var id = child is CArchetypeRoot root ? root.ArchetypeId : child.NodeId;
            if (string.IsNullOrEmpty(id) || !ids.Add(id))
            {
                return true;
            }
        }

        return false;
    }

    // The RM invariants of ELEMENT (openehr_rm_1.1.0): it is null exactly when it has no value; it has a null flavour
    // exactly when it is null; and a null reason implies it is null. So a value excludes a null flavour and a null
    // reason, and each of those excludes a value.
    private static string[] Exclusive(Node node, string attribute) =>
        node.Step?.Type.Logical.Conforms("ELEMENT") != true ? []
        : attribute switch
        {
            "value" => ["null_flavour", "null_reason"],
            "null_flavour" or "null_reason" => ["value"],
            _ => [],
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

    // failureAt: the openEHR path a refusal is about when it is a member of the value rather than the target itself.
    // dropRecordNodes: the path nodes this write's projection may keep as dropped-member records (see MaxRetainedDropNodes).
    private Staged? Admit(OpenEhrWrite write, OpenEhrScope scope, int dropRecordNodes, out PlanFailure failure, out string? failureAt)
    {
        failure = default;
        failureAt = null;
        var target = write.Target;
        if (target.Managed is { } field)
        {
            if (!ManagedType(field).IsInstanceOfType(write.Value) || !RmTypeRegistry.TryGetByClrType(write.Value.GetType(), out _))
            {
                failure = (FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "the value is not of the type this construction-context field holds");
                return null;
            }

            // Pay for the expanded tree before RM validation, which only visits distinct objects.
            if (OpenEhrValueAdmission.Measure(write.Value, Charge) is { } finding)
            {
                failure = Of(FhirConnectIssueCategory.SourceData, finding);
                return null;
            }

            if (RmValidator.Validate(write.Value).Count != 0)
            {
                failure = (FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "the value breaks an RM rule of its type");
                return null;
            }

            // A field of the composition's own context belongs to that context occurrence, so it is claimed like any
            // singleton on a route; the caller's fallback values are not claims. COMPOSITION.context is an RM singleton,
            // so without a template node for it the same claim is kept on a synthetic occurrence below the root.
            if (field is ManagedContextField.StartTime or ManagedContextField.Setting or ManagedContextField.HealthCareFacility)
            {
                if (!target.Steps.IsEmpty)
                {
                    if (!Charge(1 + ((long)target.Steps.Length * (scope.Depth + 1)), out failure))
                    {
                        return null;
                    }

                    var (contextKeys, contextOwners) = Keys(target.Steps, scope);
                    return new Staged(write, target.LeafAttribute!.Name) { Route = target.Steps, Keys = contextKeys, Owners = contextOwners };
                }

                return Charge(1 + scope.Depth, out failure)
                    ? new Staged(write, target.LeafAttribute!.Name) { RmContextOwner = scope.OwnerOfRoot() }
                    : null;
            }

            return new Staged(write, target.LeafAttribute!.Name);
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
                    ? (FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.TemplateConstraint, "a value cannot replace this structural openEHR node")
                    : (FhirConnectIssueCategory.Configuration, resolution.Code!, resolution.Message!);
                return null;
            }

            leaf = resolved;
        }

        var dropped = write.Projectable ? new ProjectionDrops(dropRecordNodes) : null;
        if (OpenEhrValueAdmission.Check(leaf, write.Value, Charge, dropped, out var hint, out var admitted, out var refusedAt) is { } refused)
        {
            failure = Of(FhirConnectIssueCategory.SourceData, refused);
            failureAt = refusedAt is null ? null : leaf.Path.Text + "/" + refusedAt;
            return null;
        }

        var route = leaf.Steps;

        // Finding each step's owner walks the scope's frames; building its key copies the owner's identity.
        if (!Charge(1 + ((long)route.Length * (scope.Depth + 1)), out failure))
        {
            return null;
        }

        var (keys, owners) = Keys(route, scope);

        // The leaf's own node-id predicate selects its template alternative; replay must send it too.
        var attribute = leaf.LeafAttribute!.Name;
        var selector = leaf.Path.Segments[^1].NodeId is { } nodeId ? $"{attribute}[{nodeId.Value}]" : attribute;
        return new Staged(ReferenceEquals(admitted, write.Value) ? write : write with { Value = admitted }, attribute)
        {
            Route = route, Keys = keys, Owners = owners, Selector = selector, Hint = hint,
            Drops = dropped, LeafPath = dropped is null ? null : leaf.Path.Text,
        };
    }

    // Charges planning work before it is done; past MaxWork nothing is charged and the write is refused with mapping-limit.
    private bool Charge(long units, out PlanFailure failure)
    {
        var fits = Charge(units);
        failure = fits ? default : (FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit, WorkExhausted);
        return fits;
    }

    private bool Charge(long units)
    {
        if (units > MaxWork - _work)
        {
            _workExhausted = true;
            return false;
        }

        _work += units;
        return true;
    }

    // Each step's owner (see OpenEhrScope), and the occurrence key of each repeating step.
    private static (string?[] Keys, OpenEhrScope[] Owners) Keys(ImmutableArray<OpenEhrTargetStep> route, OpenEhrScope scope)
    {
        var owners = new OpenEhrScope[route.Length];
        var keys = new string?[route.Length];
        for (var i = 0; i < route.Length; i++)
        {
            owners[i] = scope.Owner(route, i);
            keys[i] = route[i].Repeatable
                ? string.Create(CultureInfo.InvariantCulture, $"{route[i].Discriminator}|{owners[i].Identity}")
                : null;
        }

        return (keys, owners);
    }

    private bool Place(List<Staged> staged, List<Node> created, List<(Node Node, string Claim)> claims, out Refusal refusal, out Staged? competing)
    {
        refusal = default;
        competing = null;
        foreach (var write in staged)
        {
            var node = write.RmContextOwner is null ? _root : _rmContext;
            var route = write.Route;
            for (var i = 0; i < route.Length; i++)
            {
                var owner = write.Owners[i];
                if (node.Find(route[i], write.Keys[i]) is not { } child)
                {
                    // Charged before the node exists: the occurrence budget bounds allocation, not just what is kept.
                    if (_occurrences + created.Count >= MaxOccurrences)
                    {
                        refusal = new Refusal(write.Write, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit,
                            "the conversion creates more openEHR occurrences than allowed; this and later writes that need another occurrence are not mapped");
                        return false;
                    }

                    if (!HasRoom(node, route[i]))
                    {
                        refusal = new Refusal(write.Write, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint, "the template allows no further occurrence of this node here");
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

        foreach (var write in staged.Where(write => write.RmContextOwner is not null))
        {
            var owner = write.RmContextOwner!.Identity;
            if (_rmContext.Claim is not { } claim || owner.StartsWith(claim, StringComparison.Ordinal))
            {
                claims.Add((_rmContext, owner));
            }
            else if (!claim.StartsWith(owner, StringComparison.Ordinal))
            {
                competing ??= write;
            }
        }

        return true;
    }

    private bool Merge(List<Staged> staged, out Refusal refusal)
    {
        refusal = default;

        var first = new Dictionary<(Node Owner, string Attribute), Staged>();
        foreach (var write in staged)
        {
            var node = write.Node!;
            var destination = (node, write.Attribute);
            var committed = node.Terminals.GetValueOrDefault(write.Attribute);
            var existing = committed?.Value ?? first.GetValueOrDefault(destination)?.Write.Value;
            var existingIdentity = committed is not null ? committed.SourceIdentity : first.GetValueOrDefault(destination)?.Write.SourceIdentity;

            if (Exclusive(node, write.Attribute).Any(excluded => node.Terminals.ContainsKey(excluded) || first.ContainsKey((node, excluded))))
            {
                refusal = new Refusal(write.Write, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.OpenEhrConflict,
                    "an ELEMENT takes either a value or a null flavour (with an optional null reason), and the other is already mapped");
                return false;
            }

            if (existing is null)
            {
                first.Add(destination, write);
                continue;
            }

            // An equal value that names a different source entity (two parties sharing a normalized id) is not the same value.
            if (!Equals(existingIdentity, write.Write.SourceIdentity))
            {
                refusal = new Refusal(write.Write, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.OpenEhrConflict,
                    "a value naming a different FHIR resource is already mapped to this openEHR singleton; the first value is kept");
                return false;
            }

            if (!RmValueEquality.Equal(existing, write.Write.Value, ChargeComparison))
            {
                refusal = _workExhausted ? new Refusal(write.Write, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit, WorkExhausted)
                    : new Refusal(write.Write, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.OpenEhrConflict,
                        "a different value is already mapped to this openEHR singleton; the first value is kept");
                return false;
            }

            write.Merged = true;
            write.MergedInto = committed;
        }

        return true;

        bool ChargeComparison(int units) => Charge(units, out _);
    }

    // The absolute openEHR path of one dropped member. Built only here, at the build and only for a drop the issue list can
    // still show, so staging holds compact records, never a path per drop (MaterializedDropPaths counts what is built).
    private string DropPath(HeldDrops held, MemberPath member)
    {
        _materializedDropPaths++;
        return held.LeafPath + "/" + member;
    }

    private void Refuse(SourceReadOrigin origin, OpenEhrTarget target, FhirConnectIssueCategory category, string code, string message) =>
        Refuse(origin, target.Path.Text, category, code, message);

    private void Refuse(SourceReadOrigin origin, string openEhrPath, FhirConnectIssueCategory category, string code, string message) =>
        _diagnostics.Add(FhirConnectIssueSeverity.Warning, category, code, message, null, Fidelity.Unmapped, origin, openEhrPath);

    private void Limit(ref bool reported, SourceReadOrigin origin, OpenEhrTarget target, string message)
    {
        if (!reported)
        {
            reported = true;
            Refuse(origin, target, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit, message);
        }
    }

    private void Fatal(FhirConnectIssueCategory category, string message, string? openEhrPath, string code = FhirConnectIssueCodes.TemplateConstraint) =>
        _diagnostics.Add(FhirConnectIssueSeverity.Fatal, category, code, message, null, Fidelity.Unmapped, null, openEhrPath);

    // A value admission finding as a plan failure: its only outcome that is not about the value is its own work or
    // nesting limit.
    private static PlanFailure Of(FhirConnectIssueCategory category, (string Code, string Message) finding) =>
        (finding.Code == FhirConnectIssueCodes.MappingLimit ? FhirConnectIssueCategory.Limit : category, finding.Code, finding.Message);

    // Omits, before construction, every group whose occurrence lacks a member the RM or the template requires. Omitting a
    // group can leave an ancestor without a member it needed, so affected ancestors are checked again until none lacks one.
    // Its work is metered by a budget of its own (MaxWork): false when that ran out before the plan settled.
    private bool Settle(ConstructionContext caller)
    {
        var queue = new Queue<Node>();
        var queued = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        foreach (var node in _root.Descendants())
        {
            queued.Add(node);
            queue.Enqueue(node);
        }

        _buildWork = queue.Count;
        while (queue.TryDequeue(out var node))
        {
            queued.Remove(node);
            var step = node.Step!;
            _buildWork += 1 + step.Type.Logical.Attributes.Count + step.Constraint.Children.Sum(declaration => 1 + declaration.Children.Count);
            if (_buildWork > MaxWork)
            {
                return false;
            }

            if (node.Live == 0 || Missing(node, caller) is not { } missing)
            {
                continue;
            }

            var members = node.Descendants().Prepend(node).ToList();
            var groups = members
                .SelectMany(member => member.Terminals.Values).Where(terminal => terminal.Live)
                .SelectMany(terminal => terminal.Producers).Where(group => !group.Dropped).Distinct().OrderBy(group => group.Sequence).ToList();
            _buildWork += members.Count + groups.Count;
            foreach (var group in groups)
            {
                Drop(group, missing, queue, queued);
            }
        }

        return _buildWork <= MaxWork;
    }

    private void Drop(Group group, string missing, Queue<Node> queue, HashSet<Node> queued)
    {
        if (group.Dropped)
        {
            return;
        }

        group.Dropped = true;
        _diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.TemplateConstraint,
            "a mandatory member of an enclosing openEHR occurrence is never written, so this write cannot be constructed",
            null, Fidelity.Unmapped, group.Origin, missing);
        foreach (var terminal in group.Terminals.Where(terminal => terminal.Live && --terminal.LiveProducers == 0))
        {
            terminal.Live = false;
            for (var node = terminal.Node; node.Parent is not null; node = node.Parent)
            {
                _buildWork++;
                node.AddLive(-1);
                if (queued.Add(node))
                {
                    queue.Enqueue(node);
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

            // In an RM collection every declared child must occur at least as often as its template lower bound. Count
            // only alternatives that cannot match one another's occurrences; with an anonymous or repeated node id the
            // validator may assign an occurrence to another alternative, so it decides (still fail closed).
            if (type.FindAttribute(name)!.IsContainer && !CanOverlap(declaration)
                && declaration.Children.FirstOrDefault(child => child is not ArchetypeSlot && OpenEhrTarget.Lower(child.Occurrences) > 0
                    && node.LiveCount(child) < OpenEhrTarget.Lower(child.Occurrences)) is { } required)
            {
                return node.Path + "/" + name + (required is CArchetypeRoot root ? $"[{root.ArchetypeId}]" : required.NodeId is { } id ? $"[{id}]" : string.Empty);
            }
        }

        // A null ELEMENT (no value, perhaps a null reason) must say why with a null flavour (Inv_null_flavour_indicated).
        if (type.Conforms("ELEMENT") && node.LiveCount("value") == 0 && node.LiveCount("null_flavour") == 0)
        {
            return node.Path + "/null_flavour";
        }

        // An abstract template node is resolved by the hint of a write on it that needs no hint of its own.
        return step.StructureHint is not null && !node.Terminals.Values.Any(terminal => terminal.Live && terminal.Hint is null) ? node.Path : null;
    }

    // Managed terminals count through LiveCount like other mapped fields; the caller can also supply a facility.
    private static bool Supplied(RmTypeInfo type, string name, ConstructionContext caller) =>
        OpenEhrTarget.IsSetByConstruction(type, name)
        || (type.Conforms("ENTRY") && name == "encoding" && caller.DefaultEncoding is not null)
        || (type.Conforms("EVENT_CONTEXT") && name == "health_care_facility" && caller.HealthCareFacility is not null);

    private ConstructionContext Effective(ConstructionContext caller)
    {
        var context = caller;
        foreach (var (field, managed) in _managed.Where(entry => entry.Value.Live).OrderBy(entry => entry.Key))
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
        (object? Value, string Path, ManagedContextField? Field)[] required =
        [
            (context.Composer, "/composer", ManagedContextField.Composer),
            (context.Subject, "/subject", null),
            (context.Language, "/language", ManagedContextField.Language),
            (context.Territory, "/territory", ManagedContextField.Territory),
            (context.Category, "/category", ManagedContextField.Category),
            (context.StartTime, "/context/start_time", ManagedContextField.StartTime),
            (context.Setting, "/context/setting", ManagedContextField.Setting),
        ];
        var complete = true;
        foreach (var (_, path, _) in required.Where(field => field.Value is null))
        {
            complete = false;
            Fatal(FhirConnectIssueCategory.Configuration, "the construction context lacks a required field, and no mapping supplies it", path);
        }

        if (string.IsNullOrWhiteSpace(context.TemplateId) || !string.Equals(context.TemplateId, _template.TemplateId, StringComparison.Ordinal))
        {
            complete = false;
            Fatal(FhirConnectIssueCategory.Configuration, "the construction context names a different template", "/archetype_details/template_id");
        }

        if (!complete)
        {
            return false;
        }

        foreach (var (value, path, field) in required)
        {
            if (!MeasureContext(value, path, field))
            {
                return false;
            }
        }

        if (!MeasureContext(context.HealthCareFacility, "/context/health_care_facility", ManagedContextField.HealthCareFacility)
            || !MeasureContext(context.DefaultEncoding, "/encoding"))
        {
            return false;
        }

        // The builder copies these defaults into each ENTRY. Pay for those output edges too, before allocating
        // the copies, not just for the single input reference in ConstructionContext.
        foreach (var entry in _root.Descendants().Where(node => node.Live > 0 && node.Step!.Type.Logical.Conforms("ENTRY")))
        {
            if (!MeasureContext(context.Subject, "/subject") || !MeasureContext(context.Language, "/language")
                || (entry.LiveCount("encoding") == 0 && !MeasureContext(context.DefaultEncoding, "/encoding")))
            {
                return false;
            }
        }

        return true;
    }

    private bool MeasureContext(object? value, string path, ManagedContextField? field = null)
    {
        // A live mapped value already paid for its first use at Stage. If its group was dropped, the caller's
        // fallback has not been admitted. Additional uses in entries always pay again.
        if (field is { } mapped && _managed.TryGetValue(mapped, out var terminal) && terminal.Live)
        {
            return true;
        }

        if (value is not null && OpenEhrValueAdmission.Measure(value, Charge) is { } finding)
        {
            var failure = Of(FhirConnectIssueCategory.Configuration, finding);
            Fatal(failure.Category, failure.Message, path, failure.Code);
            return false;
        }

        return true;
    }

    private void Emit(CompositionBuilder builder, Node node)
    {
        var type = node.Step?.Type.Logical;
        var structureHint = node.Step?.StructureHint;
        var terminals = node.Terminals.Values.Where(terminal => terminal.Live)
            .OrderBy(terminal => terminal.Hint is not null)
            .ThenBy(terminal => type is null ? 0 : IndexOf(type, terminal.Attribute));
        OccurrenceHandle? handle = null;
        foreach (var terminal in terminals)
        {
            // Managed fields come from ConstructionContext, but a declared context still binds its selected route.
            if (terminal.Selector is null && node.Parent is null)
            {
                continue;
            }

            handle ??= builder.Bind(ArchetypePath.Parse(node.Path.Length == 0 ? "/" : node.Path).Path!, node.BindKey);
            if (terminal.Selector is null)
            {
                continue;
            }

            var hint = terminal.Hint;
            if (hint is null && structureHint is not null)
            {
                hint = structureHint;
                structureHint = null;
            }

            builder.SetValue(handle, ArchetypePath.Parse(terminal.Selector).Path!, terminal.Value, hint);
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
        private readonly Dictionary<object, int> _live = [];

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
        public int Live { get; private set; }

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

        /// <summary>Removes a child just added; rollback removes children in reverse order, so it is the last one.</summary>
        public void Remove(Node child)
        {
            if (ReferenceEquals(Children[^1], child))
            {
                Children.RemoveAt(Children.Count - 1);
            }
            else
            {
                Children.Remove(child);
            }

            _byKey.Remove((child.Step!.Constraint, child.Key));
            Adjust(child, -1);
        }

        /// <summary>Changes <see cref="Live"/>; when the node starts or stops being constructed, its parent's live counts follow.</summary>
        public void AddLive(int delta)
        {
            var wasLive = Live > 0;
            Live += delta;
            if (Parent is { } parent && wasLive != Live > 0)
            {
                var step = Step!;
                var change = Live > 0 ? 1 : -1;
                parent._live[step.Attribute] = parent._live.GetValueOrDefault(step.Attribute) + change;
                parent._live[step.Constraint] = parent._live.GetValueOrDefault(step.Constraint) + change;
            }
        }

        /// <summary>The constructed children under an RM attribute, plus a live value written at it.</summary>
        public int LiveCount(string attribute) =>
            _live.GetValueOrDefault(attribute) + (Terminals.TryGetValue(attribute, out var terminal) && terminal.Live ? 1 : 0);

        /// <summary>The constructed children of one template node.</summary>
        public int LiveCount(CObject constraint) => _live.GetValueOrDefault(constraint);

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
    private sealed class Terminal(Node node, string attribute, string? selector, object value, string? hint, Group group)
    {
        public Node Node { get; } = node;

        public string Attribute { get; } = attribute;

        /// <summary>The relative path replayed to the builder, including its selector; null for a managed field.</summary>
        public string? Selector { get; } = selector;

        public object Value { get; } = value;

        /// <summary>The source entity the value names (<see cref="OpenEhrWrite.SourceIdentity"/>); null for an ordinary value.</summary>
        public object? SourceIdentity { get; init; }

        public string? Hint { get; } = hint;

        /// <summary>The groups that staged this value, the first and every one merged into it.</summary>
        public List<Group> Producers { get; } = [group];

        /// <summary>The producers not omitted.</summary>
        public int LiveProducers { get; set; } = 1;

        public bool Live { get; set; } = true;
    }

    /// <summary>The accepted writes of one mapping occurrence, omitted together.</summary>
    private sealed class Group(SourceReadOrigin origin, int sequence)
    {
        public SourceReadOrigin Origin { get; } = origin;

        public int Sequence { get; } = sequence;

        public List<Terminal> Terminals { get; } = [];

        public bool Dropped { get; set; }

        /// <summary>
        /// The writes' dropped members, held as compact records and reported only if the group survives settlement and
        /// the composition is returned.
        /// </summary>
        public List<HeldDrops> Projections { get; } = [];
    }

    /// <summary>One projected write's dropped members, with the FHIR path of its source and its leaf's openEHR path, held once.</summary>
    private sealed record HeldDrops(string? FhirPath, string LeafPath, ProjectionDrops Drops);

    private sealed class Staged(OpenEhrWrite write, string attribute)
    {
        public OpenEhrWrite Write { get; } = write;

        public string? Hint { get; init; }

        public string Attribute { get; } = attribute;

        public string? Selector { get; init; }

        /// <summary>The members a projection dropped from the value, as compact records; its group holds them until the build.</summary>
        public ProjectionDrops? Drops { get; init; }

        /// <summary>The openEHR path of the leaf the projected value was admitted at, for its drops.</summary>
        public string? LeafPath { get; init; }

        /// <summary>For a managed context field when the template declares no context node: the owner of the RM context.</summary>
        public OpenEhrScope? RmContextOwner { get; init; }

        /// <summary>The template nodes the write passes: a leaf's route, or the context route of a managed context field.</summary>
        public ImmutableArray<OpenEhrTargetStep> Route { get; init; } = [];

        public string?[] Keys { get; init; } = [];

        /// <summary>The owner of each step of the route (see <see cref="OpenEhrScope"/>).</summary>
        public OpenEhrScope[] Owners { get; init; } = [];

        public Node? Node { get; set; }

        public bool Merged { get; set; }

        /// <summary>The committed value a merged write repeats; null when it repeats one of its own group.</summary>
        public Terminal? MergedInto { get; set; }
    }

    private readonly record struct Refusal(OpenEhrWrite Write, FhirConnectIssueCategory Category, string Code, string Message);
}
