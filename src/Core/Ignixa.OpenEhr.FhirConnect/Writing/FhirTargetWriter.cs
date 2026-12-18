// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Builds one top-level FHIR R4 resource as a <see cref="JsonObject"/>, validating every write against the R4 schema
/// from <c>Ignixa.Specification</c>. The mapping engine addresses positions through <see cref="FhirWriteTarget"/>
/// handles; occurrences are created lazily and only those that receive a value are emitted.
/// </summary>
/// <remarks>
/// <para>
/// Data and mapping problems never throw: the write is refused and an issue with the write's origin and FHIR path
/// is added to the caller's issue list (severity <see cref="FhirConnectIssueSeverity.Warning"/>; only an unknown resource
/// type is <see cref="FhirConnectIssueSeverity.Fatal"/>). Programmer errors throw: null arguments, a handle of another
/// writer, or any use after <see cref="Build"/>.
/// </para>
/// <para>
/// Narrative is not written in v0.1: every write of an xhtml value (<c>Narrative.div</c>), directly or inside a merged
/// Narrative, is refused with an issue. No v0.1 mapping writes narrative.
/// </para>
/// <para>A writer is used by one conversion at a time; it is not thread-safe.</para>
/// </remarks>
public sealed class FhirTargetWriter
{
    /// <summary>
    /// The most JSON containers (objects and arrays) that may be open around any written content, counted at their
    /// emitted depth: <see cref="FhirJson"/> refuses to open a 65th. Every resource is charged as published in a Bundle,
    /// whatever its caller does with it: a top-level resource inside <see cref="TopLevelEnclosingContainers"/>, a
    /// contained one inside <see cref="ContainedEnclosingContainers"/>.
    /// </summary>
    internal const int MaxJsonContainers = 64;

    // Bundle object, entry array, entry object.
    internal const int TopLevelEnclosingContainers = 3;

    // ... then the owning resource object and its contained array.
    private const int ContainedEnclosingContainers = 5;

    // Bounds the inspection of a refused payload's contained resources, which FHIR does not nest at all.
    private const int MaxInspectedContainedDepth = 8;

    // Bounds the contained resources inspected in a refused payload; more than this is assumed to carry a label.
    private const int MaxInspectedContainedResources = 256;

    // Reads a lifted Coding's complete content for comparison: no occurrence is omitted and nothing is pruned.
    private static readonly ResourceEmitter CodingContent = new(_ => null, pruneReferences: false);

    private readonly ICollection<FhirConnectIssue> _issues;
    private readonly WriteJournal _journal = new();
    private readonly WriteNode _root;
    private readonly List<ContainedRef> _contained = [];
    private readonly ContainedIdentities _identities = new();
    private readonly SecurityLabelLedger _labelLedger = new();
    private bool _built;

    // Null outside WriteLeaf; inside it, whether a write of the unit populated its target (only then are its resolves kept).
    private bool? _leafWritten;

    private FhirTargetWriter(string resourceType, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        _issues = issues;
        _root = WriteNode.CreateRoot(_journal, resourceType, TopLevelEnclosingContainers);
        ResourceType = resourceType;
        Root = new FhirWriteTarget(this, _root, resourceType, origin);
    }

    /// <summary>Gets the resource type being written.</summary>
    public string ResourceType { get; }

    /// <summary>Gets the handle of the resource root.</summary>
    public FhirWriteTarget Root { get; }

    /// <summary>Gets the undo log, for tests that inject a fault into a write.</summary>
    internal WriteJournal Journal => _journal;

    /// <summary>
    /// Starts a resource of <paramref name="resourceType"/>. Returns null, with a fatal issue, when it is not a concrete
    /// FHIR R4 resource type.
    /// </summary>
    /// <param name="resourceType">The resource type, for example <c>Observation</c>.</param>
    /// <param name="origin">Positions the issue for an unknown type, and is the origin of <see cref="Root"/>.</param>
    /// <param name="issues">Receives every issue of this writer, in the order the problems are found. The caller owns it.</param>
    public static FhirTargetWriter? CreateResource(string resourceType, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(issues);
        if (!R4Schema.IsConcreteResource(resourceType))
        {
            // The type text is the caller's and names nothing in R4, so the diagnostic does not repeat it.
            issues.Add(WriteFailure.Schema("the resource type is not a concrete FHIR R4 resource type").ToIssue(FhirConnectIssueSeverity.Fatal, origin, "Resource.resourceType"));
            return null;
        }

        return new FhirTargetWriter(resourceType, origin, issues);
    }

    /// <summary>
    /// Returns a handle to the occurrence <paramref name="fhirPath"/> addresses below <paramref name="parent"/>, or null
    /// with an issue when the path is unsupported or does not fit the schema.
    /// </summary>
    /// <param name="parent">The occurrence the path is relative to.</param>
    /// <param name="fhirPath">
    /// Dotted element names with <c>ofType(T)</c>/<c>as(T)</c> (a choice branch, or a type assertion on a non-choice
    /// element) and <c>where(path='literal')</c>. Empty addresses <paramref name="parent"/> itself. Anchors such as
    /// <c>$resource</c> and <c>$fhirRoot</c> are resolved by the caller.
    /// </param>
    /// <param name="createNewOccurrence">
    /// False reuses the first occurrence of each step, so sibling writes from one parent handle land in one element.
    /// True appends a new occurrence for the last element step (it must repeat, or be a singleton without a value);
    /// a trailing <c>where()</c> still selects a matching occurrence before creating one.
    /// </param>
    /// <param name="origin">The mapping asking; it positions issues of this resolve and of writes through the handle.</param>
    /// <exception cref="System.Diagnostics.UnreachableException">
    /// The published tokenizer or parser disagreed with the write-path adapter's invariants. This indicates an
    /// internal failure, not an ordinary path refusal. The resolve is rolled back and the exception propagates with
    /// a fixed diagnostic that may include a numeric position but not the path text or the upstream diagnostic.
    /// </exception>
    public FhirWriteTarget? Resolve(FhirWriteTarget parent, string fhirPath, bool createNewOccurrence, FhirWriteOrigin origin)
        => ResolveAtomically(() => ResolveCore(parent, fhirPath, createNewOccurrence, origin));

    internal FhirWriteTarget? ResolveMappingTarget(FhirWriteTarget parent, IReadOnlyList<FhirPathChunk> chunks, FhirWriteOrigin origin,
        Dictionary<(WriteNode Parent, string Step), FhirWriteTarget>? cache, bool referenceLeaf)
        => ResolveAtomically(() =>
        {
            var current = parent;
            for (var index = 0; index < chunks.Count; index++)
            {
                var chunk = chunks[index];
                // In reference mappings a trailing ".reference" on a Reference names its enclosing occurrence.
                if (referenceLeaf && index == chunks.Count - 1 && chunk.Text == "reference" && ElementTypes(current).Any(type => type.Code == "Reference"))
                {
                    break;
                }

                var definition = chunk.Element is { } element ? ChildElement(current, element) : null;
                var key = (current.Node, cache is null ? chunk.Text : chunk.CacheKey(definition));
                if (cache is not null && cache.TryGetValue(key, out var cached))
                {
                    current = cached;
                    continue;
                }

                if (ResolveCore(current, chunk.Text, definition is { IsCollection: true }, origin) is not { } next)
                {
                    return null;
                }

                if (cache is not null)
                {
                    _journal.Record(() => cache.Remove(key));
                    cache.Add(key, next);
                }

                current = next;
            }

            return current == parent ? ResolveCore(parent, string.Empty, false, origin) : current;
        });

