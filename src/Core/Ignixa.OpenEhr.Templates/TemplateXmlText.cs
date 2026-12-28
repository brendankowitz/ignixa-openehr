// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// One text, whitespace or CDATA node exactly as the reader reported it. Adjacent nodes are not merged, as LINQ to XML
/// does not merge them when it records line information.
/// </summary>
internal sealed class TemplateXmlText(string value, bool isCData, int line, int position) : TemplateXmlNode(line, position)
{
    public string Value { get; } = value;

    /// <summary>Whether the node is a CDATA section, written back as one.</summary>
    public bool IsCData { get; } = isCData;
}
