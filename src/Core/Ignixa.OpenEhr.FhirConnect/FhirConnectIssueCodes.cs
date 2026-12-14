// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Values of <see cref="FhirConnectIssue.Code"/>.</summary>
/// <remarks>
/// A code says what went wrong, not whose it is: several FHIR → openEHR codes are reported both for the mappings or
/// template and for the source (an <see cref="UnsupportedConstruct"/> is a target the template never declares, or a party
/// reference to a resource of another type). Tell configuration diagnostics from lost source data by
/// <see cref="FhirConnectIssue.Category"/> (F130); the feature matrix lists which codes take which category.
/// </remarks>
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

    /// <summary>A context names a missing dependency, or a local FHIR Reference has no unambiguous emitted target.</summary>
    public const string UnresolvedReference = "unresolved-reference";

    /// <summary>A context breaks a context or sub-context rule (start, extends, slots, scope, cycles).</summary>
    public const string ContextRule = "context-rule";

    /// <summary>A context depends on a file that was rejected or whose name is duplicated, or on a sub-context that is not usable.</summary>
    public const string DependencyRejected = "dependency-rejected";

    /// <summary>A path below a loaded directory is a link (symbolic link, junction or other reparse point) or leads outside the directory; it is not followed.</summary>
    public const string UnsupportedPath = "unsupported-path";

    /// <summary>A file of a loaded directory could not be opened or read (removed, locked or inaccessible after listing).</summary>
    public const string FileUnreadable = "file-unreadable";

    /// <summary>
    /// A template id is mapped by more than one root context, or (FHIR → openEHR) the engine was given more than one
    /// operational template with it, so none is chosen.
    /// </summary>
    public const string AmbiguousTemplate = "ambiguous-template";

    /// <summary>A FHIR path to write, or a FHIRPath read of the FHIR → openEHR direction, is malformed or uses a construct the writer or the read dialect does not support (functions other than those supported, indexers, operators, variables).</summary>
    public const string FhirPath = "fhir-path";

    /// <summary>A write does not fit the FHIR R4 schema: an unknown resource type or element, an incompatible type, a choice element without a type, or a value of the wrong shape.</summary>
    public const string FhirSchema = "fhir-schema";

    /// <summary>A FHIR write was refused because its path or value exceeds the published Bundle's JSON nesting limit.</summary>
    public const string FhirDepthLimit = "fhir-depth-limit";

    /// <summary>An Extension assembled field by field has no body, or both a value and child extensions (R4 ext-1); it is omitted at build.</summary>
    public const string IncompleteExtension = "incomplete-extension";

    /// <summary>A write would replace or contradict content already written: a populated singleton, a different primitive value, or a conflicting key of a merged value.</summary>
    public const string FhirConflict = "fhir-conflict";

    /// <summary>
    /// A security label could not be written or preserved, or a Bundle's identity claims could not be checked in full.
    /// The resource (or the whole Bundle) cannot be emitted; fidelity is Unmapped. FHIR → openEHR: a source resource (or
    /// one it contains, or one it is part of) carries a security label that <see cref="ToOpenEhrSettings.CarriedSecurityLabels"/>
    /// does not list (by default, any label), so none of its content is converted.
    /// </summary>
    public const string ResourceWithheld = "resource-withheld";

    /// <summary>
    /// Fatal: no root context maps the template id given to the engine; FHIR → openEHR also when the engine was given no
    /// operational template with that id.
    /// </summary>
    public const string TemplateNotFound = "template-not-found";

    /// <summary>
    /// Fatal: openEHR → FHIR conversion options request a FHIR version other than R4, or a FHIR → openEHR source is not
    /// tagged R4 (an untagged source included).
    /// </summary>
    public const string UnsupportedFhirVersion = "unsupported-fhir-version";

    /// <summary>
    /// An openEHR path of a mapping or condition cannot be evaluated: it does not parse, uses an unknown variable, or names
    /// an RM attribute that none of the nodes it reached has (a path that only finds no data is not an issue).
    /// </summary>
    public const string UnresolvedPath = "unresolved-path";

    /// <summary>A mapping construct or a combination of source and target that the v0.1 engine does not execute; nothing is written for it.</summary>
    public const string UnsupportedConstruct = "unsupported-construct";

    /// <summary>
    /// FHIR → openEHR: a staged openEHR write does not fit the operational template or the RM, so it is omitted before
    /// construction: a value type or populated member the target does not admit, an occurrence beyond its allowed count,
    /// or a mandatory member its occurrence never received. Fatal when the composition built from the accepted writes is
    /// rejected by the builder or by template validation: no composition is returned then.
    /// </summary>
    public const string TemplateConstraint = "template-constraint";

    /// <summary>
    /// FHIR → openEHR: a mapping selects a template constraint the engine cannot validate a write against, so the write is
    /// refused at its mapping path: a predicated <c>/context[…]</c> target while the template declares several
    /// <c>EVENT_CONTEXT</c> alternatives (F114). Always <see cref="FhirConnectIssueCategory.Configuration"/>. Template
    /// validation's own <c>unsupported-constraint</c> finding at the final gate is reported as
    /// <see cref="TemplateConstraint"/> instead.
    /// </summary>
    public const string UnsupportedConstraint = "unsupported-constraint";

    /// <summary>
    /// FHIR → openEHR: a write would replace an openEHR value already staged at a singleton, or a construction-context
    /// field already mapped, with a different value. The first value is kept and the later one is not mapped; identical
    /// writes are merged without an issue.
    /// </summary>
    public const string OpenEhrConflict = "openehr-conflict";

    /// <summary>
    /// FHIR → openEHR: a value converted from FHIR carried an optional RM member that the selected template constraint
    /// does not declare and the composition builder would refuse (for example a <c>DV_QUANTITY</c>'s
    /// <c>units_system</c> or <c>units_display_name</c>, a <c>DV_TEXT</c>'s <c>formatting</c>, a
    /// <c>DV_CODED_TEXT</c>'s <c>mappings</c>). The member is dropped before staging and the rest of the value is kept:
    /// one issue per dropped member, at its openEHR path, only when the value is in the returned composition; fidelity
    /// Lossy (DECISION p11-value-projection). A member whose loss would change what the value asserts (a comparator, a
    /// normal range, an accuracy, an interval bound, multimedia content, a text's language) is never dropped: the value
    /// is refused with <see cref="TemplateConstraint"/> at that member instead.
    /// </summary>
    public const string UndeclaredMember = "undeclared-member";

    /// <summary>
    /// The data-type converter (C-DT@1) could not carry a value, or carried it with losses;
    /// <see cref="FhirConnectIssue.DataTypeIssue"/> holds the converter's issue.
    /// </summary>
    public const string DataType = "data-type";

    /// <summary>No FHIR type can be chosen for a value at a choice element (no explicit cast or type hint, and no preferred type the choice allows).</summary>
    public const string AmbiguousType = "ambiguous-type";

    /// <summary>An ELEMENT has a null flavour instead of a value, and its target has no place for a data-absent reason.</summary>
    public const string NullFlavour = "null-flavour";

    /// <summary>A mapping was skipped for one occurrence: its slot does not hold the slotted model's archetype, or openFHIR's fhirCondition type guard excludes the target; or no mapped party could be converted for a construction-context party field, so the caller's value (or none) is used.</summary>
    public const string MappingSkipped = "mapping-skipped";

    /// <summary>
    /// The FHIR source of a FHIR → openEHR conversion exceeds a per-call reading limit (size, nesting, nodes, resources,
    /// contained resources or the number of issues listed). The part of the source past the limit is not read; fidelity is Unmapped.
    /// </summary>
    public const string InputLimit = "input-limit";

    /// <summary>
    /// A FHIR → openEHR read exceeds a per-call limit on following references (attempts or active hops), on its FHIRPath
    /// work, or on the matches of one read. That read is not made, and once a per-call budget is spent no further read
    /// that needs it is; fidelity is Unmapped.
    /// </summary>
    public const string MappingLimit = "mapping-limit";

    /// <summary>
    /// FHIR → openEHR coverage: admitted source content that no mapping converted, read as evidence or followed (an
    /// unmapped element, or a whole unused resource or entry, reported at the highest wholly unused node). The
    /// conversion is Lossy; the number listed is capped, and one summary counts the rest.
    /// </summary>
    public const string UnmappedSource = "unmapped-source";
}
