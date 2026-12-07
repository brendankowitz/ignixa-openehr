// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>Where a mapping was read from: its file and its JSON Pointer in that file.</summary>
internal sealed record MappingOrigin(SourceFile File, string Pointer);
