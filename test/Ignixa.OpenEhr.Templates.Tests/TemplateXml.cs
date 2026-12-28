// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Builds the parser's XML tree from text, for tests of the readers that work on it.</summary>
internal static class TemplateXml
{
    /// <summary>The root of <paramref name="xml"/>, built with line information but not indexed.</summary>
    public static TemplateXmlElement Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml));
        return TemplateXmlBuilder.Load(reader);
    }

    /// <summary>The root of the file at <paramref name="path"/>, built with line information but not indexed.</summary>
    public static TemplateXmlElement Load(string path)
    {
        using var reader = XmlReader.Create(path);
        return TemplateXmlBuilder.Load(reader);
    }

    /// <summary>The root of <paramref name="xml"/>, indexed (<see cref="ParseScope.Build"/>) as the parser indexes it.</summary>
    public static TemplateXmlElement Indexed(string xml, DiagnosticBudget? budget = null)
    {
        var root = Parse(xml);
        ParseScope.Build(root, budget ?? new DiagnosticBudget());
        return root;
    }

    /// <summary>The element and every element below it, in document order.</summary>
    public static IEnumerable<TemplateXmlElement> DescendantsAndSelf(this TemplateXmlElement element)
    {
        var pending = new Stack<TemplateXmlElement>();
        pending.Push(element);
        while (pending.TryPop(out var next))
        {
            yield return next;
            foreach (var child in next.Elements().Reverse())
            {
                pending.Push(child);
            }
        }
    }
}
