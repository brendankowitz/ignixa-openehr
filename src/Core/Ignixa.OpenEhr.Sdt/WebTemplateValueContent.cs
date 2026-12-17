// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>What a value node holds: its inputs, a proportion's types, and an interval's bound nodes.</summary>
internal sealed record WebTemplateValueContent(
    IReadOnlyList<WebTemplateInput> Inputs, IReadOnlyList<string> ProportionTypes, IReadOnlyList<WebTemplateNode> Children);
