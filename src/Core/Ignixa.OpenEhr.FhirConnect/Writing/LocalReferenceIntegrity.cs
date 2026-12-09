// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Checks local References against the contained ids actually emitted by one owner, never another Bundle entry.</summary>
internal sealed class LocalReferenceIntegrity(ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity.Entry? bundleEntry = null)
{
    private readonly List<(JsonObject Reference, string Fragment, FhirWriteOrigin Origin, bool Linked)> _references = [];
    private readonly HashSet<string> _ambiguous = new(StringComparer.Ordinal);
    private List<(JsonNode Part, Func<bool> Keep)>? _embedded;
    private List<SuppliedBundle>? _nestedBundles;

    public void DisplacedId(string id) => _ambiguous.Add(id);

    public void Record(JsonObject reference, FhirWriteOrigin origin, bool linked) => Record(reference, origin, linked, bundleEntry);

    private void Record(JsonObject reference, FhirWriteOrigin origin, bool linked, BundleReferenceIntegrity.Entry? source)
    {
        if (reference["reference"] is JsonValue value && value.TryGetValue<string>(out var text))
        {
            if (text.StartsWith('#'))
            {
                _references.Add((reference, text[1..], origin, linked));
            }
            else
            {
                source?.Record(reference, text, origin);
            }
        }
    }

    // Primitive-element metadata and already-built Bundle entries arrive as JSON, not WriteNodes.
    // Follow schema types so an unrelated URI or text beginning with '#' is never treated as a Reference.
    public void Collect(JsonObject node, string definition, FhirWriteOrigin origin) => Collect(node, definition, origin, bundleEntry, null);

    private void Collect(JsonObject node, string definition, FhirWriteOrigin origin, BundleReferenceIntegrity.Entry? source, SuppliedBundle? scope)
    {
        var memberResource = false;
        if (definition == "Bundle")
        {
            scope = new SuppliedBundle(node, source, issues);
            (_nestedBundles ??= []).Add(scope);
            source = scope.Header;
        }
        else if (definition == "Bundle.entry" && scope is not null && node["resource"] is JsonObject childResource
            && StringField(childResource, "resourceType") is { } type)
        {
            source = scope.AddMember(node, childResource, type, origin);
            memberResource = true;
        }
        else if (definition == "Reference")
        {
            Record(node, origin, linked: false, source);
        }

        foreach (var (key, value) in node)
        {
            if (value is not (JsonObject or JsonArray))
            {
                continue;
            }

            var metadata = key.StartsWith('_');
            if (R4Schema.ElementForJsonKey(definition, metadata ? key[1..] : key) is not { } field)
            {
                continue;
            }

            var childDefinition = metadata ? "Element" : R4Schema.ChildDefinitionPath(definition, field.Element, field.Type);
            if (value is JsonObject single)
            {
                Visit(single);
            }
            else
            {
                foreach (var child in ((JsonArray)value).OfType<JsonObject>())
                {
                    Visit(child);
                }
            }

            void Visit(JsonObject child)
            {
                if (!field.Element.HoldsResources)
                {
                    Collect(child, childDefinition, origin, source, scope);
                }
                else if (child["resourceType"] is JsonValue type && type.TryGetValue<string>(out var resourceType))
                {
                    if (key == "contained")
                    {
                        Collect(child, resourceType, origin, source, null);
                    }
                    else if (!memberResource || key != "resource")
                    {
                        (_embedded ??= []).Add((child, PrepareSupplied(child, resourceType, origin, issues, source)));
                    }
                }
            }
        }
    }

    public static bool CheckSupplied(JsonObject resource, string type, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity.Entry? bundleEntry = null)
    {
        var keep = PrepareSupplied(resource, type, origin, issues, bundleEntry);
        if (bundleEntry is not null)
        {
            bundleEntry.Recheck = keep;
        }

        return keep();
    }

    internal static string? StringField(JsonObject obj, string key) => obj[key] is JsonValue field && field.TryGetValue<string>(out var text) ? text : null;

