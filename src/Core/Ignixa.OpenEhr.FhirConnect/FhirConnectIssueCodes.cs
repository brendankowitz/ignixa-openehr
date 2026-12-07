// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Values of <see cref="FhirConnectIssue.Code"/>.</summary>
public static class FhirConnectIssueCodes
{
    /// <summary>The file is not well-formed YAML.</summary>
    public const string YamlSyntax = "yaml-syntax";

    /// <summary>A file or directory exceeds a <see cref="FhirConnectLoadOptions"/> limit (bytes, depth, nodes or file count).</summary>
    public const string YamlLimit = "yaml-limit";

    /// <summary>The file uses a YAML construct that is never accepted (anchors, aliases, custom tags, several documents, duplicate or non-string keys) or is empty.</summary>
    public const string YamlUnsupported = "yaml-unsupported";

    /// <summary>The document violates the pinned FHIR Connect JSON Schema.</summary>
    public const string Schema = "schema";

    /// <summary>A value is present but not acceptable (unknown enum term, wrong type, non-finite number, conflicting values).</summary>
    public const string InvalidValue = "invalid-value";

    /// <summary>A key is not allowed at its position.</summary>
    public const string UnknownKey = "unknown-key";

    /// <summary>A required key is absent.</summary>
    public const string MissingKey = "missing-key";

    /// <summary>A FHIR Connect construct that this version does not execute; see <see cref="FhirConnectFeatures"/>.</summary>
    public const string UnsupportedFeature = "unsupported-feature";

    /// <summary>A tolerated irregularity was rewritten before validation (a <c>mappings:</c> key with no items is read as an empty list).</summary>
    public const string Normalized = "normalized";

    /// <summary>An extension cannot be applied: a malformed extension mapping, or an <c>appendTo</c>/<c>overwrite</c> target that is missing or ambiguous.</summary>
    public const string ExtensionMerge = "extension-merge";

    /// <summary>Two accepted files declare the same <c>metadata.name</c> (models and extensions share one namespace, contexts another); neither is usable.</summary>
    public const string DuplicateName = "duplicate-name";

    /// <summary>A context names a model, extension or context that no file declares.</summary>
    public const string UnresolvedReference = "unresolved-reference";

    /// <summary>A context breaks a context or sub-context rule (start, extends, slots, scope, cycles).</summary>
    public const string ContextRule = "context-rule";

    /// <summary>A context depends on a file that was rejected or whose name is duplicated, or on a sub-context that is not usable.</summary>
    public const string DependencyRejected = "dependency-rejected";

    /// <summary>A path below a loaded directory is a link (symbolic link, junction or other reparse point) or leads outside the directory; it is not followed.</summary>
    public const string UnsupportedPath = "unsupported-path";

    /// <summary>A file of a loaded directory could not be opened or read (removed, locked or inaccessible after listing).</summary>
    public const string FileUnreadable = "file-unreadable";

    /// <summary>A template id is mapped by more than one root context, so none is chosen.</summary>
    public const string AmbiguousTemplate = "ambiguous-template";

    /// <summary>A FHIR path to write is malformed or uses a construct the writer does not support (functions other than <c>ofType</c>, <c>as</c> and <c>where</c>, indexers, operators, variables).</summary>
    public const string FhirPath = "fhir-path";

    /// <summary>A write does not fit the FHIR R4 schema: an unknown resource type or element, an incompatible type, a choice element without a type, or a value of the wrong shape.</summary>
    public const string FhirSchema = "fhir-schema";

    /// <summary>A write would replace or contradict content already written: a populated singleton, a different primitive value, or a conflicting key of a merged value.</summary>
    public const string FhirConflict = "fhir-conflict";
}
