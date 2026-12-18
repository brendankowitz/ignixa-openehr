// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// <c>vendor/ehrbase-oracle/captures/aql/seed.json</c>: what was loaded into EHRbase before the corpus ran. Ignixa is
/// seeded from this file, not from a copy of its content, so the two stores hold the same data by construction.
/// </summary>
/// <param name="Ehrs">The EHRs in load order.</param>
/// <param name="Compositions">The compositions in load order.</param>
internal sealed record OracleSeedFile(IReadOnlyList<OracleSeedFile.Ehr> Ehrs, IReadOnlyList<OracleSeedFile.Composition> Compositions)
{
    /// <summary>The HTTP status EHRbase answered a version load with when it stored it.</summary>
    public const int Stored = 204;

    /// <summary>The HTTP status EHRbase answered an EHR create with when it created it.</summary>
    public const int Created = 201;

    /// <summary>An EHR and the EHR_STATUS file it was created with.</summary>
    /// <param name="Key">The key, <c>EHR01</c> to <c>EHR10</c>.</param>
    /// <param name="Source">The EHR_STATUS file, relative to <c>vendor/</c>.</param>
    /// <param name="Status">The status EHRbase answered; only <see cref="Created"/> means the EHR exists in the oracle.</param>
    internal sealed record Ehr(string Key, string Source, int Status);

    /// <summary>One composition's versions as loaded.</summary>
    /// <param name="Key">The key, <c>EHR01/minimal_evaluation_1</c>.</param>
    /// <param name="EhrKey">The EHR it belongs to.</param>
    /// <param name="Versions">The versions in load order.</param>
    internal sealed record Composition(string Key, string EhrKey, IReadOnlyList<Version> Versions);

    /// <summary>One load of a composition.</summary>
    /// <param name="Number">The version number, 1-based.</param>
    /// <param name="Source">The composition file, relative to <c>vendor/</c>.</param>
    /// <param name="Status">The status EHRbase answered; only <see cref="Stored"/> means the version exists in the oracle.</param>
    internal sealed record Version(int Number, string Source, int Status);

    /// <summary>Reads the seed file.</summary>
    public static OracleSeedFile Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        return new OracleSeedFile(
            [.. root.GetProperty("ehrs").EnumerateArray().Select(e => new Ehr(e.GetProperty("key").GetString()!, e.GetProperty("source").GetString()!, e.GetProperty("status").GetInt32()))],
            [
                .. root.GetProperty("compositions").EnumerateArray().Select(c => new Composition(
                    c.GetProperty("key").GetString()!,
                    c.GetProperty("ehr").GetString()!,
                    [
                        .. c.GetProperty("versions").EnumerateArray().Select(v => new Version(
                            v.GetProperty("version").GetInt32(),
                            v.GetProperty("source").GetString()!,
                            v.GetProperty("status").GetInt32())),
                    ])),
            ]);
    }
}
