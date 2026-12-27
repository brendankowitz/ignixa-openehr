// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>A representation of a committed composition, complete and ready to send.</summary>
/// <param name="MediaType">The media type of <paramref name="Content"/>.</param>
/// <param name="Content">The UTF-8 document, without a byte order mark; owned by the document and never changed.</param>
public sealed record CompositionDocument(string MediaType, ReadOnlyMemory<byte> Content);
