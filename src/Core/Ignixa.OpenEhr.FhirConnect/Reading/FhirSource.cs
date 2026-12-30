// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.FhirPath.Evaluation;
using Ignixa.FhirPath.Expressions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The admitted source of one FHIR → openEHR conversion, read through FHIRPath (see <see cref="FhirSourceReader"/>).
/// Every read is positioned against the asking mapping and reports value-free issues; none throws for any content.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe. Its JSON is private and never changes, so repeated reads agree.</remarks>
internal sealed partial class FhirSource
{
    private const string EvaluationFailedMessage = "the FHIRPath read could not be evaluated, so nothing is read";
    private const string WithheldMessage = "a resource the read reaches carries a security label, which a composition cannot carry, so none of its content is converted";
    private const string RejectedReachMessage = "the read reaches an element of the source that was not read (see its own issue), so nothing is decided, selected or written from the read";
    private const string IncompleteValueMessage = "a member of the value does not have its R4 JSON form and was not read, so the rest of the value is not converted";

    private readonly FhirPathEvaluator _evaluator = new();
    private readonly Dictionary<string, SourceResource> _byViewPath = new(StringComparer.Ordinal);
    private readonly List<SourceResource> _resources;
    private readonly JsonObject _view;
    private readonly string? _bareType;
    private readonly CancellationToken _cancellationToken;
    private readonly SourceWork _work;
    private readonly Dictionary<(object? Scope, string? Base, string Text), ReferenceLookup> _lookups = [];
    private readonly HashSet<SourceResource> _withheld = new(ReferenceEqualityComparer.Instance);
    private bool _workSpentReported;
    private int _dereferences;

    // The protected resource the read in progress has looked inside, if any; the read then fails closed.
    private SourceResource? _tainted;

    // The schema positions admission dropped, and the diagnostic path of the first one the read in progress reached.
    private readonly SourceRejections _rejections;
    private readonly HashSet<(string Path, SourceReadOrigin Origin)> _rejectedReaches = [];
    private string? _rejectedReach;

    // The view paths of the protected resources (each with the resource whose label protects it), ordinally sorted, so
    // the protected resources inside a fragment are found by prefix. Built on first use.
    private (string[] Paths, SourceResource[] Protecting)? _protectedPaths;

    private readonly Dictionary<(string Definition, string Member), IReadOnlyList<string>> _childTypes = [];
    private readonly HashSet<(SourceQuery Query, Expression Step, SourceReadOrigin Origin)> _unknownMembers = [];

    internal FhirSource(SourceResource root, IReadOnlyList<SourceResource> resources, SourceDiagnostics diagnostics, string? bareType, CancellationToken cancellationToken,
        SourceProtection? protection = null, SourceRejections? rejections = null)
    {
        Protection = protection;
        _rejections = rejections ?? new SourceRejections();
        _view = root.Json;
        _bareType = bareType;
        _cancellationToken = cancellationToken;
        _work = new SourceWork(cancellationToken);
        Diagnostics = diagnostics;
        Entries = root.Entries;
        _resources = [root, .. resources.Where(resource => !ReferenceEquals(resource, root))];
        var element = new SourceNode(new ResourceJsonNode(_view, FhirVersion.R4).ToElement(R4Schema.Schema), this, null, root);
        root.Attach(new SourceElement(element, root));
        Root = root.Element;
        foreach (var resource in _resources)
        {
            if (!ReferenceEquals(resource, root))
            {
                resource.Attach(new SourceElement(ElementAt(element, resource.ViewPath)!, resource)); // Admission put it there.
            }

            _byViewPath[resource.ViewPath] = resource;
            if (resource.ResourceType == "Bundle")
            {
                resource.Index = BundleSourceIndex.Build(resource, diagnostics, bareType, protection);
            }
        }
    }

    /// <summary>Gets the root of the source view: the supplied Bundle, or the virtual collection Bundle around a bare resource.</summary>
    public SourceElement Root { get; }

    /// <summary>Gets whether the root is the virtual Bundle around a bare resource.</summary>
    public bool IsVirtualBundle => _bareType is not null;

    /// <summary>Gets the entry resources of the root Bundle that were read, in wire order (the bare resource for a virtual Bundle).</summary>
    public IReadOnlyList<SourceResource> Entries { get; }

    public IReadOnlyList<FhirConnectIssue> Issues => Diagnostics.Issues;

    /// <summary>Gets the worst fidelity of everything the reads reported.</summary>
    public Fidelity Fidelity => Diagnostics.Fidelity;

    /// <summary>Gets whether the source cannot be converted at all (it is not explicitly R4).</summary>
    public bool HasFatal => Diagnostics.HasFatal;

    /// <summary>
    /// Gets whether admission refused the source as a whole (not R4, mixed subjects, a size, depth or value limit, no
    /// JSON form): nothing of it may be walked. A legitimately empty Bundle is not refused.
    /// </summary>
    public bool IsRefused { get; private init; }

