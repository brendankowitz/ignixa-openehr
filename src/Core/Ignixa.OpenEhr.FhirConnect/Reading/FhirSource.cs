// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.Abstractions;
using Ignixa.FhirPath.Evaluation;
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

    private readonly FhirPathEvaluator _evaluator = new();
    private readonly Dictionary<string, SourceResource> _byViewPath = new(StringComparer.Ordinal);
    private readonly List<SourceResource> _resources;
    private readonly JsonObject _view;
    private readonly string? _bareType;
    private readonly CancellationToken _cancellationToken;
    private int _dereferences;
    private long _work;

    internal FhirSource(SourceResource root, IReadOnlyList<SourceResource> resources, SourceDiagnostics diagnostics, string? bareType, CancellationToken cancellationToken)
    {
        _view = root.Json;
        _bareType = bareType;
        _cancellationToken = cancellationToken;
        Diagnostics = diagnostics;
        Entries = root.Entries;
        _resources = [root, .. resources.Where(resource => !ReferenceEquals(resource, root))];
        var element = new ResourceJsonNode(_view, FhirVersion.R4).ToElement(R4Schema.Schema);
        root.Attach(new SourceElement(element, root));
        Root = root.Element;
        foreach (var resource in _resources)
        {
            if (!ReferenceEquals(resource, root))
            {
                resource.Attach(new SourceElement(Navigate(element, resource.ViewPath), resource));
            }

            _byViewPath[resource.ViewPath] = resource;
            if (resource.ResourceType == "Bundle")
            {
                resource.Index = BundleSourceIndex.Build(resource, diagnostics, bareType);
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

    internal SourceDiagnostics Diagnostics { get; }

    /// <summary>Returns a source with nothing to read: an empty virtual Bundle, whose reads all select nothing.</summary>
    internal static FhirSource Empty(SourceDiagnostics diagnostics, CancellationToken cancellationToken)
    {
        var bundle = new SourceResource(-1, "Bundle", new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" }, "Bundle", []);
        return new FhirSource(bundle, [], diagnostics, null, cancellationToken);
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

        Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirPath, $"the FHIRPath read {problem}, so it is not run", expression, Fidelity.Unmapped, origin);
        return null;
    }

    /// <summary>
    /// Evaluates <paramref name="query"/> on <paramref name="focus"/>, with <c>$resource</c> and <c>$fhirRoot</c> bound by
    /// <paramref name="scope"/>. Each <c>resolve()</c> follows its references with <see cref="Resolve"/>, on a trail that
    /// includes the resource of the focus; a reference that does not resolve is reported and only its branch is
    /// skipped. Returns the matches in source order, or null when the read failed (it is reported): it would select more
    /// than <see cref="SourceLimits.MaxMatches"/>, or the call's FHIRPath work (<see cref="SourceLimits.MaxWork"/>) is
    /// spent. Once the work is spent no later read runs, and only the first is reported.
    /// </summary>
    /// <param name="trail">The resources the traversal is inside; references back to them are cycles.</param>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public IReadOnlyList<SourceElement>? Evaluate(SourceQuery query, SourceElement focus, SourceScope scope, ReferenceTrail trail, SourceReadOrigin origin)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_work > SourceLimits.MaxWork)
        {
            return null;
        }

        var (resourceVariable, fhirRootVariable) = SourceQuery.VariableNames;
        var context = new FhirEvaluationContext()
            .WithEnvironmentVariable(resourceVariable, scope.Resource.Element)
            .WithEnvironmentVariable(fhirRootVariable, scope.FhirRoot.Element)
            .WithNodeEvaluationHandler(Charge);
        List<(SourceElement Element, ReferenceTrail Trail)> current = [(focus, trail.Including(focus.Owner))];
        for (var segment = 0; segment < query.Segments.Count; segment++)
        {
            List<(SourceElement Element, ReferenceTrail Trail)> next = [];
            foreach (var (element, elementTrail) in current)
            {
                if (Run(query, query.Segments[segment], element, context, origin) is not { } results)
                {
                    return null;
                }

                if (segment == query.Segments.Count - 1)
                {
                    next.AddRange(results.Select(result => (result, elementTrail)));
                }
                else
                {
                    foreach (var reference in results)
                    {
                        if (Resolve(reference, null, elementTrail, origin) is { } target)
                        {
                            next.Add((target.Element, elementTrail.Enter(target)));
                        }
                    }
                }

                if (next.Count > SourceLimits.MaxMatches)
                {
                    Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingLimit,
                        $"the FHIRPath read selects more than {SourceLimits.MaxMatches} matches, so none of them is read", query.Text, Fidelity.Unmapped, origin);
                    return null;
                }
            }

            current = next;
        }

        return [.. current.Select(match => match.Element)];
    }

    /// <summary>
    /// Returns the resource <paramref name="reference"/> (a Reference, or the text of its <c>reference</c>) names, or null
    /// with a positioned, value-free <c>unresolved-reference</c> (Unmapped):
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
    public SourceResource? Resolve(SourceElement reference, string? expectedType, ReferenceTrail trail, SourceReadOrigin origin)
    {
        if (++_dereferences > SourceLimits.MaxDereferences)
        {
            if (_dereferences == SourceLimits.MaxDereferences + 1)
            {
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingLimit,
                    $"the conversion attempts more than {SourceLimits.MaxDereferences} reference resolutions, so this and later references are not resolved", DiagnosticPath(reference), Fidelity.Unmapped, origin);
            }

            _dereferences = SourceLimits.MaxDereferences + 2; // Saturated: no counter overflow however many follow.
            return null;
        }

        var inside = trail.Including(reference.Owner);
        if (inside.Hops >= SourceLimits.MaxReferenceHops)
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingLimit,
                $"the reference would be followed more than {SourceLimits.MaxReferenceHops} references deep, so it is not followed", DiagnosticPath(reference), Fidelity.Unmapped, origin);
            return null;
        }

        var failure = ReferenceFailure.NoLiteral;
        if (Literal(reference.Element) is var (text, declaredType))
        {
            var lookup = Locate(reference.Owner, text);
            var target = lookup.Target;
            failure = target is null ? lookup.Failure
                : !Allows(reference.Element, text, declaredType, expectedType, target) ? ReferenceFailure.WrongType
                : inside.Contains(target) ? ReferenceFailure.Cycle
                : ReferenceFailure.None;
            if (failure == ReferenceFailure.None)
            {
                return target;
            }
        }

        Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnresolvedReference, Message(failure), DiagnosticPath(reference), Fidelity.Unmapped, origin);
        return null;
    }

    /// <summary>
    /// Returns whether the resources of the source positively name more than one subject (D4, design §1). Each
    /// <c>subject</c> or <c>patient</c> Reference is known by facts: the resource it resolves to and that resource's
    /// identity and identifiers; else the canonical identity it names (a relative one in the origin's REST base, or its
    /// text without one); an identifier, also from a conditional <c>Patient?identifier=system|value</c>. Two subjects
    /// conflict when they share no fact but have a fact of the same kind (the same identifier system): that proves two
    /// people. Subjects with nothing comparable are not a proven conflict.
    /// </summary>
    internal bool NamesSeveralSubjects()
    {
        List<HashSet<string>> subjects = [];
        foreach (var resource in _resources)
        {
            foreach (var name in (string[])["subject", "patient"])
            {
                if (R4Schema.Element(resource.ResourceType, name) is { IsCollection: false } element
                    && element.Types.Contains("Reference", StringComparer.Ordinal)
                    && resource.Json[name] is JsonObject reference
                    && SubjectFacts(resource, reference) is { Count: > 0 } facts
                    && !subjects.Exists(known => known.SetEquals(facts)))
                {
                    if (subjects.Exists(known => !known.Overlaps(facts) && known.Any(fact => facts.Any(other => Kind(fact) == Kind(other)))))
                    {
                        return true;
                    }

                    subjects.Add(facts);
                }
            }
        }

        return false;

        static string Kind(string fact) => fact[..fact.IndexOf('\n', StringComparison.Ordinal)];
    }

    /// <summary>
    /// Returns the wire form of a source element for the data-type converters (C-DT@1): the exact JSON of the value (a
    /// choice's typed fragment, a primitive's JSON value) and, for a primitive, its aligned <c>_</c> sibling. Null when
    /// the element is not source data or has no value (a primitive with only metadata). The JSON is a copy.
    /// </summary>
    public FhirValue? ValueOf(SourceElement element)
    {
        if (Locate(element.Element.Location) is not { } wire || wire.Value is null || element.Element.InstanceType is not { Length: > 0 } type)
        {
            return null;
        }

        return new FhirValue(type, FhirVersion.R4, wire.Value.DeepClone(), wire.Sibling?.DeepClone().AsObject());
    }

    /// <summary>Returns the diagnostic path of a source element: its view location with a bare resource named by its type.</summary>
    internal string DiagnosticPath(SourceElement element) => SourcePath.ForDiagnostics(element.Element.Location, _bareType);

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
    private List<SourceElement>? Run(SourceQuery query, Ignixa.FhirPath.Expressions.Expression? segment, SourceElement input, EvaluationContext context, SourceReadOrigin origin)
    {
        if (segment is null)
        {
            return [input];
        }

        try
        {
            return [.. _evaluator.Evaluate(input.Element, segment, context).Select(element => new SourceElement(element, OwnerOf(element) ?? input.Owner))];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The evaluator is a third-party component: whatever it throws for this input, the read fails closed. The
            // work meter stops it the same way, and is reported once.
            var spent = _work > SourceLimits.MaxWork;
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, spent ? FhirConnectIssueCodes.MappingLimit : FhirConnectIssueCodes.FhirPath,
                spent ? $"the conversion's FHIRPath reads take more than {SourceLimits.MaxWork} steps, so this and later reads are not made" : EvaluationFailedMessage,
                query.Text, Fidelity.Unmapped, origin);
            return null;
        }
    }

    // Meters FHIRPath work as it happens: one step per evaluated node and one per result it produced.
    private void Charge(NodeEvaluationEntry entry)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _work += 1 + (entry.Results?.Count ?? 0);
        if (_work > SourceLimits.MaxWork)
        {
            throw new InvalidOperationException("The FHIRPath work budget is spent.");
        }
    }

    private ReferenceLookup Locate(SourceResource origin, string text)
    {
        if (text.StartsWith('#'))
        {
            var container = origin.Container ?? origin;
            if (text.Length == 1)
            {
                return origin.Container is { } owner ? ReferenceLookup.Hit(owner) : ReferenceLookup.Fail(ReferenceFailure.NotFound);
            }

            return container.Contained.Where(contained => contained.Id == text[1..]).Take(2).ToList() switch
            {
                [] => ReferenceLookup.Fail(ReferenceFailure.NotFound),
                [var only] => ReferenceLookup.Hit(only),
                _ => ReferenceLookup.Fail(ReferenceFailure.Ambiguous),
            };
        }

        return origin.Namespace is { } index ? index.Find(text, origin.ServiceBase) : ReferenceLookup.Fail(ReferenceFailure.NotFound);
    }

    // What a subject Reference is known by, as "kind\nvalue" facts (never published).
    private HashSet<string> SubjectFacts(SourceResource resource, JsonObject reference)
    {
        HashSet<string> facts = new(StringComparer.Ordinal);
        AddIdentifier(facts, reference["identifier"]);
        if (reference["reference"] is not JsonValue literal)
        {
            return facts;
        }

        var text = literal.GetValue<string>();
        if (Locate(resource, text).Target is { } subject)
        {
            facts.Add("resource\n" + subject.Ordinal.ToString(CultureInfo.InvariantCulture));
            if (subject.FullUrl is { } fullUrl)
            {
                facts.Add("uri\n" + ReferenceIdentity.Key(fullUrl));
            }
            else if (subject.Id is { } id)
            {
                facts.Add(subject.ServiceBase is { } subjectBase ? "uri\n" + ReferenceIdentity.Key($"{subjectBase}{subject.ResourceType}/{id}") : $"text\n{subject.ResourceType}/{id}");
            }

            foreach (var identifier in subject.Json["identifier"] as JsonArray ?? [])
            {
                AddIdentifier(facts, identifier);
            }

            return facts;
        }

        var versionless = ReferenceIdentity.WithoutHistory(text);
        if (ConditionalIdentifier().Match(text) is { Success: true } conditional)
        {
            facts.Add($"identifier:{Uri.UnescapeDataString(conditional.Groups["system"].Value)}\n{Uri.UnescapeDataString(conditional.Groups["value"].Value)}");
        }
        else
        {
            facts.Add(text.StartsWith('#') ? $"local\n{(resource.Container ?? resource).Ordinal}{text}"
                : UriIdentity.HasScheme(versionless) ? "uri\n" + ReferenceIdentity.Key(versionless)
                : BundleSourceIndex.RelativeType(versionless) is not null && resource.ServiceBase is { } serviceBase ? "uri\n" + ReferenceIdentity.Key(serviceBase + versionless)
                : "text\n" + versionless);
        }

        return facts;

        static void AddIdentifier(HashSet<string> facts, JsonNode? identifier)
        {
            if (identifier?["value"] is JsonValue value)
            {
                facts.Add($"identifier:{(identifier["system"] is JsonValue system ? system.GetValue<string>() : string.Empty)}\n{value.GetValue<string>()}");
            }
        }
    }

    [GeneratedRegex(@"\A/?[A-Z][A-Za-z]+\?identifier=(?<system>[^|&]+)\|(?<value>[^&]+)\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ConditionalIdentifier();

    // The view holds only schema-approved names, so an element's location is a path of names and indices in it.
    private static IElement Navigate(IElement root, string viewPath)
    {
        var element = root;
        foreach (var (name, index) in Steps(viewPath).Skip(1))
        {
            element = element.Children(name)[index ?? 0];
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
