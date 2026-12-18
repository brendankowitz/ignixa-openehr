// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// What one write-path parser made of one input, in a printable ASCII form so outcomes compare by value and survive a
/// JSON fixture (a decoded literal may hold a lone UTF-16 surrogate, which UTF-8 JSON cannot carry).
/// </summary>
/// <param name="Start">Null for the whole-path entry points; otherwise the <c>ParseChunks</c> start offset.</param>
/// <param name="Error">The refusal, or null when the input was accepted.</param>
/// <param name="Steps">
/// The completed steps: on success the parsed steps; on failure <c>ParsedPrefix</c> (whole path) or the steps
/// <c>ParseChunks</c> reports (anchored suffix).
/// </param>
/// <param name="Chunks">The anchored chunks on success; null for the whole-path entry points and on failure.</param>
internal sealed record FhirPathOutcome(int? Start, string? Error, IReadOnlyList<string> Steps, IReadOnlyList<string>? Chunks)
{
    private static readonly Lazy<Dictionary<(string Text, int? Start), FhirPathOutcome>> RecordedOutcomes = new(() =>
    {
        var outcomes = new Dictionary<(string Text, int? Start), FhirPathOutcome>();
        foreach (var @case in LegacyFhirPathFixture.Load().Cases)
        {
            outcomes.TryAdd((@case.Input, @case.Start), @case.Legacy);
        }

        return outcomes;
    });

    /// <summary>
    /// The legacy parser's outcome for <paramref name="text"/> as recorded in <see cref="LegacyFhirPathFixture"/>; an
    /// input that was never recorded is a test error, not an outcome.
    /// </summary>
    public static FhirPathOutcome Recorded(string text, int? start = null) =>
        RecordedOutcomes.Value.TryGetValue((text, start), out var outcome)
            ? outcome
            : throw new KeyNotFoundException($"no recorded legacy outcome for start={start?.ToString(CultureInfo.InvariantCulture) ?? "-"} text={Printable(text)}");

    public static FhirPathOutcome Candidate(string text, int? start = null)
    {
        if (start is { } offset)
        {
            var chunks = PublishedFhirPathParser.ParseChunks(text, offset, out var steps, out var error);
            return new(start, error, Describe(steps), chunks is null ? null : Describe(chunks));
        }

        return PublishedFhirPathParser.TryParse(text, out var parsed, out var refusal)
            ? new(null, null, Describe(parsed), null)
            : new(null, refusal, Describe(PublishedFhirPathParser.ParsedPrefix(text)), null);
    }

    /// <summary>
    /// The outcome through the production entry points: an anchored suffix starting where the mapping engine strips the
    /// anchor goes through <see cref="FhirPathSpec.Parse"/> (its refusal steps, which the spec does not carry, are the
    /// ones <c>ParseChunks</c> reports); any other start, and a whole path, is read as the writer reads it.
    /// </summary>
    public static FhirPathOutcome Production(string text, int? start = null)
    {
        if (start is not { } offset)
        {
            var (steps, refusal, _) = PublishedFhirPathParser.ParseForResolve(text, atResourceRoot: true);
            return new(null, refusal, Describe(steps), null);
        }

        if (FhirPathCorpus.ChunkStart(text) != offset)
        {
            return Candidate(text, start);
        }

        if (FhirPathSpec.Parse(text, out var error) is not { } spec)
        {
            PublishedFhirPathParser.ParseChunks(text, offset, out var steps, out _).ShouldBeNull();
            return new(start, error, Describe(steps), null);
        }

        spec.Anchor.ShouldBe(offset > 0 && Ascii.EqualsIgnoreCase(text.AsSpan(0, offset - 1), "$resource") ? FhirAnchor.Resource : FhirAnchor.FhirRoot);
        return new(start, null, Describe(spec.Steps), Describe(spec.Chunks));
    }

    public bool Equals(FhirPathOutcome? other) =>
        other is not null
        && Start == other.Start
        && Error == other.Error
        && Steps.SequenceEqual(other.Steps)
        && (Chunks is null ? other.Chunks is null : other.Chunks is not null && Chunks.SequenceEqual(other.Chunks));

    public override int GetHashCode() => HashCode.Combine(Start, Error, Steps.Count, Chunks?.Count);

    public override string ToString() =>
        $"error={Error ?? "<none>"} steps=[{string.Join(" | ", Steps)}] chunks={(Chunks is null ? "<none>" : $"[{string.Join(" | ", Chunks)}]")}";

    public static IReadOnlyList<string> Describe(IEnumerable<PathStep> steps) => [.. steps.Select(Describe)];

    public static string Describe(PathStep step) => step.Kind switch
    {
        PathStepKind.Element => Printable(step.Name),
        PathStepKind.Type => $"ofType({Printable(step.Name)})",
        PathStepKind.Where => $"where({Printable(string.Join(".", step.WherePath))}='{Printable(step.Literal!)}')",
        _ => throw new InvalidOperationException($"unknown step kind {step.Kind}"),
    };

    /// <summary>Escapes backslash, quote and every UTF-16 unit outside printable ASCII as <c>\uXXXX</c>.</summary>
    public static string Printable(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            _ = character switch
            {
                '\\' => builder.Append(@"\\"),
                '\'' => builder.Append(@"\'"),
                < ' ' or > '~' => builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}"),
                _ => builder.Append(character),
            };
        }

        return builder.ToString();
    }

    /// <summary>Reverses <see cref="Printable"/>.</summary>
    public static string FromPrintable(string printable)
    {
        var builder = new StringBuilder(printable.Length);
        for (var i = 0; i < printable.Length; i++)
        {
            if (printable[i] != '\\')
            {
                builder.Append(printable[i]);
                continue;
            }

            var escaped = printable[++i];
            if (escaped == 'u')
            {
                builder.Append((char)int.Parse(printable.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                i += 4;
            }
            else
            {
                builder.Append(escaped);
            }
        }

        return builder.ToString();
    }

    private static IReadOnlyList<string> Describe(IEnumerable<FhirPathChunk> chunks) =>
        [.. chunks.Select(chunk => $"{(chunk.Element is null ? "<anchor>" : Printable(chunk.Element))}:{Printable(chunk.Text)}")];
}
