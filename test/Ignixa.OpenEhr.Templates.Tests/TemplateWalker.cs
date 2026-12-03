// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Test-side tree walker producing the archetype path of every node, independent of
/// <see cref="OperationalTemplate.FindByPath"/>.
/// </summary>
internal static class TemplateWalker
{
    public static IEnumerable<(string Path, CObject Node)> Walk(OperationalTemplate template)
    {
        yield return ("/", template.Definition);
        foreach (var entry in Walk(string.Empty, template.Definition))
        {
            yield return entry;
        }
    }

    public static TNode Single<TNode>(OperationalTemplate template, string path)
        where TNode : CObject
    {
        var matches = template.FindByPath(path);
        matches.Count.ShouldBe(1, path);
        return matches[0].ShouldBeOfType<TNode>();
    }

    private static IEnumerable<(string Path, CObject Node)> Walk(string prefix, CObject parent)
    {
        foreach (var attribute in parent.Children)
        {
            foreach (var child in attribute.Children)
            {
                var predicate = child is CArchetypeRoot root ? root.ArchetypeId : child.NodeId;
                var path = predicate is null
                    ? $"{prefix}/{attribute.RmAttributeName}"
                    : $"{prefix}/{attribute.RmAttributeName}[{predicate}]";
                yield return (path, child);
                foreach (var entry in Walk(path, child))
                {
                    yield return entry;
                }
            }
        }
    }
}
