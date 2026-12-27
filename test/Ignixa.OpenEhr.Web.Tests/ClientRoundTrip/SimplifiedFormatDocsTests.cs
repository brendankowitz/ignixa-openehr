// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Keeps the C# snippets of the client docs' "Simplified formats" section true: each is a verbatim excerpt of the round-trip
/// tests, so a change to the client's calls that the tests follow cannot leave the docs behind.
/// </summary>
public sealed class SimplifiedFormatDocsTests
{
    private const string Heading = "## Simplified formats";

    private static readonly string[] SourceFiles =
    [
        "SimplifiedFormatRoundTripTests.cs",
        "SimplifiedFormatRefusalRoundTripTests.cs",
    ];

    [Fact]
    public void GivenTheClientDocs_WhenTheSimplifiedFormatsSnippetsAreRead_ThenEachIsAVerbatimExcerptOfTheRoundTripTests()
    {
        string[] docs = File.ReadAllLines(Path.Combine(ClientFixtures.Root, "docs", "site", "src", "content", "docs", "core-sdk", "client.md"));
        List<string[]> snippets = SimplifiedFormatsSnippets(docs);
        string[][] sources =
        [
            .. SourceFiles.Select(file => Normalise(File.ReadAllLines(
                Path.Combine(ClientFixtures.Root, "test", "Ignixa.OpenEhr.Web.Tests", "ClientRoundTrip", file)))),
        ];

        snippets.ShouldNotBeEmpty();
        int[] drifted = [.. snippets.Select((snippet, index) => (snippet, index))
            .Where(item => !sources.Any(source => ContainsRun(source, item.snippet)))
            .Select(item => item.index)];
        drifted.ShouldBeEmpty("These snippets (by zero-based index in the section) are not a contiguous excerpt of the round-trip tests.");
    }

    // The csharp blocks between the section's heading and the next level-two heading, each as its normalised lines.
    private static List<string[]> SimplifiedFormatsSnippets(string[] docs)
    {
        int start = Array.FindIndex(docs, line => line.TrimEnd() == Heading);
        start.ShouldBeGreaterThanOrEqualTo(0, "The client docs have no 'Simplified formats' section.");

        var snippets = new List<string[]>();
        List<string>? open = null;
        foreach (string line in docs.Skip(start + 1))
        {
            if (open is null && line.StartsWith("## ", StringComparison.Ordinal))
            {
                break;
            }

            if (open is null)
            {
                open = line.TrimEnd() == "```csharp" ? [] : null;
            }
            else if (line.TrimEnd() == "```")
            {
                snippets.Add(Normalise(open));
                open = null;
            }
            else
            {
                open.Add(line);
            }
        }

        open.ShouldBeNull("A csharp block of the section is not closed.");
        return snippets;
    }

    private static string[] Normalise(IEnumerable<string> lines) =>
        [.. lines.Select(line => line.Trim()).Where(line => line.Length > 0)];

    private static bool ContainsRun(string[] source, string[] run)
    {
        return run.Length > 0 && Search(source, run);

        static bool Search(string[] source, string[] run)
        {
            for (int offset = 0; offset + run.Length <= source.Length; offset++)
            {
                if (source.AsSpan(offset, run.Length).SequenceEqual(run))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
