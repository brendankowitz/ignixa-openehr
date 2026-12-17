// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Writes a <see cref="WebTemplate"/> as <c>application/openehr.wt+json</c>.</summary>
public static class WebTemplateJson
{
    /// <summary>The media type of the web template JSON format.</summary>
    public const string MediaType = "application/openehr.wt+json";

    /// <summary>
    /// Serializes <paramref name="template"/> to a JSON string. Strings are escaped with
    /// <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/>, so the output is JSON, not HTML: encode it before
    /// embedding it in a page.
    /// </summary>
    /// <param name="template">The web template.</param>
    /// <param name="options">Output settings, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="WebTemplateGenerationException">The output would exceed <see cref="WebTemplateJsonOptions.MaxOutputBytes"/> (code <c>output-limit</c>).</exception>
    public static string Serialize(WebTemplate template, WebTemplateJsonOptions? options = null)
    {
        var output = Write(template, options);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>
    /// Serializes <paramref name="template"/> as UTF-8 (without a byte order mark) to <paramref name="utf8Output"/>.
    /// The document is built in memory first and copied only when complete, so a refused document leaves the stream untouched.
    /// </summary>
    /// <param name="template">The web template.</param>
    /// <param name="utf8Output">The stream to write to.</param>
    /// <param name="options">Output settings, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="WebTemplateGenerationException">The output would exceed <see cref="WebTemplateJsonOptions.MaxOutputBytes"/> (code <c>output-limit</c>).</exception>
    public static void Serialize(WebTemplate template, Stream utf8Output, WebTemplateJsonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8Output);
        var output = Write(template, options);
        utf8Output.Write(output.WrittenSpan);
    }

    private static BoundedBufferWriter Write(WebTemplate template, WebTemplateJsonOptions? options)
    {
        ArgumentNullException.ThrowIfNull(template);
        options ??= new WebTemplateJsonOptions();
        var output = new BoundedBufferWriter(options.MaxOutputBytes);
        var writerOptions = new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Indented = options.Indented,
            NewLine = "\n",
        };
        using (var writer = new Utf8JsonWriter(output, writerOptions))
        {
            WebTemplateJsonWriter.WriteTemplate(writer, template);
            writer.Flush();
        }

        return output;
    }
}
