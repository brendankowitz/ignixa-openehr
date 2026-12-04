// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Builds the typed model of one document from its JSON tree, reporting what the typed model needs
/// beyond the schema. Returns null when a required part could not be typed (always with a fatal issue).
/// </summary>
internal sealed class DocumentMapper
{
    private const string Root = "";

    // Key allowlists for the sections the pinned schema leaves open (verdict D3): an unknown key there would
    // otherwise be dropped silently. Rejected feature keys (conceptmap, operational) are reported as features.
    private static readonly HashSet<string> ModelRootKeys = Keys("grammar", "type", "metadata", "spec", "mappings", "preprocessor");
    private static readonly HashSet<string> ContextRootKeys = Keys("grammar", "type", "metadata", "spec", "context");
    private static readonly HashSet<string> MetadataKeys = Keys("name", "version");
    private static readonly HashSet<string> SpecKeys = Keys("system", "version", "extends", "unidirectional", "openEhrConfig", "fhirConfig");
    private static readonly HashSet<string> OpenEhrConfigKeys = Keys("archetype", "revision");
    private static readonly HashSet<string> FhirConfigKeys = Keys("structureDefinition");
    private static readonly HashSet<string> ContextKeys = Keys("scope", "profile", "template", "archetypes", "extensions", "contexts", "start");
    private static readonly HashSet<string> ProfileKeys = Keys("url", "version");
    private static readonly HashSet<string> TemplateKeys = Keys("id", "sem_ver");
    private static readonly HashSet<string> PreprocessorKeys = Keys("fhirCondition", "openehrCondition", "hierarchy");
    private static readonly HashSet<string> HierarchyKeys = Keys("with", "split");
    private static readonly HashSet<string> HierarchyWithKeys = Keys("fhir", "openehr", "value");
    private static readonly HashSet<string> SplitKeys = Keys("fhir", "openehr");
    private static readonly HashSet<string> SplitSideKeys = Keys("create", "path", "unique");

    private readonly IssueCollector _issues;
    private readonly FhirConnectLoadOptions _options;
    private readonly JsonFieldReader _fields;
    private readonly ConditionMapper _conditions;
    private readonly MappingMapper _mappings;

    public DocumentMapper(IssueCollector issues, FhirConnectLoadOptions options)
    {
        _issues = issues;
        _options = options;
        _fields = new JsonFieldReader(issues);
        _conditions = new ConditionMapper(issues, _fields);
        _mappings = new MappingMapper(issues, _fields, _conditions);
    }

    public FhirConnectDocument? Map(JsonObject root, FhirConnectDocumentKind kind)
    {
        _fields.RejectUnknownKeys(root, Root, kind == FhirConnectDocumentKind.Context ? ContextRootKeys : ModelRootKeys);
        var grammar = _fields.String(root, Root, "grammar", required: true);
        var metadata = MapMetadata(root);
        var spec = MapSpec(root, kind);
        return kind == FhirConnectDocumentKind.Context
            ? MapContext(root, grammar, metadata, spec)
            : MapModel(root, kind, grammar, metadata, spec);
    }

    private ModelDocument? MapModel(JsonObject root, FhirConnectDocumentKind kind, string? grammar, MappingMetadata? metadata, MappingSpec? spec)
    {
        if (kind == FhirConnectDocumentKind.Extension)
        {
            ExtensionRules.Check(root, _issues, _options.MaxDepth);
        }

        var preprocessor = MapPreprocessor(root);
        var placement = kind == FhirConnectDocumentKind.Extension ? MappingPlacement.ExtensionTopLevel : MappingPlacement.ModelTopLevel;
        var mappings = _mappings.MapList(_fields.Array(root, Root, "mappings"), "/mappings", placement);
        return grammar is null || metadata is null || spec is null
            ? null
            : new ModelDocument(kind, grammar, metadata, spec, preprocessor, mappings, _issues.Locate(Root));
    }

