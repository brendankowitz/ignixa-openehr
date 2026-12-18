// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The retired handwritten write-path parser's outcomes: the vendored mapping corpus, the directed delta cases, and the
/// inputs retained tests compare against (<see cref="FhirPathOutcome.Recorded"/>). Texts, errors, steps and chunks are
/// in <see cref="FhirPathOutcome.Printable"/> form.
/// </summary>
/// <remarks>
/// Frozen evidence: the parser that produced it is gone, so the file cannot be regenerated, and
/// <c>PublishedFhirPathDifferentialTests</c> pins its content hash. It was recorded at the cutover commit named by
/// <see cref="Source.GeneratedFromCommit"/>, where <see cref="LegacySourcePath"/> and the generator
/// (<c>IGNIXA_REGENERATE_FHIRPATH_FIXTURE=1</c>) still exist. There the generator reproduces the corpus and directed
/// rows from its own inputs, but not the <see cref="TestOrigin"/> rows: their inputs were collected outside the
/// repository and handed to the same generator, so the rows are the only record of that list. Each row replays from its
/// own <see cref="Case.Input"/> and <see cref="Case.Start"/> through that commit's <c>FhirPathOutcome.Legacy</c>. To
/// record more inputs, check that commit out, pass the generator its inputs plus every existing test row and the new
/// ones, regenerate, and carry the file forward with the new hash.
/// </remarks>
internal sealed record LegacyFhirPathFixture(LegacyFhirPathFixture.Source Provenance, IReadOnlyList<LegacyFhirPathFixture.Case> Cases)
{
    public const string RelativePath = "test/Ignixa.OpenEhr.FhirConnect.Tests/Writing/Fixtures/LegacyFhirPathOutcomes.json";

    /// <summary>Where the retired parser lived; recorded as provenance only.</summary>
    public const string LegacySourcePath = "src/Core/Ignixa.OpenEhr.FhirConnect/Writing/FhirPathParser.cs";

    public const string CorpusOrigin = "corpus";

    public const string DirectedOrigin = "directed";

    /// <summary>
    /// Inputs a retained test compares against the legacy outcome, recorded so the test outlives the legacy parser: the
    /// inputs those tests looked up through the live legacy parser at <see cref="Source.GeneratedFromCommit"/>.
    /// </summary>
    public const string TestOrigin = "test";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static LegacyFhirPathFixture Load() =>
        JsonSerializer.Deserialize<LegacyFhirPathFixture>(File.ReadAllText(RepoRoot.Combine(RelativePath)), JsonOptions)
        ?? throw new InvalidDataException($"{RelativePath} is empty");

    /// <summary>SHA-256 of the fixture with line endings normalized to LF, so a checkout's autocrlf does not change it.</summary>
    public static string ContentSha256()
    {
        var content = File.ReadAllText(RepoRoot.Combine(RelativePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    /// <summary>Where the recorded outcomes came from.</summary>
    public sealed record Source(
        string Generator,
        string GeneratedFromCommit,
        string LegacySource,
        string LegacySourceCommit,
        string LegacySourceSha256,
        IReadOnlyList<string> CorpusRoots);

    /// <summary>
    /// One input, the legacy outcome recorded for it and, where the candidate diverged with a positioned refusal at
    /// recording, that offset and the steps legacy completed on <c>Text[..DivergenceOffset]</c>.
    /// </summary>
    public sealed record Case(
        string Origin,
        string Text,
        int? Start,
        string? Error,
        IReadOnlyList<string> Steps,
        IReadOnlyList<string>? Chunks,
        int? DivergenceOffset,
        IReadOnlyList<string>? LegacyPrefixSteps)
    {
        [JsonIgnore]
        public string Input => FhirPathOutcome.FromPrintable(Text);

        [JsonIgnore]
        public FhirPathOutcome Legacy => new(Start, Error, Steps, Chunks);

        /// <summary>The recorded legacy prefix, offered only at the recorded offset; any other offset is unknown.</summary>
        public IReadOnlyList<string>? RecordedLegacyPrefix(int offset) => offset == DivergenceOffset ? LegacyPrefixSteps : null;
    }
}