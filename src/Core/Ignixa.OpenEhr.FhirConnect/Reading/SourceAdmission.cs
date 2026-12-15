// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Reads the supplied JSON into a private snapshot that holds only what the R4 JSON wire form says, so FHIRPath over
/// it can only see schema elements of their declared types:
/// <list type="bullet">
/// <item>A member the schema does not define at its position (including a choice with an unknown type suffix) is
/// ignored and reported at its parent (Lossy); its name is never reported.</item>
/// <item>An element that does not have the R4 JSON form is omitted as a whole, all its repetitions and its <c>_</c>
/// sibling included, and reported at the element (Unmapped): two types of one choice; the wrong JSON kind or lexical
/// form for its type; a repeating element that is not a non-empty array of values, or a single one that is an array;
/// a null or empty object; a primitive whose <c>_</c> sibling is not an object, or whose repetitions and siblings are
/// not aligned; an object whose member names are not unique and well-formed.</item>
/// <item>A resource whose <c>id</c>, <c>meta</c> or <c>contained</c> has any such problem, or that holds a
/// <c>contained</c> member its type does not have (a Bundle's), is not read at all
/// (Unmapped): its identity or its security labels would otherwise be read wrongly. A contained resource that is
/// not read takes its container with it. When that refuses the whole source (the root, or a resource it contains), the
/// first issue saying why is the source's refusal (<see cref="SourceDiagnostics.AddRefusal"/>).</item>
/// <item>A modifier extension is not understood in v0.1, so what it modifies is not read (FHIR modifier semantics): a
/// resource with a <c>modifierExtension</c> is not read at all (and refuses the source when the source is refused without
/// it), and any other element with one (a backbone element, a Timing) is omitted as a whole, as an element without its R4
/// JSON form is.</item>
/// <item>Each position dropped from a resource that is read (an element without its R4 JSON form, a choice whose type
/// suffix R4 does not allow, an entry's or embedded resource that is not read) is retained in
/// <see cref="Rejections"/>: it reads as absent, but something was supplied there.</item>
/// </list>
/// Values are copied in their wire form (a decimal keeps its text), so the snapshot is independent of the caller's DOM.
/// Arrays keep every repetition or none, so snapshot indices are the supplied indices.
/// </summary>
/// <remarks>Owned by one read; not thread-safe.</remarks>
internal sealed class SourceAdmission(SourceDiagnostics diagnostics, string? bareType, CancellationToken cancellationToken)
{
    internal const string NotAResourceMessage = "the JSON is not an R4 resource (a concrete resourceType and unique, well-formed member names), so it is not read";
    private const string MalformedMessage = "the element does not have its R4 JSON form, so it is not read";
    private const string IdentityMessage = "the resource's id, metadata or contained resources do not have their R4 JSON form, so the resource is not read";
    private const string UnknownMessage = "a member the R4 schema does not define here is ignored";
    private const string ModifierExtension = "modifierExtension";
    private const string ModifiedResourceMessage = "the resource has a modifier extension, which may change the meaning of all of it and is not understood, so the resource is not read";
    private const string ModifiedMessage = "an occurrence of the element has a modifier extension, which may change its meaning and is not understood, so the element is not read";

    private readonly List<SourceResource> _resources = [];
    private int _ordinal;
    private int _nodes;
    private int _resourceCount;
    private string _rootViewPath = string.Empty;
    private (string ViewPath, string Message)? _limit;

    /// <summary>Gets every admitted resource in document order (a container before what it contains).</summary>
    public IReadOnlyList<SourceResource> Resources => _resources;

    /// <summary>Gets whether admission stopped at a per-call limit, so nothing of the source is read.</summary>
    public bool Exceeded => _limit is not null;

    /// <summary>Gets the schema positions admission dropped from the snapshot, which reads must not take as absence.</summary>
    public SourceRejections Rejections { get; } = new();

    /// <summary>
    /// Admits the root of the source. Past <see cref="SourceLimits.MaxNodes"/> visited values or
    /// <see cref="SourceLimits.MaxResources"/> entries and resources besides the root, admission stops at once: an index
    /// of only part of the source is never consulted, so nothing is read, and one <c>input-limit</c> error is reported.
    /// </summary>
    public SourceResource? AdmitRoot(JsonObject json, string viewPath, string failurePath)
    {
        _rootViewPath = viewPath;
        var root = Charge() ? AdmitResource(json, viewPath, failurePath, isRoot: true) : null;
        if (_limit is { } limit)
        {
            _resources.Clear();
            diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit, limit.Message, SourcePath.ForDiagnostics(limit.ViewPath, bareType));
            return null;
        }

