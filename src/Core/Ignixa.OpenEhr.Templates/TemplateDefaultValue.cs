// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A default value from the OPT-level <c>constraints</c> section (ITS-XML <c>T_CONSTRAINT</c>): one
/// <c>default_value</c> of a <c>T_COMPLEX_OBJECT</c> child of a <c>T_ATTRIBUTE</c>. The value is kept
/// as XML because interpreting it needs the reference model, which this library does not depend on.
/// </summary>
/// <param name="DifferentialPath">
/// The <c>differential_path</c> of the object owning the attribute, verbatim. In the CNF corpus it is
/// prefixed by the root archetype id predicate, such as <c>[openEHR-EHR-COMPOSITION.encounter.v1]/content[...]</c>,
/// so it is not a <see cref="OperationalTemplate.FindByPath"/> path as written.
/// </param>
/// <param name="RmAttributeName">The RM attribute of that object whose default this is.</param>
/// <param name="RmTypeName">The RM type of the value, from the <c>default_value</c> <c>xsi:type</c>, such as <c>DV_PROPORTION</c>.</param>
/// <param name="Xml">The <c>default_value</c> element as self-contained XML, including its namespace declarations.</param>
public sealed record TemplateDefaultValue(string DifferentialPath, string RmAttributeName, string RmTypeName, string Xml);
