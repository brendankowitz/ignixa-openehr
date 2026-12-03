// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// Every <c>src/**/Ignixa.OpenEhr.&lt;Name&gt;.csproj</c> must have a sibling-by-convention
/// <c>test/Ignixa.OpenEhr.&lt;Name&gt;.Tests/Ignixa.OpenEhr.&lt;Name&gt;.Tests.csproj</c>, so no
/// production project ships without a place for its tests.
/// </summary>
internal static class TestProjectPairingRule
{
    /// <summary>Returns one message per violation; an empty list means the tree complies.</summary>
    public static IReadOnlyList<string> Check(string repoRoot)
    {
        var violations = new List<string>();
        foreach (var project in ProjectFiles.Under(repoRoot, "src"))
        {
            var name = Path.GetFileNameWithoutExtension(project);
            if (!name.StartsWith("Ignixa.OpenEhr.", StringComparison.Ordinal))
            {
                continue;
            }

            var expected = $"test/{name}.Tests/{name}.Tests.csproj";
            if (!File.Exists(Path.Combine(repoRoot, expected)))
            {
                violations.Add($"{project} has no test project {expected}");
            }
        }

        return violations;
    }
}
