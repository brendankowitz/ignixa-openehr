// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// Every <c>vendor/&lt;source&gt;/</c> directory must carry a non-empty <c>LICENSE</c> and a
/// <c>SOURCE.md</c> (upstream, commit, license, files, modifications), so vendored third-party
/// content is never present without its license and provenance.
/// </summary>
internal static class VendorSourceRule
{
    /// <summary>Returns one message per violation; an empty list means the tree complies.</summary>
    public static IReadOnlyList<string> Check(string repoRoot)
    {
        var vendorDir = Path.Combine(repoRoot, "vendor");
        if (!Directory.Exists(vendorDir))
        {
            return [];
        }

        var violations = new List<string>();
        foreach (var source in Directory.GetDirectories(vendorDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = $"vendor/{Path.GetFileName(source)}";
            var files = Directory.GetFiles(source).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);

            if (!files.Contains("LICENSE"))
            {
                violations.Add($"{name} is missing LICENSE");
            }
            else if (string.IsNullOrWhiteSpace(File.ReadAllText(Path.Combine(source, "LICENSE"))))
            {
                violations.Add($"{name} has an empty LICENSE");
            }

            if (!files.Contains("SOURCE.md"))
            {
                violations.Add($"{name} is missing SOURCE.md");
            }
        }

        return violations;
    }
}
