// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// A web template (<c>application/openehr.wt+json</c>) of a provisioned template, complete and ready to send.
/// </summary>
/// <param name="MediaType">The media type of <paramref name="Content"/>.</param>
/// <param name="Content">The UTF-8 JSON, without a byte order mark; owned by the document and never changed.</param>
public sealed record WebTemplateDocument(string MediaType, ReadOnlyMemory<byte> Content);
