// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A node of the parse tree <see cref="TemplateXmlBuilder"/> builds from an OPT document: an element, text (CDATA
/// included), a comment or a processing instruction. Names are plain strings from the reader's own name table, so the
/// tree, and every name in it, is collectable with the parse; nothing is interned process-wide.
/// </summary>
/// <param name="line">The 1-based line the reader reported for the node (an element's name); 0 when it had none.</param>
/// <param name="position">The 1-based position in that line; 0 when the reader had none.</param>
internal abstract class TemplateXmlNode(int line, int position)
{
    public int Line { get; } = line;

    public int Position { get; } = position;
}
