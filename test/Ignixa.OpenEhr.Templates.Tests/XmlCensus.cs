// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Independent census of an OPT's constraint objects taken straight from the XML, with no parser code:
/// the definition plus every <c>children</c> element below it, in document order. A <c>children</c>
/// element whose parent is not <c>attributes</c> is stray: it and everything under it are not part of the
/// tree, and each stray element is reported by the parser as one issue.
/// </summary>
internal static class XmlCensus
{
    public static (IReadOnlyList<string> RetainedRmTypeNames, int StrayCount) Take(string path)
    {
        var definition = XDocument.Load(path).Root!.Elements().Single(e => e.Name.LocalName == "definition");
        var children = definition.Descendants().Where(e => e.Name.LocalName == "children").ToArray();
        var retained = children
            .Where(c => c.AncestorsAndSelf().TakeWhile(e => e != definition).Where(e => e.Name.LocalName == "children").All(IsInAttribute))
            .Select(RmTypeName);
        return ([RmTypeName(definition), .. retained], children.Count(c => !IsInAttribute(c)));
    }

    private static bool IsInAttribute(XElement children) => children.Parent!.Name.LocalName == "attributes";

    private static string RmTypeName(XElement element) =>
        element.Elements().Single(e => e.Name.LocalName == "rm_type_name").Value.Trim();
}
