// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Formats.Binding;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>A staged object that context resolution gives defaults, with its diagnostic path.</summary>
/// <param name="Object">The staged object the defaults apply to once it is materialized.</param>
/// <param name="Path">Its path of registered attribute names and occurrence indices, <c>/</c> for the composition.</param>
/// <param name="Defaults">
/// Its defaults in a fixed order: the composition's as Simplified Formats 4.1 lists its attributes (category, language,
/// territory, composer, context), an entry's language, encoding, subject, provider, participations and workflow before
/// its own kind's, and links last.
/// </param>
internal sealed record SdtContextTarget(SdtStagedObject Object, string Path, ImmutableArray<SdtContextDefault> Defaults);
