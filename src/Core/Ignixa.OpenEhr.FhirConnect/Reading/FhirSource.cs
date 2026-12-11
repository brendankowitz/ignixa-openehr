// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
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
internal sealed class FhirSource
{
    private const string EvaluationFailedMessage = "the FHIRPath read could not be evaluated, so nothing is read";

    private readonly FhirPathEvaluator _evaluator = new();
    private readonly Dictionary<string, SourceResource> _byViewPath = new(StringComparer.Ordinal);
    private readonly JsonObject _view;
    private readonly string? _bareType;
    private readonly CancellationToken _cancellationToken;

    internal FhirSource(SourceResource root, IReadOnlyList<SourceResource> entries, IReadOnlyList<SourceResource> resources,
        SourceDiagnostics diagnostics, string? bareType, CancellationToken cancellationToken)
    {
        _view = root.Json;
        _bareType = bareType;
        _cancellationToken = cancellationToken;
        Diagnostics = diagnostics;
        Entries = entries;
        var element = new ResourceJsonNode(_view, FhirVersion.R4).ToElement(R4Schema.Schema);
        root.Attach(new SourceElement(element, root));
        Root = root.Element;
        _byViewPath[root.ViewPath] = root;
        foreach (var resource in resources.Where(resource => !ReferenceEquals(resource, root)))
        {
            resource.Attach(new SourceElement(Navigate(element, resource.ViewPath), resource));
            _byViewPath[resource.ViewPath] = resource;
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
        return new FhirSource(bundle, [], [], diagnostics, null, cancellationToken);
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
    /// <paramref name="scope"/>. Returns the matches in source order, or null when the read failed (it is reported).
    /// </summary>
    /// <param name="trail">The resources the traversal is inside; references back to them are cycles.</param>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public IReadOnlyList<SourceElement>? Evaluate(SourceQuery query, SourceElement focus, SourceScope scope, ReferenceTrail trail, SourceReadOrigin origin)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var (resourceVariable, fhirRootVariable) = SourceQuery.VariableNames;
        var context = new FhirEvaluationContext()
            .WithEnvironmentVariable(resourceVariable, scope.Resource.Element)
            .WithEnvironmentVariable(fhirRootVariable, scope.FhirRoot.Element)
            .WithNodeEvaluationHandler(_ => _cancellationToken.ThrowIfCancellationRequested());
        try
        {
            return [.. _evaluator.Evaluate(focus.Element, query.Expression, context).Select(element => new SourceElement(element, OwnerOf(element) ?? focus.Owner))];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The evaluator is a third-party component: whatever it throws for this input, the read fails closed.
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirPath, EvaluationFailedMessage, query.Text, Fidelity.Unmapped, origin);
            return null;
        }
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