    private MappingMetadata? MapMetadata(JsonObject root)
    {
        var metadata = _fields.Object(root, Root, "metadata", required: true);
        if (metadata is null)
        {
            return null;
        }

        _fields.RejectUnknownKeys(metadata, "/metadata", MetadataKeys);
        var name = _fields.String(metadata, "/metadata", "name", required: true);
        var version = _fields.String(metadata, "/metadata", "version", required: true);
        return name is null || version is null ? null : new MappingMetadata(name, version);
    }

    private MappingSpec? MapSpec(JsonObject root, FhirConnectDocumentKind kind)
    {
        const string pointer = "/spec";
        var spec = _fields.Object(root, Root, "spec", required: true);
        if (spec is null)
        {
            return null;
        }

        _fields.RejectUnknownKeys(spec, pointer, SpecKeys, tolerated: FhirConnectFeatures.ConceptMap);
        var system = _fields.String(spec, pointer, "system", required: true);
        var version = _fields.String(spec, pointer, "version", required: true);
        var extends = _fields.String(spec, pointer, "extends");
        if (kind != FhirConnectDocumentKind.Extension && spec.ContainsKey("extends"))
        {
            // Only an extension extends a model; elsewhere the key (even 'extends: null') would be kept and silently ignored.
            _issues.Fatal(FhirConnectIssueCodes.InvalidValue, "/spec/extends", "'extends' is only valid in an extension file");
        }
        var unidirectional = _mappings.Direction(spec, pointer, "unidirectional");
        if (kind == FhirConnectDocumentKind.Context && spec.ContainsKey("unidirectional"))
        {
            // A context has no mappings of its own, so a file-wide direction would be kept and silently ignored.
            _issues.Fatal(
                FhirConnectIssueCodes.InvalidValue,
                "/spec/unidirectional",
                "spec.unidirectional is not supported on contexts; put unidirectional on the model or its mappings");
        }

        // A context binds a template and profile through 'context'; an archetype or structure definition in its spec
        // would be kept and silently ignored.
        foreach (var key in (string[])["openEhrConfig", "fhirConfig"])
        {
            if (kind == FhirConnectDocumentKind.Context && spec.ContainsKey(key))
            {
                _issues.Fatal(
                    FhirConnectIssueCodes.InvalidValue,
                    JsonPointerText.Append(pointer, key),
                    $"spec.{key} is not supported on contexts; it belongs on the models the context lists");
            }
        }
        var openEhr = _fields.Object(spec, pointer, "openEhrConfig");
        if (openEhr is not null)
        {
            _fields.RejectUnknownKeys(openEhr, "/spec/openEhrConfig", OpenEhrConfigKeys);
        }

        var archetype = openEhr is null ? null : _fields.String(openEhr, "/spec/openEhrConfig", "archetype");
        var revision = openEhr is null ? null : _fields.ScalarText(openEhr, "/spec/openEhrConfig", "revision");
        var fhir = _fields.Object(spec, pointer, "fhirConfig");
        if (fhir is not null)
        {
            _fields.RejectUnknownKeys(fhir, "/spec/fhirConfig", FhirConfigKeys);
        }

        var structureDefinition = fhir is null ? null : _fields.String(fhir, "/spec/fhirConfig", "structureDefinition");

        return system is null || version is null
            ? null
            : new MappingSpec(system, version, extends, unidirectional, archetype, revision, structureDefinition);
    }

