// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>A composition version read in a negotiated representation.</summary>
/// <param name="Version">The selected version, as <see cref="GetCompositionQuery"/> answers it (headers and ETag as for that read).</param>
/// <param name="Document">
/// The version's composition in the requested representation; null exactly when the version is a deletion
/// (<see cref="VersionView.IsDeleted"/>), which has no composition to render (the resource read answers it 204).
/// </param>
public sealed record SdtCompositionView(VersionView Version, CompositionDocument? Document);