        return root;
    }

    /// <summary>Returns the concrete R4 type the object's <c>resourceType</c> names, or null when it names none or the object cannot be read.</summary>
    public static string? ResourceTypeOf(JsonObject json) =>
        TryMembers(json, out var members)
        && StringOf(members.FirstOrDefault(member => member.Key == "resourceType").Value) is { } type
        && R4Schema.IsConcreteResource(type) ? type : null;

    // A supplied string's text, read without a serializer (see SourceScalar); null for anything else.
    private static string? StringOf(JsonNode? node) =>
        node is JsonValue value && SourceScalar.TryRead(value, out var scalar) && scalar.Kind == JsonValueKind.String ? scalar.Text : null;

    /// <summary>
    /// Admits the resource <paramref name="input"/> found at <paramref name="viewPath"/>. Returns null when it is not read;
    /// the issue is then reported at <paramref name="failurePath"/> (the root of the source, whose type may be unknown,
    /// is reported as <c>Resource</c>). A resource besides the root takes a slot of <see cref="SourceLimits.MaxResources"/>,
    /// unless its Bundle entry already took one (<paramref name="slotCharged"/>).
    /// </summary>
    /// <param name="refusesSource">Whether not reading the resource refuses the whole source: the root, and a resource the
    /// root contains (directly or through other contained resources), since a container is read only with all of them.</param>
    private SourceResource? AdmitResource(JsonNode? input, string viewPath, string failurePath, bool isRoot = false, bool slotCharged = false, bool refusesSource = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Exceeded)
        {
            return null;
        }

        refusesSource |= isRoot;
        if (input is not JsonObject json || ResourceTypeOf(json) is not { } type)
        {
            ReportRejection(refusesSource, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, NotAResourceMessage, failurePath);
            return null;
        }

        if (!isRoot && !slotCharged && !ChargeSlot(viewPath))
        {
            return null;
        }

        var ordinal = _ordinal++;
        var first = _resources.Count;
        var frame = new ResourceFrame { RefusesSource = refusesSource };
        var snapshot = AdmitObject(json, type, viewPath, frame, resourceRoot: true, resourceType: type);
        if (snapshot is null || frame.Rejected)
        {
            _resources.RemoveRange(first, _resources.Count - first);
            return null;
        }

        var resource = new SourceResource(ordinal, type, snapshot, viewPath, frame.Entries);
        foreach (var (part, role) in frame.Parts)
        {
            part.JoinParent(resource, role);
        }

        _resources.Insert(first, resource);
        return resource;
    }

    private static bool TryMembers(JsonObject json, out List<KeyValuePair<string, JsonNode?>> members)
    {
        try
        {
            members = [.. json];
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // A duplicate name (parsed JSON) or a name that is not well-formed UTF-16: which member is meant is unknown.
            members = [];
            return false;
        }
    }

    // Returns the snapshot of an object, or null when the object cannot be read or is empty as supplied.
    private JsonObject? AdmitObject(JsonObject input, string definition, string path, ResourceFrame frame, bool resourceRoot = false, string? resourceType = null)
    {
        if (!TryMembers(input, out var members) || members.Count == 0)
        {
            return null;
        }

        // FHIR modifier semantics: an implementation that does not understand a modifier extension must not process what
        // it modifies. v0.1 understands none, so a resource with one is not read, and any other element with one (a
        // backbone element, a Timing) is not read as a whole, as an element without its R4 JSON form is not.
        if (members.Exists(member => member.Key == ModifierExtension) && R4Schema.Element(definition, ModifierExtension) is not null)
        {
            if (resourceRoot)
            {
                Reject(frame, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, ModifiedResourceMessage,
                    SourcePath.ForDiagnostics(SourcePath.Child(path, ModifierExtension), bareType));
            }
            else
            {
                frame.Modified = true;
            }

            return null;
        }

        JsonObject snapshot = resourceType is null ? [] : new() { ["resourceType"] = resourceType };
        List<MemberGroup> groups = [];
        foreach (var (key, value) in members)
        {
            if (!Charge())
            {
                return null;
            }

            if (resourceRoot && key == "resourceType")
            {
                continue;
            }

            var isSibling = key.StartsWith('_');
            var wireKey = isSibling ? key[1..] : key;
            if (resourceRoot && wireKey == "contained" && R4Schema.Element(definition, "contained") is null)
            {
                // A resource R4 gives no contained resources (a Bundle, Parameters, Binary) holding some: they are not
                // read, so their labels, which would lift to it (dom-5), cannot be checked. Like a resource whose
                // contained resources cannot be read, it is not read.
                frame.IdentityDepth++;
                Report(frame, SourcePath.Child(path, "contained"), MalformedMessage, Fidelity.Unmapped);
                frame.IdentityDepth--;
                continue;
            }

            if (wireKey.Length == 0 || R4Schema.ElementForJsonKey(definition, wireKey) is not { } match)
            {
                Report(frame, path, UnknownMessage, Fidelity.Lossy);
                if (UnknownChoiceType(definition, wireKey) is { } choice)
                {
                    // A choice with a type R4 does not allow is still a value of the choice: the choice is not absent.
                    Retain(frame, snapshot, choice, SourcePath.Child(path, choice));
                }
                else if (IsInsideValue(definition))
                {
                    // An unknown member of a data value (a misspelt "comparatr") may qualify it: the value is not whole.
                    Retain(frame, snapshot, SourceRejections.UnknownMember, path);
                }

                continue;
            }

            var (element, type) = match;

            var group = groups.Find(candidate => candidate.Element.Name == element.Name);
            if (group is null)
            {
                group = new MemberGroup(element);
                groups.Add(group);
            }

            group.Members.Add(new WireMember(wireKey, type, isSibling, value));
        }

        foreach (var group in groups)
        {
            var identity = resourceRoot && group.Element.Name is "id" or "meta" or "contained";
            frame.IdentityDepth += identity ? 1 : 0;
            var (resources, parts, entries) = (_resources.Count, frame.Parts.Count, frame.Entries.Count);
            if (!AdmitGroup(group, definition, path, snapshot, frame))
            {
                // Resources read inside an element that is not read are not part of the source either.
                _resources.RemoveRange(resources, _resources.Count - resources);
                frame.Parts.RemoveRange(parts, frame.Parts.Count - parts);
                frame.Entries.RemoveRange(entries, frame.Entries.Count - entries);
                Report(frame, SourcePath.Child(path, group.Element.Name), frame.Modified ? ModifiedMessage : MalformedMessage, Fidelity.Unmapped);
                frame.Modified = false;
                Retain(frame, snapshot, group.Element.Name, SourcePath.Child(path, group.Element.Name));
            }

            frame.IdentityDepth -= identity ? 1 : 0;
        }

        return snapshot;
    }

    // Writes the group's admitted form into the snapshot; false when the element does not have its R4 JSON form.
    private bool AdmitGroup(MemberGroup group, string definition, string path, JsonObject snapshot, ResourceFrame frame)
    {
        var type = group.Members[0].Type;
        if (group.Members.Any(member => member.Type != type))
        {
            return false; // Two types of one choice element.
        }

        var value = group.Members.Find(member => !member.IsSibling);
        var sibling = group.Members.Find(member => member.IsSibling);
        var key = group.Members[0].WireKey;
        var element = group.Element;
        var elementPath = SourcePath.Child(path, element.Name);
        if (R4Schema.IsPrimitive(type))
        {
            // A primitive whose _ sibling lost a member (an extension that may qualify it) is not the value supplied:
            // the primitive itself is retained as dropped, so a read of it is not used either.
            var retained = Rejections.Retained;
            var admitted = element.IsCollection
                ? AdmitPrimitives(type, key, value, sibling, elementPath, snapshot, frame)
                : AdmitPrimitive(type, key, value, sibling, elementPath, snapshot, frame);
            if (admitted && sibling is not null && Rejections.Retained != retained)
            {
                Retain(frame, snapshot, element.Name, elementPath);
            }

            return admitted;
        }

        if (sibling is not null || value is null)
        {
            return false; // A complex element has no _ sibling.
        }

        if (element.HoldsResources)
        {
            return AdmitResources(element, key, value.Value, elementPath, snapshot, frame, definition == "Bundle.entry" ? SourceResourceRole.Entry : SourceResourceRole.Embedded);
        }

        var childDefinition = R4Schema.ChildDefinitionPath(definition, element, type);
        if (!element.IsCollection)
        {
            return value.Value is JsonObject single && AdmitObject(single, childDefinition, elementPath, frame) is { } admitted && Set(snapshot, key, admitted);
        }

        if (value.Value is not JsonArray { Count: > 0 } items)
        {
            return false;
        }

        // A Bundle's entries are its reference namespace: each one's claims are recorded, whether or not its resource is read.
        var entries = definition == "Bundle" && element.Name == "entry" ? new List<SourceEntry>() : null;
        JsonArray admittedItems = [];
        for (var i = 0; i < items.Count; i++)
        {
            var itemPath = SourcePath.Child(path, element.Name, i);
            var parts = frame.Parts.Count;

            // Every entry takes a slot before it is admitted, whether or not it has a resource (a request-only entry too),
            // in this Bundle and every Bundle nested in it.
            if ((entries is not null && !ChargeSlot(itemPath)) || !Charge() || items[i] is not JsonObject item
                || AdmitObject(item, childDefinition, itemPath, frame) is not { } admittedItem)
            {
                return false;
            }

            // The entry's own resource, whatever order its members came in: the one part of the wrapper read as an entry.
            entries?.Add(Entry(i, item, admittedItem, frame.Parts.Skip(parts).FirstOrDefault(part => part.Role == SourceResourceRole.Entry).Part));
            admittedItems.Add(admittedItem);
        }

        frame.Entries.AddRange(entries ?? []);
        return Set(snapshot, key, admittedItems);
    }

    // What an entry claims to be. A resource that was not read still claims its fullUrl and type/id, so no other entry
    // can answer a reference meant for it; one whose type or id cannot be read could be anything.
    private SourceEntry Entry(int index, JsonObject wrapper, JsonObject admitted, SourceResource? resource)
    {
        TryMembers(wrapper, out var members);
        var suppliedFullUrl = members.Any(member => member.Key is "fullUrl" or "_fullUrl");
        var admittedUrl = admitted["fullUrl"] is JsonValue text ? text.GetValue<string>() : null;
        if (resource is not null)
        {
            resource.IncompleteOrigin = suppliedFullUrl &&
                (admittedUrl is null || Rejections.Overflowed || Rejections.Reached(admitted, "fullUrl") is not null);
        }

        // A fullUrl whose element was not read (its _fullUrl is malformed, say) still claims the URL it spells, so no other
        // entry answers a reference to that URL alone: the claim is recovered as one that is never a target.
        var fullUrl = admittedUrl ?? (suppliedFullUrl && TryClaim(members, "fullUrl", out var recovered) ? recovered : null);
        string? type = null, id = null;
        var unknown = false;
        if (resource is null && members.FirstOrDefault(member => member.Key == "resource").Value is JsonObject supplied)
        {
            unknown = !TryMembers(supplied, out var claims) || !TryClaim(claims, "resourceType", out type) || !TryClaim(claims, "id", out id);
        }

        return new SourceEntry(index, resource, fullUrl, suppliedFullUrl && admittedUrl is null, type, id, unknown);
    }

    // An absent member claims nothing; a present one claims its text, or anything when it is not readable text.
    private static bool TryClaim(List<KeyValuePair<string, JsonNode?>> members, string name, out string? claim)
    {
        claim = null;
        var member = members.Find(candidate => candidate.Key == name);
        if (member.Key is null)
        {
            return true;
        }

        if (StringOf(member.Value) is { } text && PrimitiveText.IsWellFormedUtf16(text))
        {
            claim = text;
            return true;
        }

        return false;
    }

    private bool AdmitPrimitive(string type, string key, WireMember? value, WireMember? sibling, string path, JsonObject snapshot, ResourceFrame frame)
    {
        JsonValue? admitted = null;
        if (value is not null && (admitted = Primitive(type, value.Value)) is null)
        {
            return false;
        }

        JsonObject? admittedSibling = null;
        if (sibling is not null && (admittedSibling = AdmitSibling(sibling.Value, path, frame)) is null)
        {
            return false;
        }

        if (admitted is not null)
        {
            snapshot[key] = admitted;
        }

        if (admittedSibling is not null)
        {
            snapshot["_" + key] = admittedSibling;
        }

        return true;
    }

    // Repetitions and _ siblings are aligned by index: equal lengths, and at each index a value, a sibling or both.
    private bool AdmitPrimitives(string type, string key, WireMember? values, WireMember? sibling, string path, JsonObject snapshot, ResourceFrame frame)
    {
        var valueArray = values?.Value as JsonArray;
        var siblingArray = sibling?.Value as JsonArray;
        if ((values is not null && valueArray is null) || (sibling is not null && siblingArray is null))
        {
            return false;
        }

        var count = valueArray?.Count ?? siblingArray?.Count ?? 0;
        if (count == 0 || (valueArray is not null && siblingArray is not null && valueArray.Count != siblingArray.Count))
        {
            return false;
        }

        JsonArray admittedValues = [];
        JsonArray admittedSiblings = [];
        for (var i = 0; i < count; i++)
        {
            var item = valueArray?[i];
            var itemSibling = siblingArray?[i];
            JsonValue? admitted = null;
            JsonObject? admittedSibling = null;
            if ((valueArray is not null && !Charge()) || (siblingArray is not null && !Charge())
                || (item is null && itemSibling is null)
                || (item is not null && (admitted = Primitive(type, item)) is null)
                || (itemSibling is not null && (admittedSibling = AdmitSibling(itemSibling, $"{path}[{i}]", frame)) is null))
            {
                return false;
            }

            admittedValues.Add(admitted);
            admittedSiblings.Add(admittedSibling);
        }

        if (valueArray is not null)
        {
            snapshot[key] = admittedValues;
        }

        if (siblingArray is not null)
        {
            snapshot["_" + key] = admittedSiblings;
        }

        return true;
    }

    // A primitive's _ sibling is an Element: its id and extensions.
    private JsonObject? AdmitSibling(JsonNode? sibling, string path, ResourceFrame frame) =>
        sibling is JsonObject element ? AdmitObject(element, "Element", path, frame) : null;

    private bool AdmitResources(FhirElement element, string key, JsonNode? value, string path, JsonObject snapshot, ResourceFrame frame, SourceResourceRole role)
    {
        if (!element.IsCollection)
        {
            // A Bundle entry or an embedded resource (Parameters.parameter.resource): one that is not read is left out,
            // and its own issue says why.
            if (AdmitResource(value, path, SourcePath.ForDiagnostics(path, bareType), slotCharged: role == SourceResourceRole.Entry) is { } single)
            {
                snapshot[key] = single.Json;
                frame.Parts.Add((single, role));
            }
            else
            {
                Retain(frame, snapshot, element.Name, path);
            }

            return true;
        }

        if (value is not JsonArray { Count: > 0 } items)
        {
            return false;
        }

        JsonArray admitted = [];
        if (items.Count > SourceLimits.MaxContained)
        {
            // Not walked at all: a container whose contained resources cannot all be read is not read.
            if (!Exceeded)
            {
                Reject(frame, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit,
                    $"the resource contains more than {SourceLimits.MaxContained} resources, so it is not read", SourcePath.ForDiagnostics(path, bareType));
            }

            frame.Rejected = true;
            return true;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var itemPath = $"{path}[{i}]";
            if (!Charge() || AdmitResource(items[i], itemPath, SourcePath.ForDiagnostics(itemPath, bareType), refusesSource: frame.RefusesSource) is not { } contained)
            {
                // Contained resources are part of their container: one not read leaves it incomplete. Its issue is reported.
                frame.Rejected = true;
                return true;
            }

            admitted.Add(contained.Json);
            frame.Parts.Add((contained, SourceResourceRole.Contained));
        }

        snapshot[key] = admitted;
        return true;
    }

    // Counts one visited JSON value; false once admission has stopped at a limit.
    private bool Charge()
    {
        if (++_nodes > SourceLimits.MaxNodes)
        {
            _limit ??= (_rootViewPath, $"the source has more than {SourceLimits.MaxNodes} JSON values, so none of it is read");
        }
        else if ((_nodes & 0x3FF) == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        return !Exceeded;
    }

    // Takes one of the resource slots (a Bundle entry, or a contained or embedded resource); false once they are spent.
    private bool ChargeSlot(string viewPath)
    {
        if (++_resourceCount > SourceLimits.MaxResources)
        {
            _limit ??= (ResourceSlot(viewPath), $"the source has more than {SourceLimits.MaxResources} entries and resources besides its root, so none of it is read");
            return false;
        }

        return true;
    }

    // The element holding the resource at a view path, without its index: Bundle.entry, Observation.contained.
    private static string ResourceSlot(string viewPath)
    {
        var slot = viewPath.EndsWith(".resource", StringComparison.Ordinal) ? viewPath[..^".resource".Length] : viewPath;
        var index = slot.EndsWith(']') ? slot.LastIndexOf('[') : -1;
        return index < 0 ? slot : slot[..index];
    }

    // The value in its wire form, when it has the JSON kind and lexical form of the type (the writer's own rules). It is
    // read as a SourceScalar first, so the checks run on the reader's own JSON value, never on a caller's serializer.
    private static JsonValue? Primitive(string type, JsonNode? node)
    {
        if (node is not JsonValue value || !SourceScalar.TryRead(value, out var scalar) || scalar.ToJson() is not { } wire
            || !PrimitiveText.HasJsonKind(type, wire) || !PrimitiveText.IsLexicallyValid(type, wire))
        {
            return null;
        }

        return wire;
    }

    private static bool Set(JsonObject snapshot, string key, JsonNode value)
    {
        snapshot[key] = value;
        return true;
    }

    private void Report(ResourceFrame frame, string viewPath, string message, Fidelity fidelity)
    {
        if (Exceeded)
        {
            return; // Nothing of the source is read; the limit is the one issue.
        }

        var path = SourcePath.ForDiagnostics(viewPath, bareType);
        if (frame.IdentityDepth > 0)
        {
            Reject(frame, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, IdentityMessage, path);
            return;
        }

        diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, message, path, fidelity);
    }

    // Marks the frame's resource as not read and reports why.
    private void Reject(ResourceFrame frame, FhirConnectIssueCategory category, string code, string message, string path)
    {
        frame.Rejected = true;
        ReportRejection(frame.RefusesSource, category, code, message, path);
    }

    // Retains a dropped position of a resource that is read (one whose identity is dropped is not read at all). The first
    // position past the cap makes the whole source incomplete, which is reported once at its root.
    private void Retain(ResourceFrame frame, JsonObject holder, string member, string viewPath)
    {
        if (Exceeded || frame.IdentityDepth > 0 || Rejections.Retain(holder, member, SourcePath.ForDiagnostics(viewPath, bareType)))
        {
            return;
        }

        diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit,
            $"the source has more than {SourceLimits.MaxRejectedPositions} elements without their R4 JSON form, so one subject cannot be established and none of it is read",
            SourcePath.ForDiagnostics(_rootViewPath, bareType), Fidelity.Unmapped);
    }

    // Whether objects of the definition are data values or parts of one (Quantity, Element for a primitive's _ sibling,
    // Timing.repeat), not a resource or one of its backbone elements (Observation, Observation.component).
    private static bool IsInsideValue(string definition)
    {
        var dot = definition.IndexOf('.', StringComparison.Ordinal);
        return !R4Schema.IsConcreteResource(dot < 0 ? definition : definition[..dot]);
    }

    // The choice element of the definition that an unknown JSON key spells: its bare name (value), or the name with a type
    // suffix R4 does not allow (valueFoo for value[x]). Null for any other key.
    private static string? UnknownChoiceType(string definition, string wireKey) =>
        R4Schema.Elements(definition).FirstOrDefault(element => element.IsChoice && wireKey.StartsWith(element.Name, StringComparison.Ordinal)
            && (wireKey.Length == element.Name.Length || char.IsAsciiLetterUpper(wireKey[element.Name.Length])))?.Name;

    // Reports why a resource is not read, with a warning (Unmapped). When that refuses the whole source, the report is the
    // source's refusal, listed however many issues came first (F-11.7a); only the first is, the others are ordinary.
    private void ReportRejection(bool refusesSource, FhirConnectIssueCategory category, string code, string message, string path)
    {
        if (refusesSource)
        {
            diagnostics.AddRefusal(FhirConnectIssueSeverity.Warning, category, code, message, path);
        }
        else
        {
            diagnostics.Add(FhirConnectIssueSeverity.Warning, category, code, message, path, Fidelity.Unmapped);
        }
    }

    private sealed record WireMember(string WireKey, string Type, bool IsSibling, JsonNode? Value);

    private sealed record MemberGroup(FhirElement Element)
    {
        public List<WireMember> Members { get; } = [];
    }

    // What admitting one resource collects; its parts are joined to it only if the resource is read.
    private sealed class ResourceFrame
    {
        // Whether not reading the resource refuses the whole source (see AdmitResource).
        public bool RefusesSource { get; init; }

        public int IdentityDepth { get; set; }

        public bool Rejected { get; set; }

        // Set when an object is not read because it has a modifier extension, so the element holding it says why.
        public bool Modified { get; set; }

        public List<(SourceResource Part, SourceResourceRole Role)> Parts { get; } = [];

        public List<SourceEntry> Entries { get; } = [];
    }
}
