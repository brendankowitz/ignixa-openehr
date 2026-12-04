// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The language-tagged term definitions of one archetype (OPT <c>ontology</c> or
/// <c>component_ontologies</c>, type <c>FLAT_ARCHETYPE_ONTOLOGY</c>). Only term definitions are kept;
/// constraint definitions and bindings in the ontology are not modelled.
/// </summary>
/// <param name="ArchetypeId">The archetype the ontology belongs to.</param>
/// <param name="TermDefinitions">Terms by language code, then by at-code (both ordinal).</param>
public sealed record ArchetypeOntology(
    string ArchetypeId,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, ArchetypeTerm>> TermDefinitions);