    /// <summary>
    /// Runs a leaf mapping's resolve and the write through the handle it returns as one change. A resolve has effects of
    /// its own (new pending occurrences, the type of a choice cast, the caller's cache entries); inside the unit they are
    /// kept only when a write of the unit succeeds and leaves its target populated. A leaf that is refused, accepted as a
    /// no-op (an empty complex value), or never written because its value did not convert, therefore leaves no choice
    /// typed behind it for a later write to another branch. A refused operation inside
    /// the unit undoes only its own changes. Units do not nest, and a handle resolved inside one must not be used after it.
    /// </summary>
    internal void WriteLeaf(Action leaf)
    {
        EnsureWritable();
        if (_leafWritten is not null)
        {
            throw new InvalidOperationException("Leaf write units do not nest.");
        }

        var mark = _journal.Mark();
        _leafWritten = false;
        try
        {
            leaf();
        }
        finally
        {
            var keep = _leafWritten == true;
            _leafWritten = null;
            if (keep)
            {
                _journal.Commit();
            }
            else
            {
                _journal.Rollback(mark);
            }
        }
    }

    private FhirWriteTarget? ResolveAtomically(Func<FhirWriteTarget?> resolve)
    {
        var mark = _journal.Mark();
        FhirWriteTarget? result = null;
        try
        {
            result = resolve();
            return result;
        }
        finally
        {
            Finish(result is not null, mark);
        }
    }

    private FhirWriteTarget? ResolveCore(FhirWriteTarget parent, string fhirPath, bool createNewOccurrence, FhirWriteOrigin origin)
    {
        EnsureOwned(parent);
        ArgumentNullException.ThrowIfNull(fhirPath);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureWritable();
        var path = fhirPath.Length == 0 ? parent.Path : parent.Path + "." + fhirPath;
        if (RefusedAsDiscarded(parent, origin, path))
        {
            CheckRefusedPath(parent, fhirPath, origin, path, [], speculative: false);
            return null;
        }

        var steps = PublishedFhirPathParser.ParsedPrefix(fhirPath, out var error);
        if (error is not null)
        {
            return Refused(WriteFailure.Path(error), speculative: true);
        }

        if (steps.Count == 0 && createNewOccurrence)
        {
            return Refused(WriteFailure.Path("an empty path addresses the parent occurrence itself, so it cannot create a new one"));
        }

        if (PathResolver.Resolve(parent.Node, steps, createNewOccurrence, out var failure) is not { } node)
        {
            return Refused(failure);
        }

        // The handle intends the label when its path applied a where(security...) step to the resource's Meta, or when
        // it was resolved from a handle that did: the selector may have found a populated Meta, which then records no
        // selector of its own, yet everything written through or below it is a label write, as with a pending one.
        var firstElement = -1;
        for (var index = 0; index < steps.Count && firstElement < 0; index++)
        {
            firstElement = steps[index].Kind == PathStepKind.Element ? index : -1;
        }

        var selectsSecurity = parent.SelectsSecurity
            || (parent.Node.Parent is null && firstElement >= 0 && steps[firstElement].Name == "meta"
                && steps.Skip(firstElement + 1).TakeWhile(step => step.Kind != PathStepKind.Element)
                    .Any(step => step.Kind == PathStepKind.Where && step.WherePath[0] == "security"));
        return new FhirWriteTarget(this, node, path, origin, selectsSecurity);

        FhirWriteTarget? Refused(WriteFailure reason, bool speculative = false)
        {
            Report(reason, origin, path);
            CheckRefusedPath(parent, fhirPath, origin, path, steps, speculative);
            return null;
        }
    }

    /// <summary>
    /// Returns the FHIR types the schema allows at <paramref name="target"/>: the resource type for a root, the type of a
    /// typed occurrence, or every type of an unresolved choice element in schema order.
    /// </summary>
    public IReadOnlyList<FhirElementType> ElementTypes(FhirWriteTarget target)
    {
        EnsureOwned(target);
        return target.Node.AllowedTypes;
    }

    /// <summary>
    /// Writes a converted value: a JSON scalar for a primitive type (with its <c>_name</c> object when
    /// <paramref name="primitiveElement"/> is given), or a JSON object for a complex type, merged key by key into the
    /// occurrence. On an unresolved choice, <paramref name="fhirType"/> selects the branch. Returns false, with an issue,
    /// when the value does not fit the schema or contradicts content already written; nothing is written then.
    /// </summary>
    /// <remarks>The JSON is copied, so the caller may keep or change its nodes.</remarks>
    public bool SetValue(FhirWriteTarget target, string fhirType, JsonNode value, JsonObject? primitiveElement) =>
        SetValue(target, fhirType, value, primitiveElement, requireContent: false);

    /// <summary>
    /// <see cref="SetValue(FhirWriteTarget, string, JsonNode, JsonObject?)"/>; with <paramref name="requireContent"/>, a
    /// value that validates but carries no content (an empty complex value, which is otherwise a no-op) is refused with
    /// an issue too. The mapping engine writes converted values this way: an empty conversion maps nothing.
    /// </summary>
    internal bool SetValue(FhirWriteTarget target, string fhirType, JsonNode value, JsonObject? primitiveElement, bool requireContent)
    {
        EnsureOwned(target);
        ArgumentNullException.ThrowIfNull(fhirType);
        ArgumentNullException.ThrowIfNull(value);
        EnsureWritable();
        var carriesSecurity = CarriesSecurity(target.Node, value, fhirType);
        var empty = false;
        return Atomically(target, () => WithinDepth() && SetValueCore(target, fhirType, value, primitiveElement, out empty)
            && (!carriesSecurity || HasSuppliedLabels()) && WroteLabel() && HasContent(), carriesSecurity);

        // Checked before the import, which recurses: nothing past the budget is ever committed, so nothing built from it
        // later (the lift's comparison, the caller's serialization) meets the JSON writer's nesting limit. The value's
        // own containers sit inside those enclosing the target: a complex value's object is the target's object, and a
        // primitive's '_' object is its sibling.
        bool WithinDepth()
        {
            var budget = MaxJsonContainers - target.Node.EnclosingContainers;
            return (!NestsDeeper(value, budget) && (primitiveElement is null || !NestsDeeper(primitiveElement, budget)))
                || Refuse(WriteFailure.TooDeep, target);
        }

        bool HasSuppliedLabels()
        {
            // A whole-resource payload is not a meta.security *path*. Check its actual validated data:
            // the importer treats empty complex objects as no-ops, which cannot commit a supplied label.
            var meta = IsResourceMeta(target.Node) ? value : value["meta"];
            return meta?["security"] is not JsonArray labels || (labels.Count > 0 && labels.All(FhirJson.HasContent))
                || Refuse(WriteFailure.Schema("a supplied security label is empty"), target);
        }

        // At a label, below one, or through a security selector, the same no-op would report a label write that wrote
        // nothing. The submitted value decides, not the target's earlier state: an empty write through a handle whose
        // label is already written still writes nothing, and is a failed label write. Merely resolving such a target
        // carries no obligation.
        bool WroteLabel()
        {
            if (!empty || !(IsSecurityTarget(target.Node) || SelectsSecurity(target.Node) || target.SelectsSecurity))
            {
                return true;
            }

            Refuse(WriteFailure.Schema("an empty value does not write the security label"), target);
            WithholdOwner(target.Origin, target.Path);
            return false;
        }

        // Decided on the validated import, never by walking the caller's JSON (a lazy object may hold duplicate members).
        bool HasContent() => !requireContent || !empty
            || Refuse(WriteFailure.Schema("the value is empty, so nothing is written"), target);
    }

    /// <summary>
    /// Writes a manual constant, converted to the occurrence's primitive type: <c>true</c>/<c>false</c> for boolean, a
    /// JSON number for the integer types and decimal (keeping the written scale), a string otherwise. Returns false,
    /// with an issue, when the occurrence is not a typed primitive or the text does not parse.
    /// </summary>
    public bool SetPrimitive(FhirWriteTarget target, string text)
    {
        EnsureOwned(target);
        ArgumentNullException.ThrowIfNull(text);
        EnsureWritable();
        return Atomically(target, () => SetPrimitiveCore(target, text));
    }

