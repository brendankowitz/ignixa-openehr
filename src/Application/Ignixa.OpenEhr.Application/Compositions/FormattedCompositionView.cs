// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// A composition version committed from a simplified-format body: the version (headers and ETag as for the canonical
/// writes), the representation the request asked for, and the warnings of the read that committed it and of its web
/// template.
/// </summary>
/// <param name="Version">The committed version; its <see cref="VersionView.Data"/> is the stored canonical composition.</param>
/// <param name="Document">
/// The committed composition in the requested representation, rendered before the commit from the same composition and
/// web template; null when none was asked for.
/// </param>
/// <param name="Warnings">
/// The read's warnings and those of the web template it was read with, the successful attempt's, counted together by code
/// (<see cref="SdtWarningCount.Of"/>); empty when there were none.
/// </param>
public sealed record FormattedCompositionView(VersionView Version, CompositionDocument? Document, ImmutableArray<SdtWarningCount> Warnings);
