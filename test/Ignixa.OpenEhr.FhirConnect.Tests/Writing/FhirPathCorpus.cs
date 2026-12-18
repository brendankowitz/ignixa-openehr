// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Deterministic write-path parser inputs: every distinct YAML scalar in the vendored mapping corpus, and a seeded
/// fuzz stream of corpus mutations and fragment concatenations. Each input is a whole-path parse (<c>Start</c> null)
/// or a <c>ParseChunks</c> parse from <c>Start</c>.
/// </summary>
[SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Seeded Random makes fuzz inputs reproducible; nothing is security-sensitive.")]
internal static class FhirPathCorpus
{
    public static readonly string[] Roots = ["vendor/fhirconnect-mapping-lib", "vendor/openfhir-fixtures"];

    // Names, punctuation, literals and whole steps, including every approved narrowing and the spellings the
    // published grammar widens, so mutations land on both sides of each boundary.
    private static readonly string[] Fragments =
    [
        "a", "code", "value", "_x", "x_1", "\u00e9", "FHIR", "FHIRx", "Quantity", "and", "or", "xor", "implies", "div", "mod",
        "true", "false", "as", "is", "in", "contains", "ofType", "where", "resolve",
        ".", "..", "(", ")", "=", "!=", "==", " ", "  ", "\t", "'", "\\", "-", "$", "%", "`", "[0]", "|", "#", "/*c*/", "\n",
        "'x'", "''", "'it''s'", "'\\u00e9'", "'\\uD83D\\uDE00'", "'\\udc00'", "'\\q'", "'\\n'", "'\u00e9 \U0001F600'",
        "0", "1", "-1", "007", "1.5", "-0.25", "1.", ".5", "1e5", "1L", "2147483647", "2147483648", "-2147483648", "-2147483649",
        "79228162514264337593543950335", "79228162514264337593543950336", "100000000000000000000000000000.5", "\u0663",
        "where(b='x')", "where(b.c=1)", "where(b=-2.5)", "where(b=2147483648)", "where(b=-2147483648)", "where(b=100000000000000000000000000000.5)",
        "where(and='x')", "where(b='\\uD800')", "where(b='\\uD83D\\uDE00')", "where(b='x' and c='y')", "ofType(X)", "ofType(FHIR.X)", "ofType(as)",
        "ofType(FHIR.true)", "ofType(X.Y)", "ofType(`X`)", "as(Y)", "as(in)", "`b`", "$resource", "$fhirRoot", "$this", "%resource",
    ];

    /// <summary>Every distinct YAML scalar under <see cref="Roots"/>, in ordinal order.</summary>
    public static IReadOnlyList<string> Scalars()
    {
        var scalars = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Roots
                     .SelectMany(root => Directory.EnumerateFiles(RepoRoot.Combine(root), "*.*", SearchOption.AllDirectories))
                     .Where(file => file.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
                     .Order(StringComparer.Ordinal))
        {
            var stream = new YamlStream();
            using (var reader = File.OpenText(file))
            {
                stream.Load(reader);
            }

            foreach (var document in stream.Documents)
            {
                Collect(document.RootNode, scalars);
            }
        }

        return [.. scalars];
    }

    /// <summary>The whole-path parse of every scalar, and the <c>ParseChunks</c> parse the mapping engine would make of it.</summary>
    public static IEnumerable<(string Text, int? Start)> Inputs(IEnumerable<string> scalars)
    {
        foreach (var scalar in scalars)
        {
            yield return (scalar, null);
            if (ChunkStart(scalar) is { } start)
            {
                yield return (scalar, start);
            }
        }
    }

    /// <summary>A reproducible stream: the same seed and seeds always yield the same inputs.</summary>
    public static IEnumerable<(string Text, int? Start)> Fuzz(int seed, int count, IReadOnlyList<string> seeds)
    {
        var random = new Random(seed);
        for (var i = 0; i < count; i++)
        {
            var text = random.Next(3) == 0 ? Concatenate(random) : Mutate(random, seeds[random.Next(seeds.Count)]);
            int? start = random.Next(4) switch
            {
                0 => random.Next(text.Length + 1),
                1 => ChunkStart(text) ?? 0,
                _ => null,
            };
            yield return (text, start);
        }
    }

    /// <summary>Mirrors the anchor stripping <c>FhirPathSpec.Parse</c> does before it calls <c>ParseChunks</c>; null when it would not.</summary>
    public static int? ChunkStart(string text)
    {
        var start = 0;
        if (text.StartsWith('$'))
        {
            var dot = text.IndexOf('.', StringComparison.Ordinal);
            var variable = text[..(dot < 0 ? text.Length : dot)];
            if (dot < 0 || !(variable.Equals("$resource", StringComparison.OrdinalIgnoreCase) || variable.Equals("$fhirRoot", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            start = dot + 1;
        }

        return start == text.Length ? null : start;
    }

    private static string Concatenate(Random random)
    {
        var builder = new StringBuilder();
        for (var parts = random.Next(1, 7); parts > 0; parts--)
        {
            if (builder.Length > 0 && random.Next(5) < 3)
            {
                builder.Append('.');
            }

            builder.Append(Fragments[random.Next(Fragments.Length)]);
        }

        return builder.ToString();
    }

    private static string Mutate(Random random, string seed)
    {
        var builder = new StringBuilder(seed);
        for (var edits = random.Next(1, 4); edits > 0; edits--)
        {
            var at = random.Next(builder.Length + 1);
            switch (random.Next(3))
            {
                case 0:
                    builder.Insert(at, Fragments[random.Next(Fragments.Length)]);
                    break;
                case 1 when at < builder.Length:
                    builder.Remove(at, Math.Min(random.Next(1, 4), builder.Length - at));
                    break;
                default:
                    var length = Math.Min(random.Next(1, 3), builder.Length - at);
                    builder.Remove(at, length).Insert(at, Fragments[random.Next(Fragments.Length)]);
                    break;
            }
        }

        return builder.ToString();
    }

    private static void Collect(YamlNode node, ISet<string> scalars)
    {
        switch (node)
        {
            case YamlScalarNode { Value: { } value }:
                scalars.Add(value);
                break;
            case YamlSequenceNode sequence:
                foreach (var child in sequence.Children)
                {
                    Collect(child, scalars);
                }

                break;
            case YamlMappingNode mapping:
                foreach (var (key, value) in mapping.Children)
                {
                    Collect(key, scalars);
                    Collect(value, scalars);
                }

                break;
        }
    }
}
