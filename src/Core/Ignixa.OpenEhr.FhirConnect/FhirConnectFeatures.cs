// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// Ids of the FHIR Connect constructs that v0.1 rejects at load time (<see cref="FhirConnectIssue.FeatureId"/>).
/// A file using any of them is rejected as a whole; every occurrence is reported.
/// </summary>
public static class FhirConnectFeatures
{
    /// <summary>The only grammar this version reads.</summary>
    public const string SupportedGrammar = "FHIRConnect/v1.0.0";

    /// <summary>Linked mappings: a <c>link</c> key on a mapping or manual mapping.</summary>
    public const string Link = "link";

    /// <summary>Programmed mappings: a <c>mappingCode</c> key on a mapping.</summary>
    public const string MappingCode = "mappingCode";

    /// <summary>ConceptMap translation: a <c>conceptmap</c> key on a mapping or in the <c>spec</c> header.</summary>
    public const string ConceptMap = "conceptmap";

    /// <summary>Operational mappings: the context <c>operational</c> key or a <c>$context</c> variable.</summary>
    public const string Operational = "operational";

    /// <summary>The DOSAGE mapping type (mapping <c>type</c> or <c>with.type</c>).</summary>
    public const string TypeDosage = "type-dosage";

    /// <summary>
    /// A <c>with.value</c> constant on a mapping that also has a <c>reference</c>, <c>slotArchetype</c>,
    /// <c>slotContext</c> or <c>manual</c>: the engine would discard the constant, so the combination is rejected.
    /// </summary>
    public const string WithValueCombination = "with-value-combination";

    /// <summary>Any <c>grammar</c> other than <see cref="SupportedGrammar"/>.</summary>
    public const string Grammar = "grammar";
}
