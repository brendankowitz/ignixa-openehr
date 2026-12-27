// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The bound on a template id's UTF-8 length, <see cref="OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes"/>, which upload,
/// the get route and every simplified-format request share. Application checks it itself, before any comparison, hash or
/// lookup of the id, so the cost of handling a request does not grow with the length of an id the Api did not bound.
/// </summary>
internal static class TemplateIdBound
{
    /// <summary>The request error of a template id past the bound: fixed, so it never quotes the id.</summary>
    public const string TooLong = "The template id is longer than the server accepts.";

    /// <summary>
    /// Returns whether <paramref name="templateId"/> is longer than <paramref name="maxUtf8Bytes"/> UTF-8 bytes. An id with
    /// more UTF-16 code units than the bound is over it without being encoded, since each unit encodes to at least one byte
    /// (an unpaired surrogate to its three-byte replacement), so the work is bounded by <paramref name="maxUtf8Bytes"/>.
    /// </summary>
    public static bool IsTooLong(string templateId, int maxUtf8Bytes) =>
        templateId.Length > maxUtf8Bytes || Encoding.UTF8.GetByteCount(templateId) > maxUtf8Bytes;
}
