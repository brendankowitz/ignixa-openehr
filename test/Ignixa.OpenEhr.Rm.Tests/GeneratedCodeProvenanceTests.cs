// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm.Generator;

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Generated files carry only the repository's MIT header, so they must not reproduce the upstream
/// (Apache-2.0) BMM documentation prose; they keep facts only (names, types, multiplicities).
/// </summary>
public class GeneratedCodeProvenanceTests
{
    private const int QuotedPrefixLength = 50;

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Generated =
        new(() => RmCodeGenerator.Generate(RepoPaths.BmmDirectory));

    [Theory]
    [InlineData("A Composition is considered the unit of modification of the record")]
    [InlineData("The person primarily responsible for the content of the Composition")]
    [InlineData("Quantitified type representing  scientific  quantities")]
    [InlineData("Globally unique identifier for one version of a versioned object")]
    public void GivenDistinctiveBmmDocumentationSentence_WhenCodeGenerated_ThenNoFileContainsIt(string sentence)
    {
        Generated.Value.Where(file => file.Value.Contains(sentence, StringComparison.Ordinal)).Select(file => file.Key).ShouldBeEmpty();
    }

    [Fact]
    public void GivenEveryLongBmmDocumentation_WhenCodeGenerated_ThenNoFileQuotesItsOpening()
    {
        var openings = DocumentationOpenings().ToList();
        openings.Count.ShouldBeGreaterThan(100);

        var quoted = openings
            .SelectMany(opening => Generated.Value.Where(file => file.Value.Contains(opening, StringComparison.Ordinal)).Select(file => $"{file.Key}: {opening}"))
            .Take(10)
            .ToList();

        quoted.ShouldBeEmpty();
    }

    /// <summary>
    /// The first <see cref="QuotedPrefixLength"/> characters of every class and property documentation
    /// in both vendored BMM files, where the first line is that long and needs no XML escaping.
    /// </summary>
    private static IEnumerable<string> DocumentationOpenings()
    {
        foreach (var file in new[] { RepoPaths.RmBmmFile, Path.Combine(RepoPaths.BmmDirectory, "openehr_base_1.2.0.bmm.json") })
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var definition in document.RootElement.GetProperty("class_definitions").EnumerateObject())
            {
                foreach (var documentation in Documentations(definition.Value))
                {
                    var firstLine = documentation.Split('\n')[0].Trim();
                    if (firstLine.Length >= QuotedPrefixLength && firstLine.IndexOfAny(['<', '>', '&']) < 0)
                    {
                        yield return firstLine[..QuotedPrefixLength];
                    }
                }
            }
        }
    }

    private static IEnumerable<string> Documentations(JsonElement definition)
    {
        if (definition.TryGetProperty("documentation", out var classDocumentation))
        {
            yield return classDocumentation.GetString()!;
        }

        if (definition.TryGetProperty("properties", out var properties))
        {
            foreach (var property in properties.EnumerateObject())
            {
                if (property.Value.TryGetProperty("documentation", out var propertyDocumentation))
                {
                    yield return propertyDocumentation.GetString()!;
                }
            }
        }
    }
}