    /// <summary>
    /// Starts a contained resource of the resource this writer builds (contained resources never nest in FHIR, so one
    /// referenced from another contained resource is contained here too). Returns null, with an issue, when
    /// <paramref name="resourceType"/> is not a concrete FHIR R4 resource type or the owner has no <c>contained</c> element.
    /// </summary>
    public ContainedRef? CreateContained(string resourceType, FhirWriteOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureWritable();
        if (!R4Schema.IsConcreteResource(resourceType))
        {
            Report(WriteFailure.Schema("the contained resource type is not a concrete FHIR R4 resource type"), origin, ResourceType + ".contained");
            return null;
        }

        if (R4Schema.Element(ResourceType, "contained") is null)
        {
            Report(WriteFailure.Schema($"'{ResourceType}' has no contained element"), origin, ResourceType + ".contained");
            return null;
        }

        var node = WriteNode.CreateRoot(_journal, resourceType, ContainedEnclosingContainers);
        var contained = new ContainedRef(this, node, new FhirWriteTarget(this, node, resourceType, origin), _contained.Count);
        _contained.Add(contained);
        return contained;
    }

    /// <summary>
    /// Points the Reference at <paramref name="target"/> (a Reference element, or a choice that allows Reference) to
    /// <paramref name="contained"/>; <see cref="Build"/> writes <c>{"reference":"#n"}</c>. Returns false, with an issue,
    /// when the target cannot hold a Reference or already references something else.
    /// </summary>
    /// <param name="target">The Reference occurrence.</param>
    /// <param name="contained">The contained resource it points at.</param>
    /// <param name="replaceContent">
    /// True discards whatever the Reference already holds (an identifier, a display, another reference) before linking,
    /// as a FHIR Connect <c>reference</c> mapping supersedes an identifier-only Reference (openFHIR core
    /// FhirInstanceCreator.java:275-301 at 554a83b5). Discarded content is reported with a warning. Writes through handles
    /// to the discarded occurrences (or below them) are refused afterwards with a conflict, since they would not be emitted.
    /// </param>
    public bool SetReference(FhirWriteTarget target, ContainedRef contained, bool replaceContent = false)
    {
        EnsureOwned(target);
        ArgumentNullException.ThrowIfNull(contained);
        if (contained.Writer != this)
        {
            throw new ArgumentException("The contained resource belongs to another writer.", nameof(contained));
        }

        EnsureWritable();
        List<(string Fragment, FhirWriteOrigin Origin, string Path)> removedLiterals = [];
        var displaced = replaceContent && target.Node.Type == "Reference" ? DisplacedTargets(target.Node, contained, removedLiterals) : [];
        var order = displaced.Count == 0 && removedLiterals.Count == 0 ? null : PopulatedReferenceOrder(displaced);
        var discarded = false;
        if (!Atomically(target, () => SetReferenceCore(target, contained, replaceContent, out discarded), deferOrdinals: true))
        {
            return false;
        }

        if (order is not null)
        {
            _identities.Pin(order);
            foreach (var old in displaced)
            {
                _identities.RetireName(old);
                old.Node.TryWithholdResource();
            }
        }

        _identities.RecordLink(target.Node.ChildrenOf("reference").Single(slot => slot.Link == contained));
        foreach (var literal in removedLiterals)
        {
            _identities.RetireFragment(literal.Fragment);
            Report(WriteFailure.OmittedReference, literal.Origin, literal.Path);
        }

        PinObservedOrdinals();
        if (discarded)
        {
            Report(WriteFailure.Conflict($"the reference to the contained {contained.ResourceType} replaces content already written in this Reference, which is not written"), target.Origin, target.Path);
        }

        return true;
    }

    /// <summary>
    /// Returns the R4 element name the occurrence <paramref name="target"/> is of (<c>dataAbsentReason</c>, <c>value</c>
    /// for <c>valueQuantity</c>); null for a resource root. A cast in the path does not change it.
    /// </summary>
    internal string? ElementName(FhirWriteTarget target)
    {
        EnsureOwned(target);
        return target.Node.Element?.Name;
    }

    /// <summary>
    /// Gets the child declaration at this occurrence, or null for an unknown child, primitive or unresolved choice.
    /// The mapping engine uses its cardinality and type to allocate and share occurrences.
    /// </summary>
    internal FhirElement? ChildElement(FhirWriteTarget parent, string elementName)
    {
        EnsureOwned(parent);
        ArgumentNullException.ThrowIfNull(elementName);
        return parent.Node.DefinitionPath is { } definitionPath ? R4Schema.Element(definitionPath, elementName) : null;
    }

    /// <summary>
    /// Reads, without creating anything, the FHIR type name of the first populated occurrence <paramref name="fhirPath"/>
    /// reaches from <paramref name="parent"/> (an empty path names <paramref name="parent"/> itself, a root its resource
    /// type); null when the path does not parse or reaches no populated occurrence. This is FHIRPath
    /// <c>path[0].type().name</c> on the content written so far, which openFHIR's fhirCondition type guard evaluates.
    /// A pending <paramref name="parent"/> is not content, even when a cast already typed its choice; a resource root is.
    /// </summary>
    internal string? PopulatedTypeAt(FhirWriteTarget parent, string fhirPath)
    {
        EnsureOwned(parent);
        ArgumentNullException.ThrowIfNull(fhirPath);
        if (!PublishedFhirPathParser.TryParse(fhirPath, out var steps, out _))
        {
            return null;
        }

        IEnumerable<WriteNode> nodes = parent.Node.Parent is null || parent.Node.Populated ? [parent.Node] : [];
        foreach (var step in steps)
        {
            nodes = step.Kind switch
            {
                PathStepKind.Element => nodes.SelectMany(node => node.ChildrenOf(step.Name)).Where(child => child.Populated),
                PathStepKind.Type => nodes.Where(node => node.Type is { } type && R4Schema.MatchType([type], step.Name) is not null),
                _ => nodes.Where(node => HoldsLiteral(node, step.WherePath, step.Literal!)),
            };
        }

        return nodes.FirstOrDefault()?.Type;
    }

    private static bool HoldsLiteral(WriteNode node, IReadOnlyList<string> path, string literal)
    {
        IEnumerable<WriteNode> leaves = [node];
        foreach (var name in path)
        {
            leaves = leaves.SelectMany(leaf => leaf.ChildrenOf(name)).Where(child => child.Populated);
        }

        return leaves.Any(leaf => leaf.Value is { } value
            && (value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString()) == literal);
    }

    /// <summary>
    /// Returns the resource: <c>resourceType</c>, then the populated elements in R4 schema order, with the referenced,
    /// non-empty contained resources at the <c>contained</c> position. Returns null when a failed security-label
    /// write withheld the top-level resource or lifted labels alone would create it. The writer cannot be used afterwards.
    /// </summary>
    /// <remarks>
    /// Contained resources without content (references to empty ones do not count) are dropped with the references to
    /// them. The rest get monotonically increasing local ids in the order openFHIR assigns them
    /// (openFHIR core ToFhirPrePostProcessor.java:224-247, stripEmptyContained, at 554a83b5): HAPI's terser walks the
    /// resource depth-first in element order and enters a referenced resource at its reference, so the counter follows
    /// the first reference to each contained resource in output order, recursively. Unlike openFHIR, whose counter runs
    /// across the whole Bundle (line 227), ids restart for every top-level resource, and a contained resource referenced
    /// twice keeps the id of its first reference instead of being renumbered. A literal that can resolve, or an
    /// impending displacement, pins the observable populated-reference order. Retirements leave permanent gaps.
    /// </remarks>
    public JsonObject? Build() => Build(bundleEntry: null);

