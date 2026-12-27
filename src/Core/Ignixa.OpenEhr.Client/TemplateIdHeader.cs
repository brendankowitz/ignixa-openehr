// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The <c>openehr-template-id</c> request header of a simplified-format write. The server takes exactly one value and refuses,
/// with one fixed 400, a blank value, <c>.</c> or <c>..</c>, a comma (intermediaries join repeated values with commas), a
/// <c>/</c> or <c>\</c>, or a control character, and checks the length against its own configured limit, which the client
/// leaves to it. Leading and trailing white space would be stripped in transit, naming another template, so the client refuses
/// that too. Only the standard name is sent, never the deprecated <c>openEHR-TEMPLATE_ID</c>.
/// </summary>
internal static class TemplateIdHeader
{
    public const string Name = "openehr-template-id";

    /// <summary>
    /// <paramref name="templateId"/>, checked. Messages are fixed and never quote the id. Non-ASCII is a limit of this client,
    /// not of the server: <see cref="HttpClient"/> refuses non-ASCII header values by default (a caller can change that with
    /// <c>SocketsHttpHandler.RequestHeaderEncodingSelector</c>, but the client does not depend on it).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="templateId"/> is null.</exception>
    /// <exception cref="ArgumentException">The id cannot be sent as the header's one value.</exception>
    public static string Require(string templateId, string paramName)
    {
        ArgumentNullException.ThrowIfNull(templateId, paramName);
        if (string.IsNullOrWhiteSpace(templateId)
            || templateId is "." or ".."
            || templateId.AsSpan().IndexOfAny(",/\\") >= 0
            || templateId.Any(char.IsControl)
            || templateId[0] == ' '
            || templateId[^1] == ' ')
        {
            throw new ArgumentException(
                "The template id must be nonblank, without leading or trailing white space, commas, slashes, backslashes or control characters, and not . or ..",
                paramName);
        }

        if (!HeaderText.IsPrintable(templateId))
        {
            throw new ArgumentException(
                "This client sends only printable-ASCII template ids, because HttpClient refuses other header values by default; send a composition of this template as canonical JSON or XML.",
                paramName);
        }

        return templateId;
    }
}
