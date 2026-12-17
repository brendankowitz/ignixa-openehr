// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// A node of the immutable tree <see cref="XmlTreeBuilder"/> builds from untrusted canonical XML: an element or a run of text.
/// Names are plain strings from the parser's own name table, so reading interns nothing process-wide (unlike LINQ to XML, whose
/// <c>XName</c>s live in grow-only per-namespace tables).
/// </summary>
/// <param name="line">The 1-based line of the node's start in the text (its name, for an element); 0 when unknown.</param>
/// <param name="position">The 1-based position in that line; 0 when unknown.</param>
internal abstract class XmlTreeNode(int line, int position)
{
    public int Line { get; } = line;

    public int Position { get; } = position;
}
