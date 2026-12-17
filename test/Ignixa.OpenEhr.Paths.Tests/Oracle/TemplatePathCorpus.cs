// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Archetype paths derived, deterministically, from the vendored CNF operational templates: for every constrained
/// object, its absolute path with node-id (or archetype-id) predicates and, when its archetype names the node, the
/// same path ending in the <c>[id,'name']</c> shorthand and in <c>[id and name/value='name'][1]</c>.
/// <para>
/// <c>New-LegacyPathStructures.ps1</c> also compiles this file, unchanged, against the legacy parser.
/// </para>
/// </summary>
internal static class TemplatePathCorpus
{
    /// <summary>The <c>.opt</c> files under <paramref name="directory"/>, in ordinal order of their relative paths.</summary>
    public static IEnumerable<(string Template, IReadOnlyList<string> Paths)> Load(string directory)
    {
        var files = Directory.EnumerateFiles(directory, "*.opt", SearchOption.AllDirectories)
            .Select(file => (File: file, Relative: Path.GetRelativePath(directory, file).Replace('\\', '/')))
            .OrderBy(entry => entry.Relative, StringComparer.Ordinal);
        foreach (var (file, relative) in files)
        {
            using var stream = File.OpenRead(file);
            var paths = new List<string>();
            Walk(OperationalTemplateParser.Parse(stream).Definition, null, string.Empty, paths);
            yield return (relative, paths);
        }
    }

    private static void Walk(CObject node, CArchetypeRoot? root, string prefix, List<string> paths)
    {
        root = node as CArchetypeRoot ?? root;
        foreach (var attribute in node.Children)
        {
            foreach (var child in attribute.Children)
            {
                var step = prefix + "/" + attribute.RmAttributeName;
                var id = child is CArchetypeRoot archetype ? archetype.ArchetypeId : child.NodeId;
                var path = id is null ? step : step + "[" + id + "]";
                paths.Add(path);
                if (id is not null && child is not CArchetypeRoot && root?.TermDefinitions.GetValueOrDefault(id)?.Text is { } name)
                {
                    var quoted = name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
                    paths.Add(step + "[" + id + ",'" + quoted + "']");
                    paths.Add(step + "[" + id + " and name/value='" + quoted + "'][1]");
                }

                Walk(child, root, path, paths);
            }
        }
    }
}
