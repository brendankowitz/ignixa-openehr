// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// One composition EHRbase 2.39.0 accepted on create, with its three readbacks (canonical JSON, FLAT, STRUCTURED) and the
/// OPT that held its template id there: stack A's primary upload of the template id, stack C's sole variant OPT.
/// </summary>
/// <param name="Stack"><c>A</c> or <c>C</c>.</param>
/// <param name="Case">The capture's case id, such as <c>minimal_observation_1.composition.json-c4d53373</c>.</param>
/// <param name="TemplateId">The template id the summary and the upload log record.</param>
/// <param name="Template">The CNF OPT, relative to <c>cnf/templates</c> (a <see cref="CnfFixtures"/> name).</param>
/// <param name="Directory">The case directory, relative to the test output directory.</param>
public sealed record OracleCompositionCase(string Stack, string Case, string TemplateId, string Template, string Directory)
{
    public string CanonicalJson => Read("canonical.json");

    public string FlatJson => Read("flat.json");

    public string StructuredJson => Read("structured.json");

    public override string ToString() => $"{Stack} {Case}";

    private string Read(string file) => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. Directory.Split('/'), file]));
}
