// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>An in-memory openEHR rubric source keyed by code and language; it counts the lookups made.</summary>
internal sealed class FakeRubrics(params (string Code, string Language, string Rubric)[] rubrics) : IOpenEhrTermRubrics
{
    private readonly Dictionary<(string, string), string> _rubrics = rubrics.ToDictionary(entry => (entry.Code, entry.Language), entry => entry.Rubric);

    public int Calls { get; private set; }

    public string? Rubric(string code, string language)
    {
        Calls++;
        return _rubrics.GetValueOrDefault((code, language));
    }
}
