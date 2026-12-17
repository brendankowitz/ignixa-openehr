// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// One text, CDATA or whitespace node as the parser reported it; adjacent ones are not merged, and a primitive value is the
/// concatenation of its element's text nodes.
/// </summary>
internal sealed class XmlTreeText(string value, int line, int position) : XmlTreeNode(line, position)
{
    public string Value { get; } = value;
}
