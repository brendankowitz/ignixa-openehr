// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Checks local References against the contained ids actually emitted by one owner, never another Bundle entry.</summary>
internal sealed class LocalReferenceIntegrity(ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity.Entry? bundleEntry = null)
{
    private readonly List<(JsonObject Reference, string Fragment, FhirWriteOrigin Origin, bool Linked)> _references = [];
    private readonly HashSet<string> _ambiguous = new(StringComparer.Ordinal);
    private (JsonArray Members, int Count, Dictionary<string, bool> UniqueIds)? _containedIndex;
    private List<Func<bool>>? _embedded;
    private List<SuppliedBundle>? _nestedBundles;
    private List<(JsonObject Owner, IReadOnlyList<CommittedSecurityLabel> Labels)>? _commitments;
    private bool _rejectedChild;

    // Set for the entry wrappers of a contained Bundle: they lie inside a contained resource, where R4 lets '#' name its container.
    private bool _bareFragmentNamesContainer;

    public void DisplacedId(string id) => _ambiguous.Add(id);

    public void Record(JsonObject reference, FhirWriteOrigin origin, bool linked) => Record(reference, origin, linked, bundleEntry);

    private void Record(JsonObject reference, FhirWriteOrigin origin, bool linked, BundleReferenceIntegrity.Entry? source)
    {
        if (reference["reference"] is JsonValue value && value.TryGetValue<string>(out var text))
        {
            if (text.StartsWith('#', StringComparison.Ordinal))
            {
                if (source?.Root.TryChargeReference(origin, "Reference.reference") != false)
                {
                    _references.Add((reference, text[1..], origin, linked));
                }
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

    private void Collect(JsonObject node, string definition, FhirWriteOrigin origin, BundleReferenceIntegrity.Entry? source, SuppliedBundle? scope, bool memberResource = false)
    {
        if (definition == "Bundle")
        {
            scope = new SuppliedBundle(node, source, issues, origin);
            (_nestedBundles ??= []).Add(scope);
            if (scope.Exhausted)
            {
                return;
            }

            source = scope.Header;
        }
        else if (definition == "Bundle.entry" && scope is not null)
        {
            scope.Register(node, origin);
            return; // The member owns validation and traversal of its wrapper.
        }
        else if (definition == "Reference")
        {
            Record(node, origin, linked: false, source);
        }

        foreach (var (key, value) in node)
        {
            if (source?.Root.Exhausted == true)
            {
                return; // A preceding field may have registered an embedded Bundle in the shared graph.
            }

            var metadata = key.StartsWith('_', StringComparison.Ordinal);
            if (R4Schema.ElementForJsonKey(definition, metadata ? key[1..] : key) is not { } field)
            {
                continue;
            }

            // Publication boundaries: resources, extensions and the entry wrappers of a Bundle. A malformed array would
            // hide children from Visit; a singleton in place of the array would escape ancestor pruning and wrapper
            // removal, which work on arrays, so a withheld member could be left behind in it.
            var childDefinition = metadata ? "Element" : R4Schema.ChildDefinitionPath(definition, field.Element, field.Type);
            var wrappers = !metadata && childDefinition == "Bundle.entry";
            if ((field.Element.HoldsResources || field.Type == "Extension" || wrappers) && (metadata || (field.Element.IsCollection
                ? value is not JsonArray items || (!wrappers && items.Any(item => item is not JsonObject))
                : value is not JsonObject)))
            {
                var kind = field.Element.HoldsResources ? "a resource-valued field" : wrappers ? "a Bundle entry field" : "an Extension field";
                issues.Add(WriteFailure.Schema($"{kind} has malformed content, so its owner is omitted")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, definition + "." + field.Element.Name));
                _rejectedChild = true;
                continue;
            }

            if (value is JsonObject single)
            {
                Visit(single);
            }
            else if (value is JsonArray array)
            {
                foreach (var item in array)
                {
                    if (source?.Root.Exhausted == true)
                    {
                        return;
                    }

                    if (item is JsonObject child)
                    {
                        Visit(child);
                    }
                    else if (wrappers)
                    {
                        // Validate shape in registration order, not by scanning past the entry budget.
                        issues.Add(WriteFailure.Schema("a Bundle entry field has malformed content, so its owner is omitted")
                            .ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry"));
                        _rejectedChild = true;
                        break;
                    }
                }
            }

            void Visit(JsonObject child)
            {
                if (!field.Element.HoldsResources)
                {
                    // A supplied entry bypasses the value importer. Check its projected wire content
                    // before admission, without dropping part of a supplied Coding or publishing its owner.
                    if (childDefinition == "Extension" && ExtensionBodyProblem(child) is { } problem)
                    {
                        issues.Add(WriteFailure.Schema(problem)
                            .ToIssue(FhirConnectIssueSeverity.Warning, origin, definition + "." + field.Element.Name));
                        _rejectedChild = true;
                        return;
                    }

                    Collect(child, childDefinition, origin, source, scope);
                }
                else if (!memberResource || key != "resource")
                {
                    var contained = key == "contained";
                    if (!MemberAdmission.AdmitMember(child, origin, issues, contained: contained))
                    {
                        _rejectedChild = true;
                        return;
                    }

                    var type = (string)child["resourceType"]!;
                    if (contained)
                    {
                        CollectResource(child, type, origin, source);
                    }
                    else
                    {
                        (_embedded ??= []).Add(PrepareSupplied(child, type, origin, issues, source));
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
        // Before the owner's labels are snapshot, so its final label check also covers the moved Codings.
        if (!SuppliedContainedLabels.Lift(resource, type, origin, issues))
        {
            return static () => false;
        }

        var integrity = new LocalReferenceIntegrity(issues, bundleEntry);
        integrity.CollectResource(resource, type, origin, bundleEntry);
        if (integrity._rejectedChild)
        {
            return static () => false;
        }

        return Keep;

        bool Keep()
        {
            if (!integrity.KeepChildren())
            {
                return false;
            }

            integrity.Apply(resource);
            return bundleEntry?.Root.Exhausted != true && integrity._commitments?.All(c => CommittedSecurityLabel.Preserved(c.Owner, c.Labels, issues)) != false;
        }
    }

    private void CollectResource(JsonObject resource, string type, FhirWriteOrigin origin, BundleReferenceIntegrity.Entry? source)
    {
        var labels = CommittedSecurityLabel.Snapshot(resource, origin);
        if (labels.Count != 0)
        {
            (_commitments ??= []).Add((resource, labels));
        }

        Collect(resource, type, origin, source, null);
    }

    // A supplied Bundle has its own entry namespace, even when it is itself a contained resource.
    // Keep each entry's wrapper (and its fullUrl) together with its resource until omissions stabilize.
    private sealed class SuppliedBundle
    {
        private readonly JsonObject _root;
        private readonly ICollection<FhirConnectIssue> _issues;
        private readonly BundleReferenceIntegrity _graph;
        private readonly List<(JsonObject Wrapper, JsonObject? Resource, BundleReferenceIntegrity.Entry State, Func<bool> KeepWrapper)> _members = [];
        private List<JsonObject>? _ambiguousWrappers;
        private readonly FhirWriteOrigin _origin;
        private readonly bool _contained;
        private bool _admitted;

        public SuppliedBundle(JsonObject root, BundleReferenceIntegrity.Entry? enclosing, ICollection<FhirConnectIssue> issues, FhirWriteOrigin origin)
        {
            (_root, _issues, _origin) = (root, issues, origin);
            _contained = root.Parent is JsonArray { Parent: JsonObject } holder && holder.GetPropertyName() == "contained";
            _graph = new(issues, enclosing);
            Header = _graph.TryCharge(origin) ? _graph.RegisterUnidentifiedSource(root) : null;
        }

        public BundleReferenceIntegrity.Entry? Header { get; }

        public bool Exhausted => _graph.Exhausted;

        public void Register(JsonObject wrapper, FhirWriteOrigin origin)
        {
            if (!_graph.TryCharge(origin))
            {
                return; // Charged before anything is allocated or read for the wrapper.
            }

            JsonObject? resource;
            string? type, id, claim;
            try
            {
                resource = wrapper["resource"] as JsonObject;
                type = resource is null ? null : StringField(resource, "resourceType");
                id = resource is null ? null : StringField(resource, "id");
                claim = StringField(wrapper, "fullUrl");
            }
            catch (ArgumentException)
            {
                _graph.AddOmittedWrapper(JsonSerializer.SerializeToElement(wrapper), origin);
                if (Exhausted)
                {
                    return;
                }

                (_ambiguousWrappers ??= []).Add(wrapper);
                _issues.Add(WriteFailure.Schema("the entry has duplicate members, so it is omitted")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry"));
                return;
            }

            if (claim is null && wrapper.ContainsKey("fullUrl"))
            {
                _issues.Add(WriteFailure.InvalidValue("the entry fullUrl is not a string, so the entry gets no fullUrl")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.fullUrl"));
            }

            var fullUrl = BundleFullUrl.Validate(claim, origin, _issues);
            var state = resource is null ? _graph.RegisterUnidentifiedSource(_root) : _graph.Register(type, id, fullUrl);
            var metadata = new LocalReferenceIntegrity(_issues, state) { _bareFragmentNamesContainer = _contained };
            var path = "Bundle.entry.fullUrl";
            try
            {
                if (!MemberAdmission.ValidElement(wrapper, "_fullUrl", origin))
                {
                    RejectWrapper();
                    return;
                }

                path = "Bundle.entry";
                metadata.Collect(wrapper, path, origin, state, scope: null, memberResource: resource is not null);
                if (Exhausted)
                {
                    return;
                }
            }
            catch (ArgumentException)
            {
                RejectWrapper();
                return;
            }

            // Without a resource there is no identity to admit, but an invalid fullUrl is still not published,
            // as its issue says: drop it with its metadata, as admission does for a wrapper with a resource.
            if (resource is null && fullUrl?.Candidate is null && wrapper.Remove("fullUrl"))
            {
                wrapper.Remove("_fullUrl");
            }

            state.WrapperRoot = _root;
            state.Recheck = KeepWrapper;
            _members.Add((wrapper, resource, state, KeepWrapper));

            bool KeepWrapper()
            {
                if (!metadata.KeepChildren())
                {
                    return false;
                }

                metadata.Apply(_root);
                return !Exhausted;
            }

            void RejectWrapper()
            {
                state.Withhold();
                (_ambiguousWrappers ??= []).Add(wrapper);
                _issues.Add(WriteFailure.Schema("the entry has malformed wrapper metadata, so it is omitted")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
            }
        }

        public void Prune()
        {
            if (Exhausted)
            {
                return; // No member is admitted or pruned once the whole Bundle is withheld.
            }

            if (_ambiguousWrappers is { } rejected)
            {
                RemoveWrappers(rejected);
                _ambiguousWrappers = null;
            }

            if (!_admitted)
            {
                foreach (var (wrapper, resource, state, keepWrapper) in _members)
                {
                    if (resource is null)
                    {
                        // A resource-less wrapper (response.outcome) has no identity to admit, but its
                        // traversal prunes any Bundle it holds and so produces that Bundle's unresolved
                        // absolute edges. They must exist before this namespace resolves and forwards its
                        // own: an enclosing namespace looks again only after it withholds another entry.
                        var keep = keepWrapper();
                        if (Exhausted)
                        {
                            return;
                        }

                        if (!keep)
                        {
                            state.Withhold();
                        }

                        continue;
                    }

                    bool CheckMember()
                    {
                        var keepResource = PrepareSupplied(resource, (string)resource["resourceType"]!, _origin, _issues, state);
                        if (Exhausted)
                        {
                            return false;
                        }

                        state.Recheck = () => keepWrapper() && keepResource();
                        return state.Recheck();
                    }

                    var admitted = MemberAdmission.AdmitMember(resource, _origin, _issues, state, CheckMember);
                    if (Exhausted)
                    {
                        return; // Do not admit a sibling or compact against the now partial index.
                    }

                    if (admitted && state.PublishedFullUrl is null && wrapper.Remove("fullUrl"))
                    {
                        wrapper.Remove("_fullUrl");
                    }
                }
                _admitted = true;
            }

            _graph.Prune();
            if (!Exhausted)
            {
                RemoveWrappers([.. _members.Where(member => member.State.Resource is null && member.Wrapper.Parent is not null).Select(member => member.Wrapper)]);
            }
        }

        // One pass over Bundle.entry, however many wrappers go: removing them one by one from the front of the same
        // array would shift every later wrapper each time. An emptied entry array is removed, as Remove does.
        private void RemoveWrappers(IReadOnlyCollection<JsonObject> wrappers)
        {
            if (wrappers.Count == 0 || _root["entry"] is not JsonArray entries)
            {
                return;
            }

            HashSet<JsonNode> omitted = [.. wrappers];
            entries.RemoveAll(item => item is not null && omitted.Contains(item));
            if (entries.Count == 0)
            {
                _root.Remove("entry");
            }
        }
    }

    private bool KeepChildren()
    {
        if (bundleEntry?.Root.Exhausted == true)
        {
            return false;
        }

        foreach (var nested in _nestedBundles ?? [])
        {
            nested.Prune();
            if (nested.Exhausted)
            {
                return false;
            }
        }

        return !_rejectedChild && _embedded?.Any(keep => !keep()) != true;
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
            if (!TryIndexContained(resource, contained))
            {
                return changed;
            }

            ReferenceRemovalBatch? drops = null;
            foreach (var (reference, fragment, origin, linked) in _references)
            {
                if (bundleEntry?.Root.TryChargeReference(origin, "Reference.reference") == false)
                {
                    return changed;
                }

                if (fragment.Length != 0 && _containedIndex?.UniqueIds.GetValueOrDefault(fragment) == true && (linked || !_ambiguous.Contains(fragment)))
                {
                    continue;
                }

                if (PathOf(reference, resource, out var inContained) is not { } path)
                {
                    continue;
                }

                if (fragment.Length == 0 && (inContained || _bareFragmentNamesContainer))
                {
                    continue; // R4 permits '#' in a contained resource to refer to its container.
                }

                drops ??= new ReferenceRemovalBatch(bundleEntry?.Root, issues, WriteFailure.OmittedReference);
                if (!drops.TryAdd(reference, resource, origin, path))
                {
                    return changed;
                }
            }

            if (drops is not null)
            {
                if (!drops.Apply())
                {
                    return changed;
                }

                changed = true;
            }
        }
        while (before != ((resource["contained"] as JsonArray)?.Count ?? 0));
        return changed;
    }

    private bool TryIndexContained(JsonObject resource, JsonArray? contained)
    {
        if (contained is null)
        {
            _containedIndex = null;
            return true;
        }

        // After emission, pruning can only delete members; it never replaces a slot or rewrites an id.
        // Changes elsewhere in the resource do not invalidate this owner's index.
        if (_containedIndex is { } cached && cached.Members == contained && cached.Count == contained.Count)
        {
            return true;
        }

        if (bundleEntry?.Root.TryChargeContainedIndex(contained.Count, _references[0].Origin, (string)resource["resourceType"]! + ".contained") == false)
        {
            return false;
        }

        Dictionary<string, bool> uniqueIds = new(StringComparer.Ordinal);
        foreach (var child in contained.OfType<JsonObject>())
        {
            if (StringField(child, "id") is { } id && !uniqueIds.TryAdd(id, true))
            {
                uniqueIds[id] = false;
            }
        }

        _containedIndex = (contained, contained.Count, uniqueIds);
        return true;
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
    internal static bool HasExtensionContent(JsonObject extension) => HasChildExtensions(extension) || HasExtensionValue(extension);

    // R4 ext-1: exactly one of a value and child extensions. Refused, never repaired by dropping either. A branch that is
    // present counts as present even when malformed: an empty valueString beside child extensions is not "no value",
    // it is a malformed body that would still be published. So each present branch must be well-formed first: one
    // value[x] type (with or without its primitive metadata), each part with content; a non-empty array of non-empty
    // child objects (each child is checked in turn when it is visited).
    internal static string? ExtensionBodyProblem(JsonObject extension)
    {
        string? valueName = null;
        var valueWellFormed = true;
        foreach (var (key, value) in extension)
        {
            var metadata = key.StartsWith('_', StringComparison.Ordinal);
            var name = metadata ? key[1..] : key;
            if (!name.StartsWith("value", StringComparison.Ordinal)
                || R4Schema.ElementForJsonKey("Extension", name) is not { Element.Name: "value" } field)
            {
                continue;
            }

            if (valueName is not null && valueName != name)
            {
                return WriteFailure.MalformedExtensionBody; // Two value[x] types.
            }

            valueName = name;
            // A primitive value must have its JSON kind and lexical form (valueBoolean "true" is a string, not a boolean).
            valueWellFormed &= metadata || !R4Schema.IsPrimitive(field.Type)
                ? value is JsonObject && FhirJson.HasContent(value)
                : value is JsonValue scalar && PrimitiveText.HasJsonKind(field.Type, scalar) && PrimitiveText.IsLexicallyValid(field.Type, scalar);
        }

        var hasChildren = extension.TryGetPropertyValue("extension", out var children);
        var childrenWellFormed = !hasChildren || (children is JsonArray { Count: > 0 } items && items.All(child => child is JsonObject { Count: > 0 }));
        if ((valueName is not null && !valueWellFormed) || !childrenWellFormed)
        {
            return WriteFailure.MalformedExtensionBody;
        }

        return (valueName is not null, hasChildren) switch
        {
            (false, false) => WriteFailure.MissingExtensionBody,
            (true, true) => WriteFailure.BothExtensionBodies,
            _ => null,
        };
    }

    private static bool HasChildExtensions(JsonObject extension) =>
        extension["extension"] is JsonArray children && children.OfType<JsonObject>().Any(child => child.Count != 0);

    private static bool HasExtensionValue(JsonObject extension) => extension.Any(p => IsExtensionValue(p.Key, p.Value));

    private static bool IsExtensionValue(string key, JsonNode? value)
    {
        var metadata = key.StartsWith('_', StringComparison.Ordinal);
        var name = metadata ? key[1..] : key;
        if (!name.StartsWith("value", StringComparison.Ordinal)
            || R4Schema.ElementForJsonKey("Extension", name) is not { Element.Name: "value" } field)
        {
            return false;
        }

        return (metadata || !R4Schema.IsPrimitive(field.Type) ? value is JsonObject : value is JsonValue)
            && FhirJson.HasContent(value);
    }
}
