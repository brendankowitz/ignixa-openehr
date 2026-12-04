// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>One listed entry of a loaded directory: its <c>/</c>-separated path relative to the root, and the entry itself.</summary>
/// <param name="Path">The path used in issues.</param>
/// <param name="Info">The file, or a linked file or directory that is reported rather than followed, or a directory that could not be listed.</param>
/// <param name="ListingFailure">The issue message for the directory <paramref name="Info"/> when listing it failed (at the start or part-way); null for every other entry.</param>
internal sealed record DirectoryEntry(string Path, FileSystemInfo Info, string? ListingFailure = null);