    private static Func<bool> PrepareSupplied(JsonObject resource, string type, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity.Entry? bundleEntry)
    {
        var labels = CommittedSecurityLabel.Snapshot(resource, origin);
        var contained = resource["contained"] as JsonArray;
        var children = contained?.OfType<JsonObject>().Select(c => (Owner: c, Labels: CommittedSecurityLabel.Snapshot(c, origin)))
            .Where(c => c.Labels.Count != 0).ToList() ?? [];
        var integrity = new LocalReferenceIntegrity(issues, bundleEntry);
        integrity.Collect(resource, type, origin);

        return Keep;

        bool Keep()
        {
            foreach (var nested in integrity._nestedBundles ?? [])
            {
                nested.Prune();
            }

            integrity._embedded?.RemoveAll(part =>
            {
                if (part.Keep())
                {
                    return false;
                }

                Remove(part.Part, resource);
                return true;
            });

            // Removing a supplied child can invalidate another local Reference, including one in a label.
            bool removed;
            do
            {
                integrity.Apply(resource);
                removed = false;
                children.RemoveAll(child =>
                {
                    if (CommittedSecurityLabel.Preserved(child.Owner, child.Labels, issues))
                    {
                        return false;
                    }

                    if (child.Owner.Parent == contained)
                    {
                        Remove(child.Owner, resource);
                        removed = true;
                    }

                    return true; // Report the loss once, including when pruning already removed the empty child.
                });
            }
            while (removed);

            return CommittedSecurityLabel.Preserved(resource, labels, issues);
        }
    }

    // A supplied Bundle has its own entry namespace, even when it is itself a contained resource.
    // Keep each entry's wrapper (and its fullUrl) together with its resource until omissions stabilize.
    private sealed class SuppliedBundle
    {
        private readonly JsonObject _root;
        private readonly BundleReferenceIntegrity.Entry? _enclosing;
        private readonly ICollection<FhirConnectIssue> _issues;
        private readonly BundleReferenceIntegrity _graph;
        private readonly List<(JsonObject Wrapper, BundleReferenceIntegrity.Entry State)> _members = [];

        public SuppliedBundle(JsonObject root, BundleReferenceIntegrity.Entry? enclosing, ICollection<FhirConnectIssue> issues)
        {
            (_root, _enclosing, _issues) = (root, enclosing, issues);
            _graph = new(issues);
            Header = _graph.Add(null, null, null, enclosing);
            Header.Resource = root;
            Header.Recheck = static () => true; // The enclosing resource check owns the header's label commitments.
        }

        public BundleReferenceIntegrity.Entry Header { get; }

        public BundleReferenceIntegrity.Entry AddMember(JsonObject wrapper, JsonObject resource, string type, FhirWriteOrigin origin)
        {
            var state = _graph.Add(type, StringField(resource, "id"), StringField(wrapper, "fullUrl"), _enclosing);
            state.Resource = resource;
            state.WrapperRoot = _root;
            state.Recheck = PrepareSupplied(resource, type, origin, _issues, state);
            _members.Add((wrapper, state));
            return state;
        }

        public void Prune()
        {
            foreach (var (_, state) in _members)
            {
                if (state.Resource is not null && !state.Recheck!())
                {
                    state.Resource = null;
                }
            }

            _graph.Prune();
            foreach (var (wrapper, state) in _members)
            {
                if (state.Resource is null && wrapper.Parent is not null)
                {
                    Remove(wrapper, _root);
                }
            }
        }
    }

    public static IEnumerable<(string Fragment, FhirWriteOrigin Origin, string Path)> MetadataLiterals(WriteNode node)
    {
        if (node.PrimitiveElement is not { } metadata)
        {
            yield break;
        }

        var collector = new LocalReferenceIntegrity([]);
        collector.Collect(metadata.Content, "Element", metadata.Origin);
        foreach (var literal in collector._references)
        {
            yield return (literal.Fragment, literal.Origin, PathOf(literal.Reference, metadata.Content, out _, ContainedIdentities.PathOf(node, metadata: true))!);
        }
    }

