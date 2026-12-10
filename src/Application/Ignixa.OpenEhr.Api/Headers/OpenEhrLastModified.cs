// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>Formats <c>Last-Modified</c> values (RFC 9110 IMF-fixdate, RFC 1123 form, always GMT).</summary>
public static class OpenEhrLastModified
{
    /// <summary>Formats <paramref name="time"/>, for example a version's <c>TimeCommitted</c>; sub-second digits are dropped.</summary>
    public static string Format(DateTimeOffset time) => HeaderUtilities.FormatDate(time);
}