    private ContextDocument? MapContext(JsonObject root, string? grammar, MappingMetadata? metadata, MappingSpec? spec)
    {
        const string pointer = "/context";
        var context = _fields.Object(root, Root, "context", required: true);
        if (context is null)
        {
            return null;
        }

        _fields.RejectUnknownKeys(context, pointer, ContextKeys, tolerated: FhirConnectFeatures.Operational);
        var scope = MapScope(context, pointer);
        var profile = Section(context, pointer, "profile", ProfileKeys) is { } p
            ? new ContextProfile(_fields.String(p, "/context/profile", "url"), _fields.String(p, "/context/profile", "version"))
            : null;
        var template = Section(context, pointer, "template", TemplateKeys) is { } t
            ? new ContextTemplate(_fields.String(t, "/context/template", "id"), _fields.String(t, "/context/template", "sem_ver"))
            : null;
        var archetypes = _fields.StringList(context, pointer, "archetypes");
        var extensions = _fields.StringList(context, pointer, "extensions");
        var contexts = _fields.StringList(context, pointer, "contexts");
        var start = _fields.String(context, pointer, "start", required: true);
        if (grammar is null || metadata is null || spec is null || profile is null || template is null || start is null)
        {
            return null;
        }

        return new ContextDocument(grammar, metadata, spec, scope, profile, template, archetypes, extensions, contexts, start, _issues.Locate(Root));
    }

    private ContextScope MapScope(JsonObject context, string pointer)
    {
        var text = _fields.String(context, pointer, "scope");
        if (text is null)
        {
            return ContextScope.Root;
        }

        if (!ModelTerms.TryScope(text, out var scope))
        {
            _issues.Fatal(FhirConnectIssueCodes.InvalidValue, $"{pointer}/scope", $"unknown scope '{MessageText.Excerpt(text)}'; expected root or sub");
        }

        return scope;
    }

    private Preprocessor? MapPreprocessor(JsonObject root)
    {
        const string pointer = "/preprocessor";
        var preprocessor = _fields.Object(root, Root, "preprocessor");
        if (preprocessor is null)
        {
            return null;
        }

        _fields.RejectUnknownKeys(preprocessor, pointer, PreprocessorKeys);
        var fhirCondition = _conditions.Map(preprocessor, pointer, "fhirCondition");
        var openEhrCondition = _conditions.Map(preprocessor, pointer, "openehrCondition");
        var hierarchy = _fields.Object(preprocessor, pointer, "hierarchy");
        return new Preprocessor(fhirCondition, openEhrCondition, hierarchy is null ? null : MapHierarchy(hierarchy, $"{pointer}/hierarchy"));
    }

    private HierarchyPreprocessor? MapHierarchy(JsonObject hierarchy, string pointer)
    {
        _fields.RejectUnknownKeys(hierarchy, pointer, HierarchyKeys);
        var with = _fields.Object(hierarchy, pointer, "with", required: true);
        if (with is not null)
        {
            _fields.RejectUnknownKeys(with, $"{pointer}/with", HierarchyWithKeys);
        }

        var split = _fields.Object(hierarchy, pointer, "split");
        var splitPointer = $"{pointer}/split";
        if (split is not null)
        {
            _fields.RejectUnknownKeys(split, splitPointer, SplitKeys);
        }

        var fhir = split is null ? null : MapSplit(split, splitPointer, "fhir");
        var openEhr = split is null ? null : MapSplit(split, splitPointer, "openehr");
        return with is null ? null : new HierarchyPreprocessor(_mappings.MapWith(with, $"{pointer}/with"), fhir, openEhr);
    }

    private HierarchySplit? MapSplit(JsonObject split, string pointer, string key)
    {
        var side = _fields.Object(split, pointer, key);
        if (side is null)
        {
            return null;
        }

        var sidePointer = JsonPointerText.Append(pointer, key);
        _fields.RejectUnknownKeys(side, sidePointer, SplitSideKeys);
        return new HierarchySplit(
            _fields.String(side, sidePointer, "create"),
            _fields.String(side, sidePointer, "path"),
            _fields.StringList(side, sidePointer, "unique"));
    }

    private static HashSet<string> Keys(params string[] keys) => new(keys, StringComparer.Ordinal);

    /// <summary>Reads a required object section and reports its keys outside <paramref name="keys"/>.</summary>
    private JsonObject? Section(JsonObject parent, string pointer, string key, HashSet<string> keys)
    {
        var section = _fields.Object(parent, pointer, key, required: true);
        if (section is not null)
        {
            _fields.RejectUnknownKeys(section, JsonPointerText.Append(pointer, key), keys);
        }

        return section;
    }
}