    // Admission refuses the entire resource for any loss inside its id or meta. The supplied
    // root therefore has only whole identity fields; the engine's virtual Bundle is never reported.
    internal FhirSourceRoot? AdmittedRoot()
    {
        if (IsRefused || (Protection is { } policy && _resources.Exists(resource => policy.Protecting(resource) is not null)))
        {
            return null;
        }

        var root = IsVirtualBundle ? Entries[0] : Root.Owner;
        return new(root.ResourceType, root.Id, root.VersionId);
    }

    internal SourceDiagnostics Diagnostics { get; }

    /// <summary>
    /// Gets the label policy (<see cref="SourceProtection"/>): no read looks inside a protected resource or follows a
    /// reference one holds. Null for a reader-level source, which reads labelled resources like any other.
    /// </summary>
    internal SourceProtection? Protection { get; }

    /// <summary>Gets the protected resources reported as withheld, in the order they were found.</summary>
    internal IReadOnlyCollection<SourceResource> WithheldResources => _withheld;

    /// <summary>Gets the call's work meter.</summary>
    internal SourceWork Work => _work;

    /// <summary>Returns a refused source with nothing to read: an empty virtual Bundle, whose reads all select nothing.</summary>
    internal static FhirSource Empty(SourceDiagnostics diagnostics, CancellationToken cancellationToken)
    {
        var bundle = new SourceResource(-1, "Bundle", new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" }, "Bundle", []);
        return new FhirSource(bundle, [], diagnostics, null, cancellationToken) { IsRefused = true };
    }

    /// <summary>
    /// Compiles a mapping's FHIRPath read (see <see cref="SourceQuery"/>). An expression outside the read dialect is
    /// reported as <c>fhir-path</c> at the mapping, with its own text as the path, and null is returned.
    /// </summary>
    public SourceQuery? Compile(string expression, SourceReadOrigin origin)
    {
        if (SourceQuery.TryCompile(expression, out var query, out var problem))
        {
            return query;
        }

        Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.FhirPath, $"the FHIRPath read {problem}, so it is not run", expression, Fidelity.Unmapped, origin);
        return null;
    }

    /// <summary>
    /// Evaluates <paramref name="query"/> on <paramref name="focus"/>, with <c>$resource</c> and <c>$fhirRoot</c> bound by
    /// <paramref name="scope"/>. Each <c>resolve()</c> follows its references with <see cref="Resolve"/>, each on its own
    /// branch's trail: the trail it came in on, the resource that owns the reference, then the target. A reference back
    /// to a resource on its branch is a cycle; it is reported and only its branch is skipped. Returns the matches in
    /// source order, each with its trail (ending in the resource that owns it, so a later resolution from it sees the
    /// same cycles), or null when the read failed (it is reported): it would select more than
    /// <see cref="SourceLimits.MaxMatches"/>, or the call's FHIRPath work (<see cref="SourceLimits.MaxWork"/>) is spent.
    /// Once the work is spent no later read runs, and only the first is reported.
    /// </summary>
    /// <param name="trail">The resources the traversal is inside; references back to them are cycles.</param>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public IReadOnlyList<SourceMatch>? Evaluate(SourceQuery query, SourceElement focus, SourceScope scope, ReferenceTrail trail, SourceReadOrigin origin) =>
        Evaluate(query, focus, scope, trail, origin, out _);

    /// <summary>
    /// Evaluates <paramref name="query"/> as <see cref="Evaluate(SourceQuery, SourceElement, SourceScope, ReferenceTrail, SourceReadOrigin)"/>
    /// does, and says whether the read is complete enough to establish absence or satisfy a condition.
    /// </summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public IReadOnlyList<SourceMatch>? Evaluate(SourceQuery query, SourceElement focus, SourceScope scope, ReferenceTrail trail, SourceReadOrigin origin, out bool complete)
    {
        var matches = Evaluate(query, focus, scope, trail, origin, out var status, out _, out _);
        complete = status == SourceReadStatus.Complete;
        return matches;
    }

