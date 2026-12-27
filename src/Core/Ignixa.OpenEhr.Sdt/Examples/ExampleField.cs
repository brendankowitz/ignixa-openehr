// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>One planned field of an example: its parsed key, built directly (never spelled and parsed), and its value.</summary>
internal sealed record ExampleField(FlatKeyExpression Key, SdtValueToken Value);
