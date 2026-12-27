// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Reads and writes compositions in the openEHR STRUCTURED format (Simplified Formats 4.4) against a web template
/// generated from their operational template: the same fields as FLAT, nested by occurrence. Implementations are
/// stateless and thread-safe.
/// </summary>
public interface IStructuredFormat
{
    /// <summary>
    /// Reads a STRUCTURED document. Every field must bind to the template; the first refusal stops the read and no
    /// composition is returned. Bound the document's size and depth before parsing it into <paramref name="input"/>.
    /// </summary>
    /// <param name="input">The STRUCTURED JSON object, borrowed for the call.</param>
    /// <param name="webTemplate">The web template the document is read against.</param>
    /// <param name="options">The limits, clock and terminology rows; <see cref="SdtFormatOptions.Default"/> when <see langword="null"/>.</param>
    /// <returns>The composition and its warnings, or one refusal; reaching <see cref="SdtFormatOptions.MaxElapsedTime"/> is the <c>work-limit</c> refusal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="webTemplate"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// <see cref="SdtFormatOptions.CancellationToken"/> was canceled, even while a refusal was being raised; it carries that token.
    /// </exception>
    SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null);

    /// <summary>
    /// Writes <paramref name="composition"/> as a STRUCTURED document whose read restores the same canonical composition,
    /// using canonical fragments only where fields cannot carry a value.
    /// </summary>
    /// <param name="composition">The composition, read but not modified.</param>
    /// <param name="webTemplate">The web template of the composition's template.</param>
    /// <param name="options">The limits; <see cref="SdtFormatOptions.Default"/> when <see langword="null"/>.</param>
    /// <returns>An independent JSON value owned by the caller.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="composition"/> or <paramref name="webTemplate"/> is <see langword="null"/>.</exception>
    /// <exception cref="SdtWriteException">
    /// The composition cannot be written, or <see cref="SdtFormatOptions.MaxElapsedTime"/> was reached (<c>work-limit</c>); nothing is returned.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <see cref="SdtFormatOptions.CancellationToken"/> was canceled, even while a refusal was being raised; it carries that token.
    /// </exception>
    JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null);
}