    // Drop the occurrence, not just its JSON scalar: _id may contain References. Neither the id nor
    // its primitive metadata may affect indexing, reference collection or owner liveness.
    internal void OmitMappedId()
    {
        EnsureWritable();
        foreach (var id in _root.ChildrenOf("id").Where(n => n.Populated).ToArray())
        {
            _root.Detach(id);
            Report(WriteFailure.Conflict("no top-level id was assigned; the mapped id and its metadata are omitted"),
                id.PopulationOrigin!, ResourceType + ".id");
        }

        _journal.Commit();
    }

    internal JsonObject? Build(BundleReferenceIntegrity.Entry? bundleEntry)
    {
        EnsureWritable();
        _built = true;
        _identities.ReportRetiredLinks(_issues);
        if (!_root.IsWithheld)
        {
            CheckIncrementalExtensions(_root);
            foreach (var contained in _contained)
            {
                CheckIncrementalExtensions(contained.Node);
            }
        }

        if (_root.IsWithheld)
        {
            return null;
        }

        var labels = DetachForbiddenContainedMeta();
        var populated = PopulatedContained();
        Dictionary<ContainedRef, string> ids = [];
        Dictionary<WriteNode, WriteNode> duplicates = [];
        var emitOwner = ApplyContainedLabels(labels, populated, duplicates);
        _journal.Commit();
        if (!emitOwner)
        {
            ReportContainedLabels(labels, moved: false);
            ReportUnreferenced(populated, ids);
            return null;
        }

        var integrity = new LocalReferenceIntegrity(_issues, bundleEntry);
        var liftedNodes = labels.Select(label => label.Coding).ToHashSet();
        HashSet<JsonObject> liftedJson = [];
        Dictionary<WriteNode, JsonObject> emittedLabels = [];
        var containedJson = new JsonArray();
        var childrenAdmitted = true;
        ResourceEmitter numbering = null!;
        numbering = new ResourceEmitter(contained =>
        {
            if (!populated.Contains(contained))
            {
                return null;
            }

            if (!ids.TryGetValue(contained, out var id))
            {
                id = _identities.Assign(contained);
                ids.Add(contained, id);
                var slot = containedJson.Count;
                containedJson.Add((JsonNode?)null);
                var child = numbering.EmitResource(contained.Node, id, null);
                containedJson[slot] = child;
                childrenAdmitted &= MemberAdmission.AdmitMember(child, contained.Root.Origin, _issues, contained: true);
                ReportWrittenId(contained, id);
            }

            return "#" + id;
        }, integrity: integrity, onCoding: !_labelLedger.Any ? null : (node, json) =>
        {
            if (node.Element?.Name == "security" && node.Parent is { } meta && IsResourceMeta(meta) && meta.Parent == _root)
            {
                emittedLabels[node] = json;
            }

            if (liftedNodes.Contains(node))
            {
                liftedJson.Add(json);
            }
        });
        var resource = numbering.EmitResource(_root, null, containedJson);
        if (bundleEntry?.Root.Exhausted == true)
        {
            return null;
        }

        if (containedJson.Count == 0)
        {
            resource.Remove("contained");
        }
        else if (!childrenAdmitted)
        {
            return null;
        }

        ReportUnreferenced(populated, ids);
        foreach (var target in _contained)
        {
            var written = target.Node.ChildrenOf("id").FirstOrDefault(n => n.Populated)?.Value?.GetValue<string>();
            if (written is not null && written != ids.GetValueOrDefault(target))
            {
                integrity.DisplacedId(written);
            }
        }

        var keep = CanRelease(bundlePruned: false);
        if (bundleEntry?.Root.Exhausted == true)
        {
            return null;
        }

        ReportContainedLabels(labels, moved: keep);
        if (keep && bundleEntry is not null)
        {
            bundleEntry.Recheck = () => CanRelease(bundlePruned: true) && resource.Count > 1;
        }

        return keep ? resource : null;

        bool CanRelease(bool bundlePruned)
        {
            var localPruned = integrity.Apply(resource);
            if (bundleEntry?.Root.Exhausted == true)
            {
                return false;
            }

            if (localPruned || bundlePruned)
            {
                integrity.TrimNumberedOrphans(resource);
            }

            if (_labelLedger.Any && !_labelLedger.Preserved(resource, ids, emittedLabels, duplicates, _issues))
            {
                return false;
            }

            // A dropped Reference may have been the last independent content at the preliminary liveness check.
            var onlyLifted = labels.Count != 0 && resource.All(p => p.Key is "resourceType" or "meta")
                && (resource["meta"] is not JsonObject meta || (meta.All(p => p.Key == "security")
                    && meta["security"] is JsonArray codings && codings.OfType<JsonObject>().All(liftedJson.Contains)));
            return !onlyLifted;
        }
    }

    // A URL may be written first and its value in a later mapping. Only now is the write complete.
    // Check before contained-label lifting and liveness probes, which may omit the occurrence altogether.
    private void CheckIncrementalExtensions(WriteNode node)
    {
        if (node.PopulationOrigin is not { } origin)
        {
            return;
        }

        if (node.ExtensionBodyProblem is { } problem)
        {
            var path = ContainedIdentities.PathOf(node);
            Report(new WriteFailure(FhirConnectIssueCodes.IncompleteExtension, problem), origin, path);
            if (IsSecurityTarget(node))
            {
                WithholdOwner(origin, path);
            }
        }

        foreach (var child in node.ChildNames.SelectMany(node.ChildrenOf))
        {
            CheckIncrementalExtensions(child);
        }
    }

    // Occurrence invariant: reservations never rebind. Imports precede separate collection reservations;
    // competing singleton identities conflict. Reusable handles bind to the first compatible imported item
    // satisfying their literals, recursively sharing equivalent pending descendants. Pending collection selectors
    // requiring different values on the same singleton path stay separate. Ambiguity refuses the whole merge.
    private static WriteFailure? Absorb(WriteNode target, WriteNode incoming, string name)
    {
        var pending = target.ChildrenOf(name).ToList();
        var items = incoming.ChildrenOf(name).ToList();
        for (var index = 0; index < items.Count; index++)
        {
            target.AttachAt(items[index], index);
        }

        foreach (var occurrence in pending)
        {
            if (Reconcile(occurrence, target, items) is { } conflict)
            {
                return conflict;
            }
        }

        return null;
    }

    private static WriteFailure? Reconcile(WriteNode held, WriteNode owner, IReadOnlyList<WriteNode> candidates)
    {
        var element = held.Element!;
        WriteNode? match = null;
        if (!held.IsReserved)
        {
            var reusable = candidates.Where(candidate => !candidate.IsReserved && (held.Type is null || candidate.Type is null || held.Type == candidate.Type));
            match = reusable.FirstOrDefault(candidate => candidate.Populated && held.Discriminators.All(d => PathResolver.MatchesContent(candidate, d)));
            if (match is null)
            {
                var pending = reusable.Where(candidate => !candidate.Populated &&
                    (!element.IsCollection || !Discriminator.AreProvablyDisjoint(held.Discriminators, candidate.Discriminators))).ToList();
                if (pending.Count == 1 && SameSelector(held, pending[0]))
                {
                    match = pending[0];
                }
                else if (pending.Count != 0)
                {
                    return WriteFailure.Conflict($"pending selectors of '{element.Name}' cannot be bound unambiguously");
                }
            }
        }

        if (match is null)
        {
            if (!element.IsCollection && candidates.Count != 0)
            {
                return WriteFailure.Conflict($"'{element.Name}' does not repeat and the merge requires a separate occurrence");
            }

            if (held.Parent != owner)
            {
                held.Parent!.Detach(held);
                owner.Attach(held);
            }

            return null;
        }

        held.Parent!.Detach(held);
        held.ForwardTo(match);
        match.Type ??= held.Type;
        foreach (var name in held.ChildNames.ToList())
        {
            // Only compare across the two parents, never rebind siblings moved from the same parent.
            var peers = match.ChildrenOf(name).ToList();
            foreach (var child in held.ChildrenOf(name).ToList())
            {
                if (Reconcile(child, match, peers) is { } conflict)
                {
                    return conflict;
                }
            }
        }

        return null;
    }

