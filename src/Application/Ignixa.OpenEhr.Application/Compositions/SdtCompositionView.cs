// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>A composition version read in a negotiated representation, with the warnings of the web template it was written with.</summary>
/// <param name="Version">The selected version, as <see cref="GetCompositionQuery"/> answers it (headers and ETag as for that read).</param>
/// <param name="Document">
/// The version's composition in the requested representation; null exactly when the version is a deletion
/// (<see cref="VersionView.IsDeleted"/>), which has no composition to render (the resource read answers it 204).
/// </param>
/// <param name="Warnings">
/// The generator warnings of the web template a FLAT or STRUCTURED document was written with, counted by code
/// (<see cref="SdtWarningCount.Of"/>); empty for a deletion and for canonical JSON and XML, which use no web template, and
/// when there were none. Writing reports no warnings of its own.
/// </param>
public sealed record SdtCompositionView(VersionView Version, CompositionDocument? Document, ImmutableArray<SdtWarningCount> Warnings);
