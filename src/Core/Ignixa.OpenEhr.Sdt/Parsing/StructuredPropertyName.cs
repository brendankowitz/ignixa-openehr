// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>A parsed STRUCTURED property name: exactly one of a segment or a non-empty tail of suffixes.</summary>
/// <param name="Segment">The root, segment or context field, or <see langword="null"/> for a suffix property.</param>
/// <param name="Suffixes">The suffixes of a <c>|</c> property; empty for a segment.</param>
internal sealed record StructuredPropertyName(FlatSegment? Segment, ImmutableArray<FlatSuffix> Suffixes);
