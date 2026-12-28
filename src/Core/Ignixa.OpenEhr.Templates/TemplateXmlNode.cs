// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A node of the parse tree <see cref="TemplateXmlBuilder"/> builds from an OPT document: an element, text (CDATA
/// included), a comment or a processing instruction. Names are plain strings from the reader's own name table, so no
/// name from the document is kept in a table shared across parses; the tree is local to the parse.
/// </summary>
/// <param name="line">The 1-based line the reader reported for the node (an element's name).</param>
/// <param name="position">The 1-based position in that line.</param>
internal abstract class TemplateXmlNode(int line, int position)
{
    public int Line { get; } = line;

    public int Position { get; } = position;
}
