// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A comment, kept so that a retained default value is written back with it.</summary>
internal sealed class TemplateXmlComment(string value, int line, int position) : TemplateXmlNode(line, position)
{
    public string Value { get; } = value;
}
