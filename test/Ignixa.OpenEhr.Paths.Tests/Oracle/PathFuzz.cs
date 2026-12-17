// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Reproducible differential inputs for comparing two path parsers. Each category draws from its own
/// <see cref="Random"/> seeded from <see cref="Seed"/>, and the seeded <see cref="Random"/> sequence is stable across
/// .NET versions, so every run (and every machine) sees the same inputs.
/// </summary>
[SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Seeded Random makes fuzz inputs reproducible; nothing is security-sensitive.")]
internal static class PathFuzz
{
    public const int Seed = 1_717_2025;

    // Mostly grammar characters, plus whitespace that char.IsWhiteSpace accepts (\u00A0, \u2028, \u0085, \u3000) and
    // rejects (\u200B, \uFEFF), and lone and paired surrogates.
    private static readonly string[] Pieces =
    [
        "/", "//", "[", "]", ",", "'", "\"", "\\", "\\'", "\\\"", "\\\\", "\\n", "=", "==", "!=", "<", ">=", ".", "..",
        "...", " ", "\t", "\n", "\r\n", "\u00A0", "\u2028", "\u0085", "\u3000", "\u200B", "\uFEFF", "_", "-", ":",
        "%", "$", "$p", "a", "Z", "0", "1", "9", "007", "0x1", "and", "AND", "or", "OR", "not", "name/value",
        "name/value=", "Name/Value", "at0001", "at0001.1", "id5", "at", "openEHR-EHR-OBSERVATION.bp.v2",
        "org.openehr::openEHR-EHR-SECTION.vs.v1", "data", "events", "items", "value", "\uD83D", "\uDE00",
        "\uD83D\uDE00", "\u00E9", "\u0000", "2147483647", "2147483648",
    ];

    private static readonly string[] Attributes = ["data", "events", "items", "value", "content", "origin", "time", "_x", "a1", "B_2"];

    private static readonly string[] NodeIds =
    [
        "at0001", "at0004", "at0001.1", "at0000.1.2", "id5", "id1.3", "openEHR-EHR-OBSERVATION.blood_pressure.v2",
        "openEHR-EHR-SECTION.vital_signs.v1", "org.openehr::openEHR-EHR-CLUSTER.device.v1", "AT0001", "at", "id",
    ];

    private static readonly string[] WellFormedNodeIds = [.. NodeIds.Where(id => id is not ("AT0001" or "at" or "id"))];

    private static readonly string[] NameParts =
    [
        "Systolic", "a b", "", "x", "]", "[", "/", ",", " and ", "=", "\\'", "\\\"", "\\\\", "'", "\"", "\u00E9",
        "\uD83D\uDE00", "\t", "name/value='x'", "at0001",
    ];

    private static readonly string[] Spaces = ["", "", "", "", " ", "  ", "\t", "\n", "\u00A0", "\u3000"];

    private static readonly int[] BoundaryLengths =
        [ArchetypePath.MaxLength - 2, ArchetypePath.MaxLength - 1, ArchetypePath.MaxLength, ArchetypePath.MaxLength + 1, ArchetypePath.MaxLength + 2];

    /// <summary>
    /// The seeded corpus, by category: <c>valid</c> (grammar-shaped, including deliberate predicate conflicts),
    /// <c>mutated</c> (vectors, caller shapes and generated paths with up to three edits), <c>arbitrary</c>
    /// (random UTF-16, lone surrogates included) and <c>boundary</c> (lengths around <see cref="ArchetypePath.MaxLength"/>).
    /// </summary>
    public static IEnumerable<(string Category, string Text)> Inputs(int valid, int mutated, int arbitrary, int boundary)
    {
        var random = new Random(Seed);
        for (var i = 0; i < valid; i++)
        {
            yield return ("valid", GeneratePath(random));
        }

        var bases = PathVectors.Named.Select(vector => vector.Text).Where(text => text.Length <= 600).Concat(PathVectors.Callers).ToArray();
        random = new Random(Seed + 1);
        for (var i = 0; i < mutated; i++)
        {
            var text = random.Next(3) == 0 ? GeneratePath(random) : bases[random.Next(bases.Length)];
            yield return ("mutated", Mutate(random, text, random.Next(1, 4)));
        }

        random = new Random(Seed + 2);
        for (var i = 0; i < arbitrary; i++)
        {
            yield return ("arbitrary", Arbitrary(random));
        }

        random = new Random(Seed + 3);
        for (var i = 0; i < boundary; i++)
        {
            var text = Boundary(random, BoundaryLengths[random.Next(BoundaryLengths.Length)]);
            yield return ("boundary", random.Next(2) == 0 ? text : Mutate(random, text, 1));
        }
    }

    private static string GeneratePath(Random random)
    {
        var builder = new StringBuilder();
        if (random.Next(2) == 0)
        {
            builder.Append('/');
        }

        var segments = random.Next(1, 7);
        var wellFormed = random.Next(3) != 0;
        for (var s = 0; s < segments; s++)
        {
            if (s > 0)
            {
                builder.Append('/');
            }

            if (random.Next(8) == 0)
            {
                builder.Append("..");
                continue;
            }

            builder.Append(Pick(random, Attributes));
            if (wellFormed)
            {
                AppendWellFormedGroups(random, builder);
                continue;
            }

            var groups = random.Next(4);
            for (var g = 0; g < groups; g++)
            {
                builder.Append('[').Append(Pick(random, Spaces));
                AppendGroupBody(random, builder);
                builder.Append(Pick(random, Spaces)).Append(']');
            }
        }

        return builder.ToString();
    }

    // At most one node id and one name per segment, with any position in a final group of its own: the shapes
    // legacy accepts, so success spans and values are compared often rather than only by accident.
    private static void AppendWellFormedGroups(Random random, StringBuilder builder)
    {
        var shape = random.Next(6);
        if (shape > 0)
        {
            builder.Append('[').Append(Pick(random, Spaces));
            var nodeId = WellFormedNodeIds[random.Next(WellFormedNodeIds.Length)];
            switch (shape)
            {
                case 1:
                    builder.Append(nodeId);
                    break;
                case 2:
                    builder.Append(nodeId).Append(Pick(random, Spaces)).Append(',').Append(Pick(random, Spaces));
                    AppendQuoted(random, builder);
                    break;
                case 3:
                    builder.Append(nodeId).Append(' ').Append(Pick(random, ["and", "AND", "And"])).Append(' ').Append("name/value")
                        .Append(Pick(random, Spaces)).Append('=').Append(Pick(random, Spaces));
                    AppendQuoted(random, builder);
                    break;
                case 4:
                    builder.Append("name/value").Append(Pick(random, Spaces)).Append('=').Append(Pick(random, Spaces));
                    AppendQuoted(random, builder);
                    break;
                default:
                    builder.Append(random.Next(1, 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }

            builder.Append(Pick(random, Spaces)).Append(']');
        }

        if (shape is > 0 and < 5 && random.Next(4) == 0)
        {
            builder.Append('[').Append(random.Next(1, 10).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(']');
        }
    }

    private static void AppendGroupBody(Random random, StringBuilder builder)
    {
        if (random.Next(4) == 0)
        {
            builder.Append(random.Next(12) switch
            {
                0 => "0",
                1 => "2147483647",
                2 => "2147483648",
                3 => "01",
                _ => random.Next(1, 5).ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            return;
        }

        var terms = random.Next(1, 4);
        for (var t = 0; t < terms; t++)
        {
            if (t > 0)
            {
                builder.Append(random.Next(1, 3) == 1 ? ' ' : '\t').Append(Pick(random, ["and", "AND", "And", "aNd"])).Append(' ');
            }

            if (random.Next(2) == 0)
            {
                builder.Append(Pick(random, NodeIds));
                if (random.Next(3) == 0)
                {
                    builder.Append(Pick(random, Spaces)).Append(',').Append(Pick(random, Spaces));
                    AppendQuoted(random, builder);
                }
            }
            else
            {
                builder.Append("name/value").Append(Pick(random, Spaces)).Append('=').Append(Pick(random, Spaces));
                AppendQuoted(random, builder);
            }
        }
    }

    // Generated content is escaped for its quote, so the literal is well formed.
    private static void AppendQuoted(Random random, StringBuilder builder)
    {
        var quote = random.Next(2) == 0 ? '\'' : '"';
        builder.Append(quote);
        var parts = random.Next(3);
        for (var p = 0; p < parts; p++)
        {
            var part = Pick(random, NameParts);
            builder.Append(part == quote.ToString() ? "\\" + part : part);
        }

        builder.Append(quote);
    }

    private static string Mutate(Random random, string text, int edits)
    {
        var builder = new StringBuilder(text);
        for (var e = 0; e < edits; e++)
        {
            var at = random.Next(builder.Length + 1);
            switch (random.Next(5))
            {
                case 0:
                    builder.Insert(at, Pick(random, Pieces));
                    break;
                case 1 when at < builder.Length:
                    builder.Remove(at, Math.Min(random.Next(1, 4), builder.Length - at));
                    break;
                case 2 when at < builder.Length:
                    var piece = Pick(random, Pieces);
                    builder.Remove(at, 1).Insert(at, piece[0]);
                    break;
                case 3:
                    builder.Length = at;
                    break;
                default:
                    var from = random.Next(builder.Length + 1);
                    var length = Math.Min(random.Next(1, 12), builder.Length - from);
                    builder.Insert(at, builder.ToString(from, length));
                    break;
            }
        }

        return builder.ToString();
    }

    private static string Arbitrary(Random random)
    {
        var builder = new StringBuilder();
        var length = random.Next(0, 48);
        var anyCodeUnit = random.Next(2) == 0;
        while (builder.Length < length)
        {
            if (anyCodeUnit)
            {
                builder.Append((char)random.Next(0, 0x10000));
            }
            else
            {
                builder.Append(Pick(random, Pieces));
            }
        }

        return builder.ToString();
    }

    // A path padded to exactly 'length' code units by one of several flat shapes; a cut may leave a malformed tail.
    private static string Boundary(Random random, int length)
    {
        string Fill(string prefix, char fill, string suffix) =>
            prefix + new string(fill, Math.Max(0, length - prefix.Length - suffix.Length)) + suffix;

        var text = random.Next(7) switch
        {
            0 => Repeat("/ab", length),
            1 => Fill("/data[", 'x', "]"),
            2 => Fill("/data[at0001,'", 'q', "']"),
            3 => Fill("/data[at0001", ' ', "]"),
            4 => "/data" + Repeat("[1]", length - 5),
            5 => Fill("/", 'a', string.Empty),
            _ => Repeat("/..", length),
        };
        return text.Length > length ? text[..length] : text;
    }

    private static string Repeat(string unit, int length)
    {
        var builder = new StringBuilder(length + unit.Length);
        while (builder.Length < length)
        {
            builder.Append(unit);
        }

        return builder.ToString(0, Math.Max(0, length));
    }

    private static string Pick(Random random, string[] items) => items[random.Next(items.Length)];
}
