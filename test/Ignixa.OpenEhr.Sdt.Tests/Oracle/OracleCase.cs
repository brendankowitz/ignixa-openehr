// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One EHRbase web template capture and the web template this generator produces from the same CNF OPT (default
/// options, so no openEHR rubric port).
/// </summary>
/// <param name="Name">The capture's path under <c>web-templates/</c>, such as <c>minimal/minimal_action.opt.webtemplate.json</c>.</param>
/// <param name="OptFile">The OPT under the test output directory, such as <c>cnf/valid_templates/minimal/minimal_action.opt</c>.</param>
/// <param name="Template">The parsed OPT.</param>
/// <param name="OptText">The OPT as text, for conditions on how it is written.</param>
/// <param name="Ours">This generator's web template JSON.</param>
/// <param name="Oracle">The EHRbase web template JSON.</param>
internal sealed record OracleCase(string Name, string OptFile, OperationalTemplate Template, string OptText, JsonObject Ours, JsonObject Oracle)
{
    public string TemplateId => Ours["templateId"]!.GetValue<string>();

    public string DefaultLanguage => Ours["defaultLanguage"]!.GetValue<string>();

    public override string ToString() => Name;
}
