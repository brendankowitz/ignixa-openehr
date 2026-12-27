// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// Renders a composition in a <see cref="CompositionOutput"/>: canonical JSON and XML with the canonical serializers, FLAT
/// and STRUCTURED with the format's writer and a web template. Shared by the simplified-format writes, which render the
/// copy they are about to commit, and the composition read, which renders a stored version. FLAT and STRUCTURED are
/// written with a copy of the caller's options carrying the request's token, which the writer observes at every charge.
/// </summary>
internal static class CompositionRenderer
{
    /// <summary>
    /// Renders <paramref name="composition"/> in <paramref name="output"/>, writing FLAT and STRUCTURED with
    /// <paramref name="webTemplate"/> and <paramref name="options"/>; null when the format cannot write the composition or
    /// canonical XML or JSON cannot carry it, which the caller answers as its own refusal. The composition is not changed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="output"/> is <see cref="CompositionOutput.None"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is FLAT or STRUCTURED and <paramref name="webTemplate"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static CompositionDocument? Render(
        Composition composition,
        WebTemplate? webTemplate,
        CompositionOutput output,
        IFlatFormat flat,
        IStructuredFormat structured,
        SdtFormatOptions options,
        CancellationToken cancellationToken) =>
        Render(composition, webTemplate, output, flat, structured, options, maxCanonicalBytes: null, cancellationToken);

    /// <summary>
    /// As the overload without <paramref name="maxCanonicalBytes"/>, but a canonical JSON or XML document of more than
    /// <paramref name="maxCanonicalBytes"/> bytes is null too (the document is serialized, then measured exactly). FLAT and
    /// STRUCTURED are bounded by <see cref="SdtFormatOptions.MaxOutputBytes"/> as before. Null
    /// <paramref name="maxCanonicalBytes"/> leaves canonical documents unbounded, as composition reads and writes render them.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="output"/> is <see cref="CompositionOutput.None"/>, or <paramref name="maxCanonicalBytes"/> is negative.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is FLAT or STRUCTURED and <paramref name="webTemplate"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static CompositionDocument? Render(
        Composition composition,
        WebTemplate? webTemplate,
        CompositionOutput output,
        IFlatFormat flat,
        IStructuredFormat structured,
        SdtFormatOptions options,
        int? maxCanonicalBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(flat);
        ArgumentNullException.ThrowIfNull(structured);
        ArgumentNullException.ThrowIfNull(options);
        if (maxCanonicalBytes is { } bound)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(bound, nameof(maxCanonicalBytes));
        }

        if (output is CompositionOutput.Flat or CompositionOutput.Structured)
        {
            ArgumentNullException.ThrowIfNull(webTemplate);
        }

        cancellationToken.ThrowIfCancellationRequested();
        SdtFormatOptions codec = options with { CancellationToken = cancellationToken };
        byte[] content;
        try
        {
            content = output switch
            {
                CompositionOutput.CanonicalJson => OpenEhrJson.SerializeToUtf8Bytes(composition),
                CompositionOutput.CanonicalXml xml => OpenEhrXml.SerializeToUtf8Bytes(composition, xml.Namespace),

                // The written value is the codec's own, bounded by MaxOutputBytes: its UTF-8 is sent as written.
                CompositionOutput.Flat => JsonMarshal.GetRawUtf8Value(flat.Write(composition, webTemplate!, codec)).ToArray(),
                CompositionOutput.Structured => JsonMarshal.GetRawUtf8Value(structured.Write(composition, webTemplate!, codec)).ToArray(),
                _ => throw new ArgumentOutOfRangeException(nameof(output), "There is no representation to render."),
            };
        }
        catch (Exception ex) when (ex is SdtWriteException or OpenEhrXmlException or OpenEhrJsonException)
        {
            // The canonical serializers take no token, and a FLAT or STRUCTURED writer may refuse at the charge before its
            // next poll: a canceled request is never answered with a refusal.
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (output is CompositionOutput.CanonicalJson or CompositionOutput.CanonicalXml && content.Length > maxCanonicalBytes)
        {
            return null;
        }

        return new CompositionDocument(output.MediaType!, content);
    }
}
