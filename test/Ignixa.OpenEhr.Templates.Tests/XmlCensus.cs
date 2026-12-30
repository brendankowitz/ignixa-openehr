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
/// tree, and each stray element is reported by the parser as one issue. The exception is an <c>ITEM_SINGLE</c>'s
/// only member, an <c>ELEMENT</c>, which can only be its item and is part of the tree.
/// </summary>
internal static class XmlCensus
{
    public static (IReadOnlyList<string> RetainedRmTypeNames, int StrayCount) Take(string path)
    {
        var definition = XDocument.Load(path).Root!.Elements().Single(e => e.Name.LocalName == "definition");
        var children = definition.Descendants().Where(e => e.Name.LocalName == "children").ToArray();
        var retained = children
            .Where(c => c.AncestorsAndSelf().TakeWhile(e => e != definition).Where(e => e.Name.LocalName == "children").All(IsAddressable))
            .Select(RmTypeName);
        return ([RmTypeName(definition), .. retained], children.Count(c => !IsAddressable(c)));
    }

    private static bool IsAddressable(XElement children) =>
        children.Parent!.Name.LocalName == "attributes" || IsSingleItem(children);

    private static bool IsSingleItem(XElement children) =>
        RmTypeName(children) == "ELEMENT" && RmTypeName(children.Parent!) == "ITEM_SINGLE" &&
        children.Parent!.Elements().Count(e => e.Name.LocalName is "children" or "attributes") == 1;

    private static string RmTypeName(XElement element) =>
        element.Elements().Single(e => e.Name.LocalName == "rm_type_name").Value.Trim();
}
