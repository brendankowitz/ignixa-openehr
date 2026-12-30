// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using System.Xml.Schema;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Compares the content of two canonical XML documents: every leaf text and attribute, by element path with the index of each
/// element among its same-named siblings (<c>items[2]</c>). It ignores what canonical XML lets a writer change: namespace version
/// and prefixes, the order of differently named elements, the root's own <c>xsi:type</c>, and an <c>xsi:type</c> that only
/// repeats the type the schema declares.
/// </summary>
internal static class XmlContentComparer
{
    private static readonly XName XsiType = XName.Get("type", XmlSchema.InstanceNamespace);

    // The declared types of LOCATABLE.name, PARTICIPATION.function, HISTORY.origin, EVENT.time, ACTION.time and OBSERVATION.data.
    private static readonly HashSet<(string Element, string Type)> DeclaredTypes =
        [("name", "DV_TEXT"), ("function", "DV_TEXT"), ("origin", "DV_DATE_TIME"), ("time", "DV_DATE_TIME"), ("data", "HISTORY")];

    /// <summary>The first path whose values differ, with both value lists; null when the content is the same.</summary>
    public static string? FirstDifference(byte[] expected, string actual)
    {
        using var stream = new MemoryStream(expected);
        var left = Facts(XDocument.Load(stream).Root!);
        var right = Facts(XDocument.Parse(actual).Root!);
        return left.Select(fact => fact.Key).Union(right.Select(fact => fact.Key))
            .Where(path => !left[path].SequenceEqual(right[path], StringComparer.Ordinal))
            .Select(path => $"{path}: [{string.Join(" | ", left[path])}] became [{string.Join(" | ", right[path])}]")
            .FirstOrDefault();
    }

    private static ILookup<string, string> Facts(XElement root) =>
        root.DescendantsAndSelf().SelectMany(FactsOf).ToLookup(fact => fact.Path, fact => fact.Value, StringComparer.Ordinal);

    private static IEnumerable<(string Path, string Value)> FactsOf(XElement element)
    {
        var path = string.Join('/', element.AncestorsAndSelf().Reverse().Select(step => $"{step.Name.LocalName}[{step.ElementsBeforeSelf(step.Name).Count()}]"));
        foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
        {
            if (attribute.Name == XsiType)
            {
                var type = attribute.Value.Trim().Split(':')[^1];
                if (element.Parent is not null && !DeclaredTypes.Contains((element.Name.LocalName, type)))
                {
                    yield return ($"{path}@xsi:type", type);
                }
            }
            else if (attribute.Name.NamespaceName != XmlSchema.InstanceNamespace)
            {
                yield return ($"{path}@{attribute.Name.LocalName}", attribute.Value);
            }
        }

        var text = string.Concat(element.Nodes().OfType<XText>().Select(node => node.Value));
        if (!element.HasElements || !string.IsNullOrWhiteSpace(text))
        {
            yield return (path, text);
        }
    }
}