    private static bool SameSelector(WriteNode left, WriteNode right) =>
        left.Discriminators.All(d => PathResolver.Matches(right, d)) && right.Discriminators.All(d => PathResolver.Matches(left, d));

    private static bool Contradicts(WriteNode node, WriteNode incoming, string name)
    {
        // A writer link is an identity; its provisional text is a placeholder a literal can spell. Content holding a
        // link therefore never equals an import, which holds literals only. Only the content the comparison below sees
        // counts: a separately reserved occurrence is neither compared with the import nor replaced by it.
        if (node.ChildrenOf(name).Concat(incoming.ChildrenOf(name)).Any(child => child.Populated && !child.IsReserved && HoldsLink(child, omitReservations: true)))
        {
            return true;
        }

        var element = incoming.ChildrenOf(name)[0].Element!;
        var existingJson = new JsonObject();
        var incomingJson = new JsonObject();
        ResourceEmitter.Provisional.EmitElement(existingJson, node, element);
        ResourceEmitter.Provisional.EmitElement(incomingJson, incoming, element);
        return !JsonNode.DeepEquals(existingJson, incomingJson);
    }

    private bool SetValueCore(FhirWriteTarget target, string fhirType, JsonNode value, JsonObject? primitiveElement, out bool empty)
    {
        empty = false;
        var allowed = target.Node.AllowedTypes;
        if (R4Schema.MatchType(allowed, fhirType) is not { } type)
        {
            return Refuse(WriteFailure.Schema($"a {fhirType} cannot be written here (allowed: {string.Join(", ", allowed.Select(allowedType => allowedType.Code))})"), target);
        }

        if (type == "xhtml")
        {
            return Refuse(WriteFailure.Schema(WriteFailure.NarrativeUnsupportedMessage), target);
        }

        return R4Schema.IsPrimitive(type) ? SetPrimitiveValue(target, type, value, primitiveElement) : MergeComplexValue(target, type, value, primitiveElement, out empty);
    }

    private bool SetPrimitiveCore(FhirWriteTarget target, string text)
    {
        var type = target.Node.Type;
        if (type is null)
        {
            return Refuse(WriteFailure.Schema($"'{target.Node.Element!.Name}' is a choice element; select its type with ofType() or as() to write a constant"), target);
        }

        if (!R4Schema.IsPrimitive(type))
        {
            return Refuse(WriteFailure.Schema($"a {type} is not a primitive, so a constant cannot be written to it"), target);
        }

        if (type == "xhtml")
        {
            return Refuse(WriteFailure.Schema(WriteFailure.NarrativeUnsupportedMessage), target);
        }

        return PrimitiveText.TryConvert(type, text, out var value, out var reason)
            ? WritePrimitive(target.Node, value, null, target)
            : Refuse(WriteFailure.InvalidValue(reason), target);
    }

    private bool SetReferenceCore(FhirWriteTarget target, ContainedRef contained, bool replaceContent, out bool discarded)
    {
        discarded = false;
        var node = target.Node;
        var allowed = node.AllowedTypes;
        if (allowed.FirstOrDefault(type => type.Code == "Reference") is not { } referenceType)
        {
            return Refuse(WriteFailure.Schema($"a Reference cannot be written here (allowed: {string.Join(", ", allowed.Select(type => type.Code))})"), target);
        }

        if (!R4Schema.AllowsTarget(referenceType, contained.ResourceType))
        {
            var targets = referenceType.TargetProfiles.Select(profile => profile[(profile.LastIndexOf('/') + 1)..]);
            return Refuse(WriteFailure.Schema($"a {contained.ResourceType} is not a target of this Reference (allowed: {string.Join(", ", targets)})"), target);
        }

        // The link stages a reference slot inside the Reference object, which no earlier charge covered: charge it first.
        if (node.EnclosingContainers + 1 > MaxJsonContainers)
        {
            return Refuse(WriteFailure.TooDeep, target);
        }

        discarded = replaceContent && node.Type == "Reference" && DiscardContent(node, contained);
        if (discarded)
        {
            _labelLedger.BeforeDestructiveChange(node, _journal);
        }

        var slotElement = R4Schema.Element("Reference", "reference")!;
        var existing = node.Type is null ? null : node.FirstChild(slotElement, _ => true);
        if (existing?.Link == contained)
        {
            return true;
        }

        if (existing is { Populated: true })
        {
            return Refuse(WriteFailure.Conflict("already holds a reference, so it is not pointed at another contained resource"), target);
        }

        node.Type ??= "Reference";
        var slot = existing ?? node.AddChild(slotElement, slotElement.Types[0], []);
        slot.Link = contained;
        return TryPopulate(slot, target);
    }

    private HashSet<ContainedRef> DisplacedTargets(WriteNode reference, ContainedRef replacement, List<(string Fragment, FhirWriteOrigin Origin, string Path)> removedLiterals)
    {
        HashSet<ContainedRef> displaced = [];
        Stack<WriteNode> pending = new(reference.ChildNames.SelectMany(reference.ChildrenOf).Where(child => child.Link != replacement));
        while (pending.TryPop(out var node))
        {
            if (node.Link is { } old && old != replacement)
            {
                displaced.Add(old);
            }
            else if (node.Parent?.Type == "Reference" && node.Element?.Name == "reference" && node.Value is { } value
                && value.TryGetValue<string>(out var text) && text.StartsWith('#'))
            {
                DisplaceLiteral((text[1..], node.ValueOrigin!, ContainedIdentities.PathOf(node)));
            }

            foreach (var literal in LocalReferenceIntegrity.MetadataLiterals(node))
            {
                DisplaceLiteral(literal);
            }

            foreach (var child in node.ChildNames.SelectMany(node.ChildrenOf))
            {
                pending.Push(child);
            }
        }

        return displaced;

        void DisplaceLiteral((string Fragment, FhirWriteOrigin Origin, string Path) literal)
        {
            var resolved = _identities.Resolve(literal.Fragment);
            if (resolved != replacement)
            {
                removedLiterals.Add(literal);
                if (resolved is not null)
                {
                    displaced.Add(resolved);
                }
            }
        }
    }

    /// <summary>
    /// Detaches every occurrence below a Reference occurrence except a reference slot already linked to
    /// <paramref name="contained"/>; returns whether any of them had content.
    /// </summary>
    private static bool DiscardContent(WriteNode reference, ContainedRef contained)
    {
        var discarded = false;
        foreach (var name in reference.ChildNames.ToList())
        {
            foreach (var child in reference.ChildrenOf(name).Where(child => child.Link != contained).ToList())
            {
                discarded |= child.Populated;
                reference.Detach(child);
                child.Discard();
            }
        }

        return discarded;
    }

    private bool SetPrimitiveValue(FhirWriteTarget target, string type, JsonNode value, JsonObject? primitiveElement)
    {
        if (!PrimitiveText.HasJsonKind(type, value))
        {
            return Refuse(WriteFailure.Schema($"a {type} value must be a JSON {PrimitiveText.JsonKindName(type)}, not a JSON {PrimitiveText.KindName(value)}"), target);
        }

        if (!PrimitiveText.IsLexicallyValid(type, (JsonValue)value))
        {
            return Refuse(WriteFailure.InvalidValue($"the value is not a valid {type}"), target);
        }

        JsonObject? canonicalElement = null;
        if (primitiveElement is not null && JsonValueImporter.ImportPrimitiveElement(primitiveElement, target.Node, target.Origin, out canonicalElement) is { } error)
        {
            return Refuse(WriteFailure.Schema($"the '_' object does not fit the Element schema: {error}"), target);
        }

        if (!WritePrimitive(target.Node, (JsonValue)value, canonicalElement, target))
        {
            return false;
        }

        target.Node.Type ??= type;
        return true;
    }

