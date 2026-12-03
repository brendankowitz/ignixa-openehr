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

    private readonly IssueCollector _issues;
    private readonly JsonFieldReader _fields;
    private readonly ConditionMapper _conditions;
    private readonly MappingMapper _mappings;

    public DocumentMapper(IssueCollector issues)
    {
        _issues = issues;
        _fields = new JsonFieldReader(issues);
        _conditions = new ConditionMapper(issues, _fields);
        _mappings = new MappingMapper(issues, _fields, _conditions);
    }

    public FhirConnectDocument? Map(JsonObject root, FhirConnectDocumentKind kind)
    {
        var grammar = _fields.String(root, Root, "grammar", required: true);
        var metadata = MapMetadata(root);
        var spec = MapSpec(root);
        return kind == FhirConnectDocumentKind.Context
            ? MapContext(root, grammar, metadata, spec)
            : MapModel(root, kind, grammar, metadata, spec);
    }

    private ModelDocument? MapModel(JsonObject root, FhirConnectDocumentKind kind, string? grammar, MappingMetadata? metadata, MappingSpec? spec)
    {
        var preprocessor = MapPreprocessor(root);
        var mappings = _mappings.MapList(_fields.Array(root, Root, "mappings"), "/mappings", nested: false);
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

        var name = _fields.String(metadata, "/metadata", "name", required: true);
        var version = _fields.String(metadata, "/metadata", "version", required: true);
        return name is null || version is null ? null : new MappingMetadata(name, version);
    }

    private MappingSpec? MapSpec(JsonObject root)
    {
        const string pointer = "/spec";
        var spec = _fields.Object(root, Root, "spec", required: true);
        if (spec is null)
        {
            return null;
        }

        var system = _fields.String(spec, pointer, "system", required: true);
        var version = _fields.String(spec, pointer, "version", required: true);
        var extends = _fields.String(spec, pointer, "extends");
        var unidirectional = _mappings.Direction(spec, pointer, "unidirectional");
        var openEhr = _fields.Object(spec, pointer, "openEhrConfig");
        var archetype = openEhr is null ? null : _fields.String(openEhr, "/spec/openEhrConfig", "archetype");
        var revision = openEhr is null ? null : _fields.ScalarText(openEhr, "/spec/openEhrConfig", "revision");
        var fhir = _fields.Object(spec, pointer, "fhirConfig");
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

        var scope = MapScope(context, pointer);
        var profile = _fields.Object(context, pointer, "profile", required: true) is { } p
            ? new ContextProfile(_fields.String(p, "/context/profile", "url"), _fields.String(p, "/context/profile", "version"))
            : null;
        var template = _fields.Object(context, pointer, "template", required: true) is { } t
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

        var fhirCondition = _conditions.Map(preprocessor, pointer, "fhirCondition");
        var openEhrCondition = _conditions.Map(preprocessor, pointer, "openehrCondition");
        var hierarchy = _fields.Object(preprocessor, pointer, "hierarchy");
        return new Preprocessor(fhirCondition, openEhrCondition, hierarchy is null ? null : MapHierarchy(hierarchy, $"{pointer}/hierarchy"));
    }

    private HierarchyPreprocessor? MapHierarchy(JsonObject hierarchy, string pointer)
    {
        var with = _fields.Object(hierarchy, pointer, "with", required: true);
        var split = _fields.Object(hierarchy, pointer, "split");
        var splitPointer = $"{pointer}/split";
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
        return new HierarchySplit(
            _fields.String(side, sidePointer, "create"),
            _fields.String(side, sidePointer, "path"),
            _fields.StringList(side, sidePointer, "unique"));
    }
}
