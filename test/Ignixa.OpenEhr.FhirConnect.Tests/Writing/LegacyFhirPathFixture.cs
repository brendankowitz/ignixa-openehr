// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The legacy write-path parser's recorded outcomes for the corpus and the directed delta cases, so the candidate can
/// still be classified once the legacy parser is gone. Texts, errors, steps and chunks are in
/// <see cref="FhirPathOutcome.Printable"/> form. Regenerate (only while the legacy parser exists) by running
/// <c>PublishedFhirPathDifferentialTests</c> with <see cref="RegenerateVariable"/>=1.
/// </summary>
internal sealed record LegacyFhirPathFixture(LegacyFhirPathFixture.Source Provenance, IReadOnlyList<LegacyFhirPathFixture.Case> Cases)
{
    public const string RegenerateVariable = "IGNIXA_REGENERATE_FHIRPATH_FIXTURE";

    public const string RelativePath = "test/Ignixa.OpenEhr.FhirConnect.Tests/Writing/Fixtures/LegacyFhirPathOutcomes.json";

    public const string LegacySourcePath = "src/Core/Ignixa.OpenEhr.FhirConnect/Writing/FhirPathParser.cs";

    public const string CorpusOrigin = "corpus";

    public const string DirectedOrigin = "directed";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static LegacyFhirPathFixture Load() =>
        JsonSerializer.Deserialize<LegacyFhirPathFixture>(File.ReadAllText(RepoRoot.Combine(RelativePath)), JsonOptions)
        ?? throw new InvalidDataException($"{RelativePath} is empty");

    /// <summary>
    /// Records the live legacy outcome of every input and writes the fixture, LF-terminated. Where the candidate
    /// diverges with a positioned refusal, it also records that offset and the steps legacy completes on the text
    /// before it, which is the evidence the classifier checks a narrowing against once the legacy parser is gone.
    /// </summary>
    public static void Regenerate(IEnumerable<(string Origin, string Text, int? Start)> inputs)
    {
        var cases = inputs.Select(input => Record(input.Origin, input.Text, input.Start)).ToList();
        var provenance = new Source(
            Generator: $"{typeof(PublishedFhirPathDifferentialTests).FullName} with {RegenerateVariable}=1",
            GeneratedFromCommit: Git("rev-parse", "HEAD"),
            LegacySource: LegacySourcePath,
            LegacySourceCommit: Git("log", "-1", "--format=%H", "--", LegacySourcePath),
            LegacySourceSha256: LegacySourceSha256(),
            CorpusRoots: FhirPathCorpus.Roots);
        File.WriteAllText(RepoRoot.Combine(RelativePath), JsonSerializer.Serialize(new LegacyFhirPathFixture(provenance, cases), JsonOptions) + "\n");
    }

    /// <summary>SHA-256 of the legacy parser source with line endings normalized to LF, so a checkout's autocrlf does not change it.</summary>
    public static string LegacySourceSha256()
    {
        var source = File.ReadAllText(RepoRoot.Combine(LegacySourcePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }

    private static Case Record(string origin, string text, int? start)
    {
        var legacy = FhirPathOutcome.Legacy(text, start);
        var candidate = FhirPathOutcome.Candidate(text, start);
        var offset = candidate.Equals(legacy) || candidate.Error is null
            ? null
            : FhirPathDivergenceClassifier.MessagePosition(candidate.Error) is { } position && position >= (start ?? 0) && position <= text.Length
                ? position
                : (int?)null;
        return new Case(
            origin,
            FhirPathOutcome.Printable(text),
            start,
            legacy.Error,
            legacy.Steps,
            legacy.Chunks,
            offset,
            offset is { } at ? FhirPathOutcome.Legacy(text[..at], start).Steps : null);
    }

    private static string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, WorkingDirectory = RepoRoot.Find() };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start) ?? throw new InvalidOperationException("git did not start");
        var output = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        return git.ExitCode == 0 && output.Length > 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed");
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
    /// regeneration, that offset and the steps legacy completed on <c>Text[..DivergenceOffset]</c>.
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