    /// <summary>
    /// Evaluates <paramref name="query"/> as <see cref="Evaluate(SourceQuery, SourceElement, SourceScope, ReferenceTrail, SourceReadOrigin)"/>
    /// does, with what the read can establish (<paramref name="status"/>), the declared types of an empty result's last
    /// step, and the diagnostic path of the first dropped position it reached when the status is
    /// <see cref="SourceReadStatus.RejectedData"/> because of one (null when the whole source is incomplete).
    /// </summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    internal IReadOnlyList<SourceMatch>? Evaluate(SourceQuery query, SourceElement focus, SourceScope scope, ReferenceTrail trail, SourceReadOrigin origin,
        out SourceReadStatus status, out IReadOnlyList<string>? absentTypes, out string? rejectedAt)
    {
        status = SourceReadStatus.Complete;
        absentTypes = null;
        rejectedAt = null;
        _cancellationToken.ThrowIfCancellationRequested();
        if (_work.Spent)
        {
            return null;
        }

        _tainted = null;
        _rejectedReach = null;

        var navigation = new MemberNavigation(this, query, origin);
        var (resourceVariable, fhirRootVariable) = SourceQuery.VariableNames;
        var context = new EvaluationContext()
            .WithEnvironmentVariable(resourceVariable, scope.Resource.Element)
            .WithEnvironmentVariable(fhirRootVariable, scope.FhirRoot.Element)
            .WithNodeEvaluationHandler(navigation.Observe);
        List<SourceMatch> current = [new(focus, trail.Including(focus.Owner))];
        for (var segment = 0; segment < query.Segments.Count; segment++)
        {
            var expression = query.Segments[segment];
            if (current.Count == 0 && expression is not null)
            {
                if (!TrySpend(query.NodeCount, query.Text, origin))
                {
                    return null;
                }

                navigation.CheckUnreached(expression, status == SourceReadStatus.UnresolvedReference);
            }

            List<SourceMatch> next = [];
            foreach (var (element, elementTrail) in current)
            {
                // The last segment's results are matches: at most one past the cap is collected, so the cap is found
                // without building every match. An earlier segment's results are references to follow: more than the
                // cap of them is over the read's fan-out, refused before any is followed.
                var last = segment == query.Segments.Count - 1;
                if (Run(query, expression, element, context, origin, last ? SourceLimits.MaxMatches - next.Count + 1 : SourceLimits.MaxMatches + 1) is not { } results)
                {
                    return null;
                }

                if (_tainted is { } tainted)
                {
                    return Refuse(tainted, origin);
                }

                if (!last && results.Count > SourceLimits.MaxMatches)
                {
                    return OverCap(query, origin);
                }

                foreach (var result in results)
                {
                    // A result of a Bundle-root read can be owned by any entry: its branch is inside that entry too.
                    var branch = elementTrail.Including(result.Owner);
                    if (last)
                    {
                        next.Add(new(result, branch));
                    }
                    else if (Protection?.Protecting(result.Owner) is { } protecting)
                    {
                        // Following a reference a protected resource holds would carry its content out of it.
                        return Refuse(protecting, origin);
                    }
                    else if (Resolve(result, null, branch, origin, out var withheld) is { } target)
                    {
                        next.Add(new(target.Element, branch.Enter(target)));
                    }
                    else if (withheld || _work.Spent)
                    {
                        return null; // A withheld candidate or work limit refuses the whole selector, not just this branch.
                    }
                    else
                    {
                        status = SourceReadStatus.UnresolvedReference;
                    }

                    if (next.Count > SourceLimits.MaxMatches)
                    {
                        return OverCap(query, origin); // Stops at the target past the cap: no further reference is followed.
                    }
                }
            }

            current = next;
        }

        if (!navigation.Complete)
        {
            status = SourceReadStatus.SchemaMiss;
        }
        else if (_rejectedReach is not null || _rejections.Overflowed)
        {
            // Past the retained positions admission reported it once: any read may reach a dropped position.
            status = SourceReadStatus.RejectedData;
            rejectedAt = _rejectedReach;
        }

        absentTypes = current.Count == 0 ? navigation.AbsentTypes : null;
        return _work.Spent ? null : current;
    }

    internal IReadOnlyList<string> ChildTypes(string definition, string member)
    {
        if (!_childTypes.TryGetValue((definition, member), out var types))
        {
            _work.Charge(1);
            _childTypes[(definition, member)] = types = SourceQuery.ChildTypes(definition, member);
        }

        return types;
    }

    internal void ReportUnknownMember(SourceQuery query, Expression step, SourceReadOrigin origin)
    {
        if (_tainted is null && _unknownMembers.Add((query, step, origin)))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.FhirSchema,
                "the FHIRPath member cannot be verified against its input's FHIR R4 type", query.Text, Fidelity.Unmapped, origin);
        }
    }

    /// <summary>
    /// Reports <paramref name="resource"/>, protected by a security label, as withheld the first time (positioned at the
    /// resource, value-free): none of its content is converted.
    /// </summary>
    internal void ReportWithheld(SourceResource resource, SourceReadOrigin origin)
    {
        if (_withheld.Add(resource))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.ResourceWithheld, WithheldMessage, DiagnosticPath(resource.ViewPath), Fidelity.Unmapped, origin);
        }
    }

    /// <summary>The resource whose root is at <paramref name="location"/>, or null.</summary>
    internal SourceResource? ResourceAt(string? location) => location is not null && _byViewPath.TryGetValue(location, out var resource) ? resource : null;

    /// <summary>
    /// Reports, once per position and origin, that a read of <paramref name="origin"/> (a selector or a condition) is
    /// not used because it reached a position admission dropped: at <paramref name="rejectedAt"/> (an
    /// <c>invalid-value</c>), or, when more positions were dropped than are retained (null), at the mapping-authored
    /// <paramref name="queryText"/> (an <c>input-limit</c>). Positioned, value-free.
    /// </summary>
    internal void ReportRejectedReach(string? rejectedAt, string queryText, SourceReadOrigin origin)
    {
        if (!_rejectedReaches.Add((rejectedAt ?? queryText, origin)))
        {
            return;
        }

        if (rejectedAt is not null)
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, RejectedReachMessage, rejectedAt, Fidelity.Unmapped, origin);
        }
        else
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit,
                $"the source has more than {SourceLimits.MaxRejectedPositions} elements without their R4 JSON form, so this read is not used", queryText, Fidelity.Unmapped, origin);
        }
    }

    /// <summary>
    /// Records that the read in progress asks <paramref name="holder"/> (a snapshot object) for its member
    /// <paramref name="member"/>, or for all of them when null. Reaching a position admission dropped makes the read
    /// <see cref="SourceReadStatus.RejectedData"/>: what it selects there is not absence. Navigation outside a read is the
    /// reader's own and is not recorded.
    /// </summary>
    internal void Reach(JsonObject? holder, string? member)
    {
        if (_work.Reading && _rejectedReach is null && !_rejections.IsEmpty)
        {
            _rejectedReach = _rejections.Reached(holder, member);
        }
    }

    /// <summary>
    /// Records that the read in progress looks inside <paramref name="node"/>; a look inside a protected resource taints
    /// the read, which then fails closed. Navigation outside a read is the reader's own and is not recorded.
    /// </summary>
    internal void Inspect(SourceNode node)
    {
        if (_work.Reading && _tainted is null && Protection?.Protecting(node.Owner) is { } protecting)
        {
            _tainted = protecting;
        }
    }

    // A read that looked inside a protected resource, or would follow a reference one holds, selects nothing.
    private List<SourceMatch>? Refuse(SourceResource protecting, SourceReadOrigin origin)
    {
        _tainted = null;
        ReportWithheld(protecting, origin);
        return null;
    }

    private List<SourceMatch>? OverCap(SourceQuery query, SourceReadOrigin origin)
    {
        Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit,
            $"the FHIRPath read selects more than {SourceLimits.MaxMatches} matches, so none of them is read", query.Text, Fidelity.Unmapped, origin);
        return null;
    }

    /// <summary>
    /// Returns the resource <paramref name="reference"/> (a Reference, or its <c>reference</c> child, which is checked as its
    /// enclosing Reference) names, or null with a positioned, value-free <c>unresolved-reference</c> (Unmapped):
    /// <list type="bullet">
    /// <item><c>#id</c>: a resource contained in the origin's container (the origin itself unless it is contained); a bare
    /// <c>#</c> in a contained resource is its container.</item>
    /// <item>Otherwise the origin's Bundle namespace (see <see cref="BundleSourceIndex.Find"/>), relative to its REST base.</item>
    /// </list>
    /// The target must be the one resource with that identity (and version), of a type the reference text, its
    /// <c>Reference.type</c>, its element's R4 target types and <paramref name="expectedType"/> allow, and not on
    /// <paramref name="trail"/> or the origin itself (a cycle). Nothing is fetched or searched. A call attempts at most
    /// <see cref="SourceLimits.MaxDereferences"/> resolutions (misses included; past that, only the first refusal is
    /// reported), and never follows a reference more than <see cref="SourceLimits.MaxReferenceHops"/> hops deep; both
    /// are <c>mapping-limit</c>.
    /// </summary>
    public SourceResource? Resolve(SourceElement reference, string? expectedType, ReferenceTrail trail, SourceReadOrigin origin) =>
        Resolve(reference, expectedType, trail, origin, out _);

    private SourceResource? Resolve(SourceElement reference, string? expectedType, ReferenceTrail trail, SourceReadOrigin origin, out bool withheld)
    {
        withheld = false;
        if (++_dereferences > SourceLimits.MaxDereferences)
        {
            if (_dereferences == SourceLimits.MaxDereferences + 1)
            {
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit,
                    $"the conversion attempts more than {SourceLimits.MaxDereferences} reference resolutions, so this and later references are not resolved", DiagnosticPath(reference), Fidelity.Unmapped, origin);
            }

            _dereferences = SourceLimits.MaxDereferences + 2; // Saturated: no counter overflow however many follow.
            return null;
        }

        var inside = trail.Including(reference.Owner);
        if (inside.Hops >= SourceLimits.MaxReferenceHops)
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit,
                $"the reference would be followed more than {SourceLimits.MaxReferenceHops} references deep, so it is not followed", DiagnosticPath(reference), Fidelity.Unmapped, origin);
            return null;
        }

        var failure = ReferenceFailure.NoLiteral;
        var element = EnclosingReference(reference.Element) ?? reference.Element;
        // A selected literal child has the same provenance as its enclosing Reference. An absent optional
        // type is fine; it must not be manufactured by dropping part of the supplied Reference.
        if (!_rejections.IsEmpty)
        {
            var path = DiagnosticPath(element.Location);
            if (_rejections.Overflowed)
            {
                ReportRejectedReach(null, path, origin);
                return null;
            }

            var fragment = ObjectAt(element.Location);
            if (!TryChargeCopy(fragment, reference, origin))
            {
                return null;
            }

            if (!_rejections.IsWhole(fragment))
            {
                RejectResolution(path, origin);
                return null;
            }
        }

        if (Literal(element) is var (text, declaredType))
        {
            // Looking a literal up (hashing, normalizing, checking its type) is linear in its length and its origin's REST
            // base, cached or not, so it is charged to the work budget first: one step per started KiB of both.
            if (!_work.TrySpend(1 + ((text.Length + (reference.Owner.ServiceBase?.Length ?? 0)) / 1024)))
            {
                ReportWorkSpent(DiagnosticPath(reference), origin);
                return null;
            }

            // A missing fullUrl permits Bundle-local lookup; an incomplete one is not evidence of absence.
            if (reference.Owner.IncompleteOrigin && !text.StartsWith('#', StringComparison.Ordinal) && !UriIdentity.HasScheme(text))
            {
                RejectResolution(DiagnosticPath(reference), origin);
                return null;
            }

            var lookup = Locate(reference.Owner, text);
            if (lookup.WithheldBy is { } protecting)
            {
                ReportWithheld(protecting, origin);
                withheld = true;
                return null;
            }

            if (lookup.Failure == ReferenceFailure.IncompleteOrigin)
            {
                RejectResolution(DiagnosticPath(reference), origin);
                return null;
            }

            var target = lookup.Target;
            failure = target is null ? lookup.Failure
                : !Allows(element, text, declaredType, expectedType, target) ? ReferenceFailure.WrongType
                : inside.Contains(target) ? ReferenceFailure.Cycle
                : ReferenceFailure.None;
            if (failure == ReferenceFailure.None)
            {
                return target;
            }
        }

        Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnresolvedReference, Message(failure), DiagnosticPath(reference), Fidelity.Unmapped, origin);
        return null;
    }

    private void RejectResolution(string path, SourceReadOrigin origin)
    {
        _rejectedReach ??= path;
        ReportRejectedReach(path, path, origin);
    }

    /// <summary>
    /// Returns the wire form of a source element for the data-type converters (C-DT@1): the exact JSON of the value (a
    /// choice's typed fragment, a primitive's JSON value) and, for a primitive, its aligned <c>_</c> sibling. Null when
    /// the element is not source data or has no value (a primitive with only metadata). The JSON is a copy. Null too when
    /// the fragment or its sibling holds a protected resource (<see cref="Protection"/>): an unprotected wrapper such as a
    /// Bundle entry is never copied with a protected resource inside it.
    /// </summary>
    public FhirValue? ValueOf(SourceElement element)
    {
        if (ProtectedWithin(element.Element.Location) is not null
            || Locate(element.Element.Location) is not { } wire || wire.Value is null || element.Element.InstanceType is not { Length: > 0 } type)
        {
            return null;
        }

        return new FhirValue(type, FhirVersion.R4, wire.Value.DeepClone(), wire.Sibling?.DeepClone().AsObject());
    }

    /// <summary>
    /// Returns the wire form of a source element as <see cref="ValueOf(SourceElement)"/> does, charging its copy to the
    /// call's work budget as the fragment is measured, before anything is copied: one step per JSON value of the fragment
    /// and its <c>_</c> sibling, and one more per additional started KiB of each string. The measurement stops at the
    /// first step the budget cannot pay, so a fragment past it is never scanned to the end. Null, and the first time
    /// reported as a <c>mapping-limit</c>, when the budget is or becomes spent, so a large fragment read again and again
    /// is bounded too. Null too, with a positioned, value-free <c>invalid-value</c> (Unmapped), when admission dropped a
    /// member anywhere in the fragment or its sibling (<see cref="SourceRejections.IsWhole"/>): what is left is not the
    /// value supplied.
    /// </summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    internal FhirValue? ValueOf(SourceElement element, SourceReadOrigin origin)
    {
        // Protection covers the whole fragment, checked before it is measured or copied: selecting an unprotected wrapper
        // looks inside nothing, but its copy would carry every resource it holds.
        if (ProtectedWithin(element.Element.Location) is { } protecting)
        {
            ReportWithheld(protecting, origin);
            return null;
        }

        if (Locate(element.Element.Location) is not { } wire || wire.Value is null)
        {
            return null;
        }

        if (!TryChargeCopy(wire.Value, element, origin) || !TryChargeCopy(wire.Sibling, element, origin))
        {
            return null;
        }

        // A value admission took a member from is not the value supplied: converting what is left would assert
        // something else (a malformed comparator would turn "<120" into 120). The walk was charged with the copy.
        if (!_rejections.IsWhole(wire.Value) || !_rejections.IsWhole(wire.Sibling))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, IncompleteValueMessage, DiagnosticPath(element), Fidelity.Unmapped, origin);
            return null;
        }

        return ValueOf(element);
    }

    /// <summary>
    /// Returns the wire text of a primitive source element (a string as is, a number or boolean as written), charged
    /// before it is read: one step, and one more per additional started KiB of a string. A complex element has no text:
    /// null, decided without copying or measuring it. Null too when the budget is spent (see <see cref="WorkSpent"/>).
    /// </summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    internal string? PrimitiveText(SourceElement element, SourceReadOrigin origin)
    {
        if (Locate(element.Element.Location)?.Value is not JsonValue wire)
        {
            return null;
        }

        var text = wire.GetValueKind() == System.Text.Json.JsonValueKind.String ? wire.GetValue<string>() : wire.ToJsonString();
        return TrySpend(1 + ((Math.Max(text.Length, 1) - 1) / 512), DiagnosticPath(element), origin) ? text : null;
    }

    /// <summary>Gets whether the call's work budget is spent: nothing more is read or walked.</summary>
    internal bool WorkSpent => _work.Spent;

    /// <summary>
    /// Returns the resource whose label protects a resource inside the fragment at <paramref name="location"/> (the
    /// element itself when it is a resource, any resource below it, or one below its primitive <c>_</c> sibling), or null.
    /// The lookup is by prefix over the sorted protected paths, so it does not scan the fragment.
    /// </summary>
    private SourceResource? ProtectedWithin(string location)
    {
        if (Protection is null)
        {
            return null;
        }

        var (paths, protecting) = _protectedPaths ??= ProtectedPaths(Protection);
        var last = location.LastIndexOf('.', StringComparison.Ordinal);
        var sibling = last < 0 ? null : string.Concat(location.AsSpan(0, last + 1), "_", location.AsSpan(last + 1));
        foreach (var prefix in (string?[])[location, location + ".", location + "[", sibling, sibling + ".", sibling + "["])
        {
            if (prefix is null)
            {
                continue;
            }

            var index = Array.BinarySearch(paths, prefix, StringComparer.Ordinal);
            index = index < 0 ? ~index : index;
            if (index < paths.Length && (prefix == location || prefix == sibling ? paths[index] == prefix : paths[index].StartsWith(prefix, StringComparison.Ordinal)))
            {
                return protecting[index];
            }
        }

        return null;
    }

    private (string[] Paths, SourceResource[] Protecting) ProtectedPaths(SourceProtection protection)
    {
        List<(string Path, SourceResource Protecting)> found = [];
        foreach (var resource in _resources)
        {
            if (protection.Protecting(resource) is { } protecting)
            {
                found.Add((resource.ViewPath, protecting));
            }
        }

        found.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return ([.. found.Select(item => item.Path)], [.. found.Select(item => item.Protecting)]);
    }

    // Charges the copy of a fragment (admission bounds it) as it is measured: one step per JSON value, plus one per
    // additional started KiB of each string. A container reserves one step for each immediate child before any of them
    // is queued, so a wide container past the budget is refused before its children are touched. False, reported once,
    // at the first charge the budget cannot pay.
    private bool TryChargeCopy(JsonNode? node, SourceElement element, SourceReadOrigin origin)
    {
        if (node is null)
        {
            return true;
        }

        if (!TrySpend(1, DiagnosticPath(element), origin))
        {
            return false;
        }

        Stack<JsonNode> pending = [];
        pending.Push(node);
        while (pending.TryPop(out var current))
        {
            // The node's own step is paid (by its container's reservation, or above for the root); what remains is its
            // children's steps, reserved before they are queued, or a long string's extra KiB.
            var cost = current switch
            {
                JsonObject members => members.Count,
                JsonArray items => items.Count,
                JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String => (Math.Max(value.GetValue<string>().Length, 1) - 1) / 512,
                _ => 0,
            };
            if (cost > 0 && !TrySpend(cost, DiagnosticPath(element), origin))
            {
                return false;
            }

            var children = current switch
            {
                JsonObject members => members.Select(member => member.Value),
                JsonArray items => items,
                _ => [],
            };
            foreach (var child in children)
            {
                if (child is not null)
                {
                    pending.Push(child);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Charges <paramref name="steps"/> of the engine walk's own navigation (a mapping occurrence it dispatches) to the
    /// call's FHIRPath work budget, which bounds reads and navigation together. Once the budget is spent it returns false
    /// and, the first time, reports the limit like a read that spent it.
    /// </summary>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    internal bool TrySpend(long steps, string? fhirPath, SourceReadOrigin origin)
    {
        if (!_work.Spent && _work.TrySpend(steps))
        {
            return true;
        }

        ReportWorkSpent(fhirPath, origin);
        return false;
    }

    /// <summary>
    /// Returns the R4 definition of a source element (its resource type, a type name, or a backbone path such as
    /// <c>Observation.component</c>), from its location in its resource. For a computed element use its instance type.
    /// </summary>
    internal static string DefinitionOf(IElement element)
    {
        if (element is not SourceNode { Owner: { } owner })
        {
            return element.InstanceType;
        }

        var location = element.Location;
        if (location == owner.ViewPath)
        {
            return owner.ResourceType;
        }

        if (!location.StartsWith(owner.ViewPath + ".", StringComparison.Ordinal))
        {
            return element.InstanceType;
        }

        var definition = owner.ResourceType;
        foreach (var (name, _) in Steps(location[(owner.ViewPath.Length + 1)..]))
        {
            if (R4Schema.ElementForJsonKey(definition, name) is not var (field, type))
            {
                return element.InstanceType;
            }

            definition = R4Schema.ChildDefinitionPath(definition, field, type);
        }

        return definition;
    }

    /// <summary>Returns the diagnostic path of a source element: its view location with a bare resource named by its type.</summary>
    internal string DiagnosticPath(SourceElement element) => DiagnosticPath(element.Element.Location);

    /// <summary>Returns the diagnostic path of a view location (built of schema names and indices).</summary>
    internal string DiagnosticPath(string viewPath) => SourcePath.ForDiagnostics(viewPath, _bareType);

    private static string Message(ReferenceFailure failure) => failure switch
    {
        ReferenceFailure.NoLiteral => "the reference has no literal reference to follow, so it is not resolved",
        ReferenceFailure.UnsupportedForm => "the reference is not a form resolved within the source (#id, Type/id or an absolute URI), so it is not resolved",
        ReferenceFailure.NotFound => "no resource of the source has the identity the reference names, so it is not resolved",
        ReferenceFailure.Ambiguous => "more than one resource of the source has the identity the reference names, so it is not resolved",
        ReferenceFailure.NotRead => "the resource the reference names was not read or is not a reference target, so it is not resolved",
        ReferenceFailure.WrongVersion => "no resource of the source has the version the reference names, so it is not resolved",
        ReferenceFailure.WrongType => "the resource the reference names is of a type the reference does not allow, so it is not resolved",
        ReferenceFailure.Cycle => "the reference leads back to a resource the read is already inside (a reference cycle), so it is not followed",
        _ => "an entry of the Bundle has a type or id that cannot be read, so no reference in it is resolved",
    };

    // The Reference whose literal child (Reference.reference) the element is, so resolving the literal is checked like
    // resolving the Reference: its declared type and its element's R4 target types. Null for anything else.
    private IElement? EnclosingReference(IElement element) =>
        element.Name == "reference" && element.Value is string && !string.IsNullOrEmpty(element.Location)
        && ElementAt(Root.Element, SourcePath.Parent(element.Location)) is { InstanceType: "Reference", Value: null } parent ? parent : null;

    // The reference text of a Reference, or of a string-typed element that holds it (Ignixa types Reference.reference as
    // a Reference with a value), and the Reference's declared type.
    private static (string Text, string? DeclaredType)? Literal(IElement element)
    {
        if (element.InstanceType == "Reference" && element.Children("reference") is [{ Value: string text }, ..])
        {
            return (text, element.Children("type") is [{ Value: string type }, ..] ? type : null);
        }

        return element.InstanceType is "Reference" or "string" or "uri" or "url" or "canonical" && element.Value is string value ? (value, null) : null;
    }

    // Whether the target's type is one the reference text, Reference.type, the element's R4 targets and the mapping allow.
    private static bool Allows(IElement reference, string text, string? declaredType, string? expectedType, SourceResource target)
    {
        var versionless = ReferenceIdentity.WithoutHistory(text);
        var named = BundleSourceIndex.RelativeType(versionless) ?? BundleSourceIndex.RestParts(versionless)?.Relative.Split('/')[0];
        var type = target.ResourceType;
        return (named is null || named == type)
            && (declaredType is null || declaredType == type || declaredType == R4Schema.CoreDefinitions + type)
            && (reference.Type is not ITypeExtended { ReferenceTargets: { Count: > 0 } targets }
                || targets.Contains("Resource", StringComparer.Ordinal) || targets.Contains(type, StringComparer.Ordinal))
            && (expectedType is null || expectedType == type);
    }

    // Runs one segment of a read on one input; null when the evaluator failed (reported).
    private List<SourceElement>? Run(SourceQuery query, Expression? segment, SourceElement input, EvaluationContext context, SourceReadOrigin origin, int limit)
    {
        if (segment is null)
        {
            return [input];
        }

        try
        {
            return _work.Read(() => CultureNeutral.Run(() => _evaluator.Evaluate(input.Element, segment, context)
                .Take(limit).Select(element => new SourceElement(element, OwnerOf(element) ?? input.Owner)).ToList()));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The evaluator is a third-party component: whatever it throws for this input, the read fails closed. The
            // work meter stops it the same way, and is reported once.
            if (_work.Spent)
            {
                ReportWorkSpent(query.Text, origin);
            }
            else
            {
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.FhirPath, EvaluationFailedMessage, query.Text, Fidelity.Unmapped, origin);
            }

            return null;
        }
    }

    // Reports the first time the call's work budget stops a read or a resolution; later ones stop silently.
    private void ReportWorkSpent(string? fhirPath, SourceReadOrigin origin)
    {
        if (!_workSpentReported)
        {
            _workSpentReported = true;
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.MappingLimit,
                $"the conversion's FHIRPath reads and reference resolutions take more than {SourceLimits.MaxWork} steps, so this and later ones are not made", fhirPath, Fidelity.Unmapped, origin);
        }
    }

    // Where a literal leads from an origin, looked up once per namespace, REST base (or container, for #id) and literal.
    private ReferenceLookup Locate(SourceResource origin, string text) => Locate(origin, text, chargeNewSubjectLookup: false)!.Value;

    private ReferenceLookup? Locate(SourceResource origin, string text, bool chargeNewSubjectLookup)
    {
        // A local reference depends on the origin itself (a bare # is its container only from a contained resource).
        var key = (text.StartsWith('#', StringComparison.Ordinal) ? (object?)origin : origin.Namespace, origin.ServiceBase, text);
        if (!_lookups.TryGetValue(key, out var lookup))
        {
            // Subject evidence also distinguishes strict from opaque origins. If those verdicts consult the
            // same canonical lookup, charge one resolution, not one per verdict. Mapping reads charge at entry.
            if (chargeNewSubjectLookup && !TryDereference())
            {
                return null;
            }

            _lookups[key] = lookup = Lookup(origin, text);
        }

        // The raw index answer can be shared. Its meaning cannot: an incomplete origin may have
        // lost the REST base needed for the same-base fallback. Only a direct fullUrl hit is independent.
        return lookup.WithheldBy is null && origin.IncompleteOrigin && UriIdentity.HasScheme(text) && lookup is not { Target: not null, UriKey: not null }
            ? ReferenceLookup.Fail(ReferenceFailure.IncompleteOrigin)
            : lookup;
    }

    private static ReferenceLookup Lookup(SourceResource origin, string text)
    {
        if (text.StartsWith('#', StringComparison.Ordinal))
        {
            var container = origin.Container ?? origin;
            if (text.Length == 1)
            {
                return origin.Container is { } owner ? ReferenceLookup.Hit(owner) : ReferenceLookup.Fail(ReferenceFailure.NotFound);
            }

            // An R4 id has at most 64 characters, so a longer local reference names nothing; the contained ids are
            // indexed once, and the reference is looked up without a copy.
            return text.Length - 1 > 64 ? ReferenceLookup.Fail(ReferenceFailure.NotFound) : container.CountContained(text.AsSpan(1)) switch
            {
                (0, _) => ReferenceLookup.Fail(ReferenceFailure.NotFound),
                (1, var only) => ReferenceLookup.Hit(only!),
                _ => ReferenceLookup.Fail(ReferenceFailure.Ambiguous),
            };
        }

        if (origin.Namespace is { } index)
        {
            return index.Find(text, origin.ServiceBase);
        }

        // Even without a namespace, only a supported identity can be an ordinary miss.
        var key = ReferenceIdentity.Key(text);
        return UriIdentity.HasScheme(text) ? ReferenceLookup.Fail(ReferenceFailure.NotFound, uriKey: key)
            : BundleSourceIndex.RelativeType(key) is not null ? ReferenceLookup.Fail(ReferenceFailure.NotFound, key)
            : ReferenceLookup.Fail(ReferenceFailure.UnsupportedForm);
    }

    // The view holds only schema-approved names, so an element's location is a path of names and indices in it. Null when
    // nothing is there.
    private static IElement? ElementAt(IElement root, string viewPath)
    {
        var element = root;
        foreach (var (name, index) in Steps(viewPath).Skip(1))
        {
            if (element.Children(name) is not { } children || (index ?? 0) >= children.Count)
            {
                return null;
            }

            element = children[index ?? 0];
        }

        return element;
    }

    private static IEnumerable<(string Name, int? Index)> Steps(string location)
    {
        foreach (var step in location.Split('.'))
        {
            var open = step.IndexOf('[', StringComparison.Ordinal);
            yield return open < 0 ? (step, null) : (step[..open], int.Parse(step.AsSpan(open + 1, step.Length - open - 2), CultureInfo.InvariantCulture));
        }
    }

    private SourceResource? OwnerOf(IElement element)
    {
        for (var path = element.Location ?? string.Empty; path.Length > 0; path = SourcePath.Parent(path))
        {
            if (_byViewPath.TryGetValue(path, out var owner))
            {
                return owner;
            }
        }

        return null;
    }

    // The value at a location, and the _ sibling aligned with it. A primitive's metadata (its id and extensions) lives in
    // the sibling, so a step below a primitive continues in its sibling.
    // The snapshot object holding the children of the element at a location: its value, or a primitive's _ sibling.
    internal JsonObject? ObjectAt(string? location) => Locate(location) is { } wire ? wire.Value as JsonObject ?? wire.Sibling : null;

    private (JsonNode? Value, JsonObject? Sibling)? Locate(string? location)
    {
        if (string.IsNullOrEmpty(location))
        {
            return null;
        }

        JsonNode? value = _view;
        JsonObject? sibling = null;
        foreach (var (name, index) in Steps(location).Skip(1))
        {
            if ((value as JsonObject ?? sibling) is not { } parent)
            {
                return null;
            }

            value = index is { } i ? (parent[name] as JsonArray)?.ElementAtOrDefault(i) : parent[name];
            var siblingNode = index is { } j ? (parent["_" + name] as JsonArray)?.ElementAtOrDefault(j) : parent["_" + name];
            sibling = siblingNode as JsonObject;
        }

        return (value, sibling);
    }
}
