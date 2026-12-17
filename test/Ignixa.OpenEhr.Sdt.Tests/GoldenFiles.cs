// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Reads and compares the committed web template snapshots under <c>Golden/</c>. Regeneration is opt-in: with the
/// environment variable <see cref="UpdateVariable"/> set to <c>1</c> a comparison rewrites the golden in the source tree
/// and then fails, so a regenerating run is never green.
/// </summary>
internal static class GoldenFiles
{
    public const string UpdateVariable = "IGNIXA_SDT_UPDATE_GOLDEN";

    private const string Folder = "Golden";

    /// <summary>The Golden directory in the source tree (not the copy in the test output directory).</summary>
    public static string SourceDirectory([CallerFilePath] string callerFile = "") =>
        Path.Combine(Path.GetDirectoryName(callerFile) ?? throw new InvalidOperationException("The caller file path is unavailable."), Folder);

    public static bool UpdateRequested => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="actualJson"/> matches the golden <paramref name="name"/>
    /// (semantically, and then in member order and number formatting), otherwise a message naming the first difference.
    /// </summary>
    public static string? Compare(string name, string actualJson)
    {
        var actualText = Normalize(actualJson);
        if (UpdateRequested)
        {
            var directory = SourceDirectory();
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, name + ".wt.json");
            File.WriteAllText(target, actualText, new UTF8Encoding(false));
            return $"{UpdateVariable}=1: regenerated '{target}'. Review the diff, unset the variable and run the test again.";
        }

        var path = Path.Combine(AppContext.BaseDirectory, Folder, name + ".wt.json");
        if (!File.Exists(path))
        {
            return $"The golden '{name}.wt.json' does not exist. Set {UpdateVariable}=1 to create it, then review and commit it.";
        }

        var expectedText = Normalize(File.ReadAllText(path));
        var expected = JsonNode.Parse(expectedText);
        var actual = JsonNode.Parse(actualText);
        if (!JsonNode.DeepEquals(expected, actual))
        {
            return $"'{name}' differs from its golden at {FirstDifference("$", expected, actual)}. Set {UpdateVariable}=1 to regenerate it if the change is intended.";
        }

        return string.Equals(expectedText, actualText, StringComparison.Ordinal)
            ? null
            : $"'{name}' equals its golden as JSON but not in member order or number formatting. Set {UpdateVariable}=1 to regenerate it if the change is intended.";
    }

    /// <summary>Returns the JSON path of the first difference between <paramref name="expected"/> and <paramref name="actual"/>, with both values.</summary>
    public static string FirstDifference(string path, JsonNode? expected, JsonNode? actual)
    {
        switch (expected, actual)
        {
            case (JsonObject expectedObject, JsonObject actualObject):
                foreach (var (key, expectedValue) in expectedObject)
                {
                    if (!actualObject.TryGetPropertyValue(key, out var actualValue))
                    {
                        return $"{path}.{key} (missing; golden has {Show(expectedValue)})";
                    }

                    if (!JsonNode.DeepEquals(expectedValue, actualValue))
                    {
                        return FirstDifference($"{path}.{key}", expectedValue, actualValue);
                    }
                }

                var extra = actualObject.First(member => !expectedObject.ContainsKey(member.Key));
                return $"{path}.{extra.Key} (unexpected; generated {Show(extra.Value)})";

            case (JsonArray expectedArray, JsonArray actualArray):
                for (var i = 0; i < Math.Min(expectedArray.Count, actualArray.Count); i++)
                {
                    if (!JsonNode.DeepEquals(expectedArray[i], actualArray[i]))
                    {
                        return FirstDifference($"{path}[{i}]", expectedArray[i], actualArray[i]);
                    }
                }

                return $"{path} (golden has {expectedArray.Count} items, generated {actualArray.Count})";

            default:
                return $"{path} (golden {Show(expected)}, generated {Show(actual)})";
        }
    }

    private static string Show(JsonNode? node)
    {
        var text = node?.ToJsonString() ?? "null";
        return text.Length <= 200 ? text : text[..200] + "...";
    }

    private static string Normalize(string json) => json.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n";
}
