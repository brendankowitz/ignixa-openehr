// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// UTF-8 that fails instead of substituting. <see cref="Uri.EscapeDataString(string)"/> and <c>Utf8JsonWriter</c> turn an unpaired
/// surrogate into U+FFFD quietly, which would send a different identifier or tag than the caller named.
/// </summary>
internal static class Utf8Text
{
    /// <summary>UTF-8 without a byte order mark that throws <see cref="EncoderFallbackException"/> on an unpaired surrogate.</summary>
    public static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary><paramref name="text"/> when it is valid Unicode.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="text"/> holds an unpaired surrogate. The message is fixed: the text can carry patient identifiers and is not quoted.
    /// </exception>
    public static string RequireValid(string text, string paramName)
    {
        try
        {
            Strict.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("The text is not valid Unicode: it holds an unpaired surrogate.", paramName);
        }

        return text;
    }
}
