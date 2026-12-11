// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>The vendored CNF canonical JSON compositions, as copied to the test output.</summary>
internal static class Compositions
{
    /// <summary>A COMPOSITION that conforms to <c>minimal_evaluation.en.v1</c> (<see cref="OpenEhrRequests.Evaluation"/>).</summary>
    public static string Evaluation => Text("minimal_evaluation_1");

    /// <summary>Another COMPOSITION that conforms to <c>minimal_evaluation.en.v1</c>.</summary>
    public static string EvaluationRevised => Text("minimal_evaluation_2");

    /// <summary>The text of <c>query/data_load/compositions/{name}.composition.json</c>.</summary>
    public static string Text(string name) =>
        Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf", "compositions", name + ".composition.json")));
}