    private bool MergeComplexValue(FhirWriteTarget target, string type, JsonNode value, JsonObject? primitiveElement, out bool empty)
    {
        empty = false;
        if (value is not JsonObject json)
        {
            return Refuse(WriteFailure.Schema($"a {type} value must be a JSON object, not a JSON {PrimitiveText.KindName(value)}"), target);
        }

        if (primitiveElement is not null)
        {
            return Refuse(WriteFailure.Schema($"a '_' object applies only to primitives, not to a {type}"), target);
        }

        var node = target.Node;
        var incoming = WriteNode.CreateDetached(_journal, node.Parent, node.Element, type);
        if (JsonValueImporter.Import(json, incoming, target.Origin) is { } error)
        {
            return Refuse(WriteFailure.Schema($"the {type} value does not fit the schema: {error}"), target);
        }

        // The importer attaches only occurrences with content, so an empty import is a value without any.
        empty = !incoming.ChildNames.Any();
        var added = false;
        foreach (var name in incoming.ChildNames)
        {
            if (node.ChildrenOf(name).Any(child => child.Populated && !child.IsReserved))
            {
                if (Contradicts(node, incoming, name))
                {
                    return Refuse(WriteFailure.Conflict($"'{name}' already holds different content, so the {type} value is not written"), target);
                }

                continue;
            }

            node.Type ??= type;
            if (Absorb(node, incoming, name) is { } conflict)
            {
                return Refuse(conflict, target);
            }

            added = true;
        }

        return !added || TryPopulate(node, target);
    }

    private bool WritePrimitive(WriteNode node, JsonValue value, JsonObject? primitiveElement, FhirWriteTarget target)
    {
        if (node.Link is not null)
        {
            return Refuse(WriteFailure.Conflict($"already references a contained {node.Link.ResourceType}, so the value is not written"), target);
        }

        if (node.Value is not null && !JsonNode.DeepEquals(node.Value, value))
        {
            return Refuse(WriteFailure.Conflict("already holds a different value, so the value is not written"), target);
        }

        if (primitiveElement is not null && node.PrimitiveElement is { } existing && !JsonNode.DeepEquals(existing.Content, primitiveElement))
        {
            return Refuse(WriteFailure.Conflict("already holds a different '_' object"), target);
        }

        // The value is staged before population, so where() literals applied by TryPopulate see it and a
        // contradiction refuses the whole write (the caller rolls the journal back).
        if (node.Value is null)
        {
            node.SetValue((JsonValue)value.DeepClone(), target.Origin);
        }

        if (primitiveElement is not null)
        {
            node.PrimitiveElement ??= ((JsonObject)primitiveElement.DeepClone(), target.Origin);
        }

        return TryPopulate(node, target);
    }

