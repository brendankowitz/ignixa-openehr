// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Reads the vendored EHRbase oracle corpus and its seed fixtures, read-only, from the copies the test project's
/// <c>None Include</c> items place under <c>oracle/</c> in the output directory (the same convention as the other test
/// projects' <c>cnf/</c> fixtures). The layout under <c>oracle/</c> mirrors <c>vendor/</c>, so a <c>source</c> path in
/// <c>seed.json</c> resolves by appending it. A missing file throws; nothing here skips.
/// </summary>
internal static class OracleCorpus
{
    private const string AqlDirectory = "ehrbase-oracle/captures/aql";

    /// <summary>Reads a file by its path relative to <c>vendor/</c>.</summary>
    public static string ReadVendorFile(string vendorRelativePath) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "oracle", vendorRelativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Loads every capture; a refused capture is included, so the caller must account for it.</summary>
    public static IReadOnlyList<OracleCapture> LoadCaptures()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "oracle", AqlDirectory.Replace('/', Path.DirectorySeparatorChar), "results");
        return [.. Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal).Select(f => OracleCapture.Parse(File.ReadAllText(f)))];
    }

    /// <summary>Loads <c>seed.json</c>.</summary>
    public static OracleSeedFile LoadSeed() => OracleSeedFile.Parse(ReadVendorFile(AqlDirectory + "/seed.json"));
}
