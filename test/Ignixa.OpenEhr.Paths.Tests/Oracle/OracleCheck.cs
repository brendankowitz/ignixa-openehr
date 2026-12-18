// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Compares a parser with <see cref="LegacyPathStructures"/>. Each method returns every mismatch (not the first), so
/// a failing parity test reports the whole deviation.
/// </summary>
internal static class OracleCheck
{
    public static string TemplateDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "cnf", "valid_templates");

    public static List<string> NamedMismatches(Func<string, ArchetypePathParseResult> parse) =>
    [
        .. PathVectors.Named
            .Select(vector => (vector.Name, Expected: LegacyPathStructures.Named[vector.Name], Actual: Compact(vector.Text, parse)))
            .Where(row => row.Expected != row.Actual)
            .Select(row => $"{row.Name}:\n  expected {row.Expected}\n  actual   {row.Actual}"),
    ];

    public static List<string> CallerMismatches(Func<string, ArchetypePathParseResult> parse) =>
    [
        .. PathVectors.Callers
            .Where(text => LegacyPathStructures.Callers[text] != ArchetypePathStructure.Fingerprint(Dump(text, parse)))
            .Select(text => $"{ArchetypePathStructure.Quote(text)}:\n{Dump(text, parse)}"),
    ];

    public static List<string> TemplateMismatches(Func<string, ArchetypePathParseResult> parse) =>
    [
        .. TemplatePathCorpus.Load(TemplateDirectory)
            .Where(entry => LegacyPathStructures.Templates[entry.Template]
                != ArchetypePathStructure.CorpusDigest(entry.Paths.Select(path => Dump(path, parse))))
            .Select(entry => entry.Template),
    ];

    /// <summary>A successful parse's <see cref="ArchetypePath.Text"/> is the input instance itself, not a copy.</summary>
    public static List<string> TextIdentityMismatches(IEnumerable<string> texts, Func<string, ArchetypePathParseResult> parse) =>
    [
        .. texts
            .Where(text => parse(text).Path is { } path && !ReferenceEquals(path.Text, text))
            .Select(ArchetypePathStructure.Quote),
    ];

    public static string Dump(string text, Func<string, ArchetypePathParseResult> parse) =>
        ArchetypePathStructure.Canonical(text, parse(text));

    private static string Compact(string text, Func<string, ArchetypePathParseResult> parse) =>
        ArchetypePathStructure.Compact(Dump(text, parse));
}
