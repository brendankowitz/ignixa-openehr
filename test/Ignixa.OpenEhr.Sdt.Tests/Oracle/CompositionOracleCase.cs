// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One EHRbase 2.39.0 composition readback triple (canonical JSON, FLAT, STRUCTURED) and the OPT that held its template
/// id: stack A's primary OPT for the template id, stack C's sole variant OPT (<c>template_opt</c>).
/// </summary>
/// <param name="Stack"><c>A</c> or <c>C</c>.</param>
/// <param name="Case">The capture's case id, such as <c>minimal_observation_1.composition.json-c4d53373</c>.</param>
/// <param name="Source">The CNF fixture the case was created from, as recorded in the summary.</param>
/// <param name="TemplateId">The template id the summary records.</param>
/// <param name="OptFile">The OPT under the test output directory, such as <c>cnf/valid_templates/minimal/minimal_observation.opt</c>.</param>
/// <param name="Sha256">The SHA-256 of the OPT bytes the upload log recorded.</param>
/// <param name="Directory">The case directory under the test output directory.</param>
internal sealed record CompositionOracleCase(string Stack, string Case, string Source, string TemplateId, string OptFile, string Sha256, string Directory)
{
    public string CanonicalFile => Directory + "/canonical.json";

    public string File(CompositionOracleFormat format) => Directory + (format == CompositionOracleFormat.Flat ? "/flat.json" : "/structured.json");

    public override string ToString() => $"{Stack} {Case}";
}