    public bool Apply(JsonObject resource)
    {
        if (_references.Count == 0)
        {
            return false;
        }

        // Removing the last content of a contained resource can invalidate another Reference. Only
        // deletions are possible here; never renumber surviving ids and thereby retarget literal links.
        var changed = false;
        int before;
        do
        {
            var contained = resource["contained"] as JsonArray;
            before = contained?.Count ?? 0;
            HashSet<string> ids = new(StringComparer.Ordinal);
            HashSet<string> duplicates = new(StringComparer.Ordinal);
            foreach (var child in contained?.OfType<JsonObject>() ?? [])
            {
                if (child["id"] is JsonValue value && value.TryGetValue<string>(out var id) && !ids.Add(id))
                {
                    duplicates.Add(id);
                }
            }

            foreach (var (reference, fragment, origin, linked) in _references)
            {
                if (fragment.Length != 0 && ids.Contains(fragment) && !duplicates.Contains(fragment) && (linked || !_ambiguous.Contains(fragment)))
                {
                    continue;
                }

                if (PathOf(reference, resource, out var inContained) is not { } path)
                {
                    continue;
                }

                if (fragment.Length == 0 && inContained)
                {
                    continue; // R4 permits '#' in a contained resource to refer to its container.
                }

                issues.Add(WriteFailure.OmittedReference.ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
                Remove(reference, resource);
                changed = true;
            }
        }
        while (before != ((resource["contained"] as JsonArray)?.Count ?? 0));
        return changed;
    }

    // Numbered resources were all reachable through writer links. Removing a whole Reference can
    // also remove a nested link (in its extensions or identifier); an orphan cycle is not a root.
    public void TrimNumberedOrphans(JsonObject resource)
    {
        if (resource["contained"] is not JsonArray contained)
        {
            return;
        }

        var targets = contained.OfType<JsonObject>().ToDictionary(c => (string)c["id"]!, StringComparer.Ordinal);
        var edges = _references.Where(r => targets.ContainsKey(r.Fragment))
            .ToLookup(r => OwnerOf(r.Reference), r => targets[r.Fragment]);
        Stack<JsonObject> pending = new([resource]);
        HashSet<JsonObject> reached = [];
        while (pending.TryPop(out var source))
        {
            if (reached.Add(source))
            {
                foreach (var target in edges[source])
                {
                    pending.Push(target);
                }
            }
        }

        for (var i = contained.Count - 1; i >= 0; i--)
        {
            if (!reached.Contains(contained[i]!.AsObject()))
            {
                contained.RemoveAt(i);
            }
        }

        if (contained.Count == 0)
        {
            resource.Remove("contained");
        }

        JsonNode? OwnerOf(JsonNode node)
        {
            for (JsonNode? current = node; current is not null; current = current.Parent)
            {
                if (current == resource || current.Parent == contained)
                {
                    return current;
                }
            }

            return null;
        }
    }

    internal static string? PathOf(JsonObject reference, JsonObject resource, out bool inContained, string? rootPath = null)
    {
        Stack<string> parts = new(["reference"]);
        inContained = false;
        var contained = resource["contained"] as JsonArray;
        for (JsonNode? node = reference; node is not null; node = node.Parent)
        {
            inContained = contained is not null && node.Parent == contained;
            if (inContained || node == resource)
            {
                parts.Push(rootPath ?? (string)node["resourceType"]!);
                return string.Join('.', parts);
            }

            if (node.Parent is JsonObject)
            {
                parts.Push(node.GetPropertyName());
            }
        }

        return null; // An enclosing Reference was already suppressed.
    }

    // R4 ext-1: id, url and their metadata cannot stand in for a value or a child Extension.
    // A primitive value can legitimately consist of its element metadata (_valueString, for example).
    internal static bool HasExtensionContent(JsonObject extension) =>
        extension["extension"] is JsonArray { Count: > 0 } || extension.Any(p => p.Value is not null
            && (p.Key.StartsWith("value", StringComparison.Ordinal) || p.Key.StartsWith("_value", StringComparison.Ordinal))
            && R4Schema.ElementForJsonKey("Extension", p.Key.TrimStart('_'))?.Element.Name == "value");

    internal static void Remove(JsonNode node, JsonObject resource)
    {
        while (node != resource && node.Parent is { } parent)
        {
            if (parent is JsonArray array)
            {
                if (array.Parent is JsonObject && array.GetPropertyName().StartsWith('_'))
                {
                    array[node.GetElementIndex()] = null; // Preserve alignment with the primitive value array.
                    if (array.Any(item => item is not null))
                    {
                        return;
                    }
                }
                else
                {
                    array.Remove(node);
                    if (array.Count != 0)
                    {
                        return;
                    }
                }
            }
            else
            {
                var obj = (JsonObject)parent;
                obj.Remove(node.GetPropertyName());
                var emptyExtension = obj.Parent is JsonArray { Parent: JsonObject } siblings
                    && siblings.GetPropertyName() is "extension" or "modifierExtension" && !HasExtensionContent(obj);
                if (obj.Count != 0 && !emptyExtension && !(obj.Parent == resource["contained"] && obj.All(p => p.Key is "id" or "resourceType")))
                {
                    return;
                }
            }

            node = parent;
        }
    }
}
