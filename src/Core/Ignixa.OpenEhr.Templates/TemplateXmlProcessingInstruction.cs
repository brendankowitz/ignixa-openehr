// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A processing instruction, kept so that a retained default value is written back with it.</summary>
/// <param name="target">The target (the reader's <c>Name</c>).</param>
/// <param name="data">The data as the reader reported it, leading whitespace removed.</param>
internal sealed class TemplateXmlProcessingInstruction(string target, string data, int line, int position) : TemplateXmlNode(line, position)
{
    public string Target { get; } = target;

    public string Data { get; } = data;
}