    /// <summary>
    /// Marks <paramref name="node"/> and its pending ancestors populated, unless one of them is a second occurrence of a
    /// singleton that already has a value. Newly populated <c>where()</c> occurrences then receive their literals; a
    /// literal that contradicts content already staged refuses the write.
    /// </summary>
    private bool TryPopulate(WriteNode node, FhirWriteTarget target)
    {
        _labelLedger.Touch(node);
        List<WriteNode> pending = [];
        for (var current = node; current is { Populated: false }; current = current.Parent)
        {
            pending.Add(current);
        }

        if (pending.Find(occurrence => occurrence.Element is { IsCollection: false } && occurrence.Parent!.HasPopulatedSibling(occurrence)) is { } blocked)
        {
            return Refuse(WriteFailure.Conflict($"'{blocked.Element!.Name}' does not repeat and already has a value, so this occurrence is not written"), target);
        }

        pending.ForEach(occurrence => occurrence.PopulationOrigin = target.Origin);
        for (var index = pending.Count - 1; index >= 0; index--)
        {
            foreach (var discriminator in pending[index].Discriminators)
            {
                if (!WriteDiscriminator(pending[index], discriminator, target))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool WriteDiscriminator(WriteNode occurrence, Discriminator discriminator, FhirWriteTarget target)
    {
        // Any populated value at the path that equals the literal satisfies it (the second coding, say); only otherwise
        // is the literal written, at the first occurrence of each step.
        if (PathResolver.MatchesContent(occurrence, discriminator))
        {
            return true;
        }

        var leaf = occurrence;
        foreach (var element in discriminator.Path)
        {
            leaf = leaf.FirstChild(element, _ => true) ?? leaf.AddChild(element, element.Types[0], []);
        }

        if (leaf.Link is not null || (leaf.Value is not null && !JsonNode.DeepEquals(leaf.Value, discriminator.Value)))
        {
            return Refuse(WriteFailure.Conflict($"the value contradicts the where({discriminator.PathText}=...) literal of '{occurrence.Element!.Name}', so it is not written"), target);
        }

        if (leaf.Value is null)
        {
            leaf.SetValue((JsonValue)discriminator.Value.DeepClone(), target.Origin);
        }

        return TryPopulate(leaf, target);
    }

    // Remove forbidden fields before checking liveness, saving labels and their source positions until we know
    // whether the owner itself will be emitted. Nested contained references belong to this same top-level owner.
    private List<(WriteNode Coding, string SourcePath)> DetachForbiddenContainedMeta(bool report = true)
    {
        List<(WriteNode, string)> labels = [];
        foreach (var contained in _contained.Where(contained => !contained.Node.IsWithheld))
        {
            foreach (var meta in contained.Node.ChildrenOf("meta"))
            {
                foreach (var name in new[] { "versionId", "lastUpdated", "security" })
                {
                    foreach (var child in meta.ChildrenOf(name).ToArray())
                    {
                        if (child.PopulationOrigin is { } origin)
                        {
                            meta.Detach(child);
                            var path = contained.Root.Path + ".meta." + name;
                            if (name == "security")
                            {
                                labels.Add((child, path));
                            }
                            else if (report)
                            {
                                Report(WriteFailure.Schema($"FHIR forbids meta.{name} on a contained resource, so it is omitted"), origin, path);
                            }
                        }
                    }
                }
            }
        }

        return labels;
    }

    private bool ApplyContainedLabels(List<(WriteNode Coding, string SourcePath)> labels, HashSet<ContainedRef> populated,
        Dictionary<WriteNode, WriteNode>? duplicates = null)
    {
        if (labels.Count == 0)
        {
            return true;
        }

        // Use the same emission rules as numbering: a pending node or a link to a pruned resource is not content.
        // Pruned children's labels still protect a surviving owner, but must never manufacture one.
        var probe = new ResourceEmitter(link => populated.Contains(link) ? "#" : null);
        var emitOwner = probe.EmitResource(_root, null, null).Count > 1;
        if (!emitOwner)
        {
            return false;
        }

        // A pending meta may have an unrelated where() selector. Only extend a meta that was actually written.
        var meta = _root.ChildrenOf("meta").SingleOrDefault(node => node.Populated);
        if (meta is null)
        {
            meta = _root.AddChild(R4Schema.Element(ResourceType, "meta")!, "Meta", []);
            meta.PopulationOrigin = labels[0].Coding.PopulationOrigin;
            _root.PopulationOrigin ??= meta.PopulationOrigin;
        }

        // Only an entirely equal Coding is a duplicate: a shared (system, code) can differ in version, display,
        // userSelected, id, extensions or primitive metadata, and a lifted Coding is never truncated to the owner's.
        // Labels without a code, and Codings holding a link, are always kept separately. Without a ledger to record
        // duplicates (the reference-order probe) nothing is coalesced: a coalesced Coding holds no link to order.
        var kept = duplicates is null ? null : IndexCodings(meta.ChildrenOf("security").Where(n => n.Populated));
        foreach (var (label, _) in labels)
        {
            if (kept is not null && ComparableText(label) is { } text)
            {
                // The text only finds a candidate; equal content is confirmed occurrence by occurrence. On a collision
                // the label is kept beside the indexed Coding: never a loss, at worst a repeat.
                if (kept.TryGetValue(text, out var same) && SameContent(same, label))
                {
                    duplicates!.Add(label, same);
                    continue;
                }

                kept.TryAdd(text, label);
            }

            // Both positions are Meta.security: move the entire validated Coding, including extensions and primitive metadata.
            meta.Attach(label);
        }

        return true;

        // Each comparable Coding is emitted once, in schema order, as a lookup key. A number spelled differently
        // (1.0, 1.00) gives another key, which keeps both Codings.
        static Dictionary<string, WriteNode> IndexCodings(IEnumerable<WriteNode> codings)
        {
            Dictionary<string, WriteNode> index = new(StringComparer.Ordinal);
            foreach (var coding in codings)
            {
                if (ComparableText(coding) is { } text)
                {
                    index.TryAdd(text, coding);
                }
            }

            return index;
        }

        static string? ComparableText(WriteNode coding) =>
            coding.ChildrenOf("code").Any(node => node.Populated && node.Value is not null) && !HoldsLink(coding)
                ? CodingContent.EmitContent(coding).ToJsonString()
                : null;
    }

    // Entire equality of two link-free occurrences: type, value, primitive metadata and every populated child in order,
    // compared directly rather than through a serialization that could map distinct content to the same text.
    private static bool SameContent(WriteNode left, WriteNode right)
    {
        if (left.Type != right.Type || !SameValue(left.Value, right.Value)
            || !JsonNode.DeepEquals(left.PrimitiveElement?.Content, right.PrimitiveElement?.Content))
        {
            return false;
        }

        foreach (var name in left.ChildNames.Union(right.ChildNames))
        {
            var leftChildren = left.ChildrenOf(name).Where(child => child.Populated).ToList();
            var rightChildren = right.ChildrenOf(name).Where(child => child.Populated).ToList();
            if (leftChildren.Count != rightChildren.Count || leftChildren.Where((child, index) => !SameContent(child, rightChildren[index])).Any())
            {
                return false;
            }
        }

        return true;

        static bool SameValue(JsonValue? left, JsonValue? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return left.GetValueKind() == JsonValueKind.String && right.GetValueKind() == JsonValueKind.String
                ? string.Equals(left.GetValue<string>(), right.GetValue<string>(), StringComparison.Ordinal)
                : JsonNode.DeepEquals(left, right);
        }
    }

    // Provisional link text is a placeholder, not an identity: a literal can spell it. Content holding a writer link
    // therefore never equals other content. omitReservations mirrors the emitter filter of the content being compared.
    private static bool HoldsLink(WriteNode node, bool omitReservations = false) =>
        node.Link is not null || node.ChildNames.SelectMany(node.ChildrenOf)
            .Any(child => child.Populated && !(omitReservations && child.IsReserved) && HoldsLink(child, omitReservations));

    /// <summary>
    /// Returns the contained resources with content: own content, or (repeatedly) a reference to one that has content.
    /// A resource whose only content is references to empty ones is empty, as are mutually referencing ones without content.
    /// </summary>
    private HashSet<ContainedRef> PopulatedContained(IEnumerable<ContainedRef>? retiring = null)
    {
        HashSet<ContainedRef> populated = retiring is null ? [] : [.. retiring];
        var probe = new ResourceEmitter(contained => populated.Contains(contained) ? "#" : null);
        bool grew;
        do
        {
            grew = false;
            foreach (var contained in _contained.Where(contained => !contained.Node.IsWithheld && !populated.Contains(contained)))
            {
                if (probe.EmitResource(contained.Node, null, null).Any(property => property.Key is not "resourceType" and not "id"))
                {
                    grew = populated.Add(contained);
                }
            }
        }
        while (grew);

        return populated;
    }

    // Snapshot while the old edges still exist. Force linked retiring targets into the walk even if
    // their value failed before they acquired other content. Clean runs use only the normal final walk.
    private List<ContainedRef> PopulatedReferenceOrder(IEnumerable<ContainedRef> retiring)
    {
        var mark = _journal.Mark();
        try
        {
            // Use the same dom-4/dom-5 normalization as final emission. It can both empty a contained
            // resource and move a Coding with its own Reference to an earlier schema position.
            var labels = DetachForbiddenContainedMeta(report: false);
            var populated = PopulatedContained(retiring);
            ApplyContainedLabels(labels, populated);
            List<ContainedRef> order = [];
            HashSet<ContainedRef> seen = [];
            ResourceEmitter probe = null!;
            probe = new ResourceEmitter(target =>
            {
                if (populated.Contains(target) && seen.Add(target))
                {
                    order.Add(target);
                    probe.EmitResource(target.Node, null, null);
                }

                return null;
            });
            probe.EmitResource(_root, null, null);
            return order;
        }
        finally
        {
            _journal.Rollback(mark);
        }
    }

    private void PinObservedOrdinals()
    {
        if (_identities.HasObservableOrder(_journal, _contained.Count))
        {
            _identities.Pin(PopulatedReferenceOrder([]));
        }
    }

    private void ReportContainedLabels(List<(WriteNode Coding, string SourcePath)> labels, bool moved)
    {
        var warning = WriteFailure.Schema(moved ? "the contained meta.security label was moved to the container's meta.security"
            : "the contained meta.security label has no container to protect; the container is omitted");
        foreach (var (coding, sourcePath) in labels)
        {
            Report(warning, coding.PopulationOrigin!, sourcePath);
        }
    }

    private void ReportWrittenId(ContainedRef contained, string id)
    {
        if (contained.Node.ChildrenOf("id").Any(child => child.Populated && child.Value is not null))
        {
            Report(WriteFailure.Conflict($"contained resource ids are assigned by the writer, so the written id is replaced by '{id}'"), contained.Root.Origin, contained.Root.Path + ".id");
        }
    }

    private void ReportUnreferenced(HashSet<ContainedRef> populated, Dictionary<ContainedRef, string> ids)
    {
        foreach (var contained in _contained.Where(contained => populated.Contains(contained) && !ids.ContainsKey(contained)))
        {
            Report(
                WriteFailure.Schema($"the contained {contained.ResourceType} was never referenced from the resource; FHIR requires contained resources to be referenced (dom-3), so it is not written"),
                contained.Root.Origin,
                contained.Root.Path);
        }
    }

    /// <summary>
    /// Runs one write as a unit: its changes are committed only when it succeeds, and rolled back when it is refused or
    /// throws (an unexpected exception still propagates, after the rollback).
    /// </summary>
    private bool Atomically(FhirWriteTarget target, Func<bool> write, bool carriesSecurity = false, bool deferOrdinals = false)
    {
        var mark = _journal.Mark();
        var succeeded = false;
        try
        {
            if (RefusedAsDiscarded(target, target.Origin, target.Path) || !write())
            {
                return false;
            }

            _labelLedger.RecordWrite(target.Node, _journal);
            succeeded = true;
            return true;
        }
        finally
        {
            _labelLedger.EndWrite();
            Finish(succeeded, mark);
            if (succeeded && _leafWritten is not null && target.Node.Populated)
            {
                _leafWritten = true;
            }

            if (succeeded && !deferOrdinals)
            {
                PinObservedOrdinals();
            }

            if (!succeeded && (carriesSecurity || target.SelectsSecurity || IsSecurityTarget(target.Node)))
            {
                WithholdOwner(target.Origin, target.Path);
            }
        }
    }

    // Look at the submitted value, not the tree after rollback: a sibling conflict may discard a valid label.
    private static bool CarriesSecurity(WriteNode target, JsonNode value, string fhirType)
    {
        // Meta is also a legal extension value. Only a resource's own meta classifies that resource.
        var metaValue = IsResourceMeta(target);
        var resourceValue = target.Parent is null || (!metaValue && value is JsonObject && R4Schema.IsConcreteResource(fhirType));
        if (!metaValue && !resourceValue)
        {
            return false;
        }

        if (value is not JsonObject json)
        {
            // A whole Meta/resource payload that cannot be inspected as an object is not provably unlabelled.
            return true;
        }

        try
        {
            return (metaValue && json.ContainsKey("security")) || (resourceValue && MayCarryLabel(json));
        }
        catch (ArgumentException)
        {
            // A lazy object with duplicate keys cannot establish that the refused payload was unlabelled.
            return true;
        }

        // A value cannot carry resources, so a payload with contained resources is refused whole. Their labels would
        // have been lifted to the owner (dom-5), so they protect it like its own. An embedded resource's label
        // (Parameters.parameter.resource) protects only that resource, which is not written either. Inspection is
        // bounded in depth (FHIR does not nest contained resources at all) and in resources visited; an inspection that
        // cannot finish assumes the worst.
        static bool MayCarryLabel(JsonObject payload)
        {
            var budget = MaxInspectedContainedResources;
            Stack<(JsonObject Resource, int Depth)> pending = new([(payload, 0)]);
            while (pending.TryPop(out var next))
            {
                var (resource, depth) = next;
                if (resource.TryGetPropertyValue("meta", out var member) && (member is not JsonObject meta || meta.ContainsKey("security")))
                {
                    return true;
                }

                if (!resource.TryGetPropertyValue("contained", out var contained))
                {
                    continue;
                }

                if (depth == MaxInspectedContainedDepth)
                {
                    return true;
                }

                IEnumerable<JsonNode?> children = contained switch { JsonArray items => items, JsonObject child => [child], _ => [] };
                foreach (var child in children)
                {
                    // Every slot is charged, whatever it holds: a malformed entry is inspected too.
                    if (--budget < 0)
                    {
                        return true;
                    }

                    if (child is JsonObject containedResource)
                    {
                        pending.Push((containedResource, depth + 1));
                    }
                }
            }

            return false;
        }
    }

    internal static bool IsResourceMeta(WriteNode node) => node is { Element.Name: "meta", Parent.Parent: null };

    // Whether a JSON value opens more than budget nested containers (objects and arrays alike, as emitted). Iterative,
    // and stops at the first container past the budget, whatever the value's actual depth.
    private static bool NestsDeeper(JsonNode value, int budget)
    {
        Stack<(JsonNode Node, int Level)> pending = new([(value, 1)]);
        while (pending.TryPop(out var next))
        {
            var (node, level) = next;
            if (node is not (JsonObject or JsonArray))
            {
                continue;
            }

            if (level > budget)
            {
                return true;
            }

            try
            {
                IEnumerable<JsonNode?> children = node is JsonObject json ? json.Select(member => member.Value) : (JsonArray)node;
                foreach (var child in children)
                {
                    if (child is not null)
                    {
                        pending.Push((child, level + 1));
                    }
                }
            }
            catch (ArgumentException)
            {
                // A lazy object with duplicate members: the importer refuses that object before reading below it.
            }
        }

        return false;
    }

    // A resource Meta occurrence resolved through a where(security...) selector, whether or not it is populated yet.
    private static bool SelectsSecurity(WriteNode node) => IsResourceMeta(node) && node.Discriminators.Any(d => d.Path[0].Name == "security");

    internal static bool IsSecurityTarget(WriteNode node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if ((current.Element?.Name == "security" && IsResourceMeta(parent))
                || (IsResourceMeta(current) && !current.Populated && current.Discriminators.Any(d => d.Path[0].Name == "security")))
            {
                return true;
            }
        }

        return false;
    }

    private void CheckRefusedPath(FhirWriteTarget parent, string text, FhirWriteOrigin origin, string path,
        IReadOnlyList<PathStep> prefix, bool speculative)
    {
        if (parent.SelectsSecurity || MayAddressResourceMeta(parent.Node, text, prefix, speculative))
        {
            WithholdOwner(origin, path);
        }
    }

    private static bool MayAddressResourceMeta(WriteNode start, string text, IReadOnlyList<PathStep> prefix, bool speculative)
    {
        if (start.Parent is not null)
        {
            for (var node = start; node is not null; node = node.Parent)
            {
                if (IsResourceMeta(node))
                {
                    return true;
                }
            }

            return false;
        }

        foreach (var step in prefix)
        {
            if (step.Kind == PathStepKind.Element)
            {
                return step.Name == "meta";
            }
        }

        // The rejected syntax left no element to establish whether this is the resource's own Meta. Look only
        // for an exact name in a plausible navigation position, not a quoted value or a longer identifier.
        return speculative && NamesMeta(text);

        static bool NamesMeta(string text)
        {
            var atStep = true;
            for (var index = 0; index < text.Length; index++)
            {
                var ch = text[index];
                if (char.IsWhiteSpace(ch) || (atStep && ch == '('))
                {
                    continue;
                }

                if (ch is '\'' or '"' or '`')
                {
                    var start = index + 1;
                    while (++index < text.Length && text[index] != ch)
                    {
                        if (text[index] == '\\')
                        {
                            index++;
                        }
                    }

                    if (atStep && ch == '`' && index < text.Length && text.AsSpan(start, index - start) is "meta")
                    {
                        return true;
                    }
                }
                else if (atStep && text.AsSpan(index).StartsWith("meta", StringComparison.Ordinal)
                    && (index + 4 == text.Length || (text[index + 4] != '_' && !char.IsLetterOrDigit(text[index + 4]))))
                {
                    return true;
                }

                atStep = ch == '.';
            }

            return false;
        }
    }

    internal void WithholdOwner(FhirWriteOrigin origin, string path)
    {
        // A contained frame can write the same source into the owning resource. Dropping just the child
        // cannot undo those writes. Keep the failed write's position but withhold the publication unit.
        if (_root.TryWithholdResource())
        {
            Report(WriteFailure.ResourceWithheld, origin, path);
        }
    }

    /// <summary>
    /// Ends one operation that started at journal position <paramref name="mark"/>. Outside a leaf unit it commits or
    /// rolls back the whole log; inside one, success leaves the changes to the unit and failure undoes only its own.
    /// </summary>
    private void Finish(bool succeeded, int mark)
    {
        if (_leafWritten is not null)
        {
            if (!succeeded)
            {
                _journal.Rollback(mark);
            }
        }
        else if (succeeded)
        {
            _journal.Commit();
        }
        else
        {
            _journal.Rollback();
        }
    }

    /// <summary>Reports a refused write through <paramref name="target"/> and returns false.</summary>
    private bool Refuse(WriteFailure failure, FhirWriteTarget target)
    {
        Report(failure, target.Origin, target.Path);
        return false;
    }

    private void Report(WriteFailure failure, FhirWriteOrigin origin, string fhirPath) =>
        _issues.Add(failure.ToIssue(FhirConnectIssueSeverity.Warning, origin, fhirPath));

    /// <summary>Refuses, with an issue, a write through a handle to an occurrence a reference replacement discarded: it would never be emitted.</summary>
    private bool RefusedAsDiscarded(FhirWriteTarget target, FhirWriteOrigin origin, string path)
    {
        if (!target.Node.IsDiscarded)
        {
            return false;
        }

        Report(WriteFailure.Conflict("the occurrence was discarded when a reference replaced the content of its Reference, so nothing is written through it"), origin, path);
        return true;
    }

    private void EnsureOwned(FhirWriteTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Writer != this)
        {
            throw new ArgumentException("The handle belongs to another writer.", nameof(target));
        }
    }

    private void EnsureWritable()
    {
        if (_built)
        {
            throw new InvalidOperationException("The resource was built; the writer cannot be used any more.");
        }
    }
}
