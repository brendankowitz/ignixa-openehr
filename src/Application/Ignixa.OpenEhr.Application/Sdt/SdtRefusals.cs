// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// The problems of a simplified-format write. A read's refusal is mapped by its code alone, never its message, path or
/// span: a body the format cannot parse as fields (malformed JSON, key syntax, shape, a duplicate field, an unknown
/// root, key, context field or suffix) is <see cref="OpenEhrProblem.Invalid"/>, and every other refusal (a value, the
/// template's constraints, a limit) is <see cref="OpenEhrProblem.Unprocessable"/>. Each error is a fixed sentence followed
/// by the allowlisted code in parentheses; an unknown code is a generic sentence without its code. Nothing of the body
/// (keys, values), the template or the request's template id is reported.
/// </summary>
internal static class SdtRefusals
{
    /// <summary>The <see cref="OpenEhrProblem.Invalid"/> error of a body that is not one well-formed JSON value within the limits.</summary>
    public const string MalformedBody = "The body is not a well-formed JSON document within the server's size and depth limits.";

    /// <summary>The <see cref="OpenEhrProblem.Unprocessable"/> error of a template id the tenant has no template with.</summary>
    public const string UnknownTemplate = "The template the request names is not known.";

    /// <summary>The <see cref="OpenEhrProblem.NotAcceptable"/> message of a composition the requested format cannot carry.</summary>
    public const string NotRenderable = "The composition cannot be represented in the requested format; nothing was committed.";

    /// <summary>
    /// The <see cref="OpenEhrProblem.NotAcceptable"/> message of a stored composition a read cannot answer in the requested
    /// format, which cannot write it or which canonical XML cannot carry.
    /// </summary>
    public const string NotRepresentable = "The composition cannot be represented in the requested format.";

    /// <summary>
    /// The <see cref="OpenEhrProblem.NotAcceptable"/> message of a stored composition a read cannot answer in a simplified
    /// format because the template it names is not available as a web template (the tenant no longer has it, the
    /// composition names none, or it has no web template); the canonical formats remain available. It names no template.
    /// </summary>
    public const string TemplateUnavailable = "The composition's template is not available to represent it in the requested format.";

    /// <summary>
    /// The <see cref="OpenEhrProblem.Unprocessable"/> error of a body that decodes to a composition naming another template
    /// than the one the request names, which the template check would otherwise validate it against. It names neither.
    /// </summary>
    public const string OtherTemplate = "The body decodes to a composition of another template than the one the request names.";

    /// <summary>
    /// The <see cref="OpenEhrProblem.AlreadyExists"/> (409) message of a body that, decoded again after its template changed
    /// during the commit, decodes to another composition under the new template: it is not committed with a meaning the
    /// client did not send. It names neither the template nor anything of the body.
    /// </summary>
    public const string ChangedMeaning =
        "The composition's template changed while it was being committed, and the body now decodes to a different composition; review the body and retry the request.";

    private const string Generic = "The body cannot be read against the template.";

    private const string Limit = "The body exceeds a limit of the simplified format.";

    private static readonly FrozenSet<string> InvalidCodes = new[]
    {
        "invalid-character", "invalid-segment", "invalid-index", "invalid-suffix", "invalid-shape", "duplicate-field",
        "unknown-root", "unknown-key", "unknown-suffix", "unknown-context",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Sentences = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["invalid-character"] = "A field name has a character the format does not allow.",
        ["invalid-segment"] = "A field name has a missing or malformed segment.",
        ["invalid-index"] = "A field name has a missing or malformed occurrence index.",
        ["invalid-suffix"] = "A field name has a missing or malformed attribute suffix.",
        ["invalid-shape"] = "The JSON shape is not the shape of the format.",
        ["duplicate-field"] = "A field is assigned twice.",
        ["unknown-root"] = "The body names a composition root the template does not have.",
        ["unknown-key"] = "The body has a field the template does not have.",
        ["unknown-suffix"] = "The body has an attribute suffix the field does not have.",
        ["unknown-context"] = "The body has a context field the format does not have.",
        ["invalid-path"] = "An archetype path given as a value is malformed.",
        ["invalid-value"] = "A field value is not valid for its type.",
        ["invalid-raw"] = "A canonical fragment is not valid.",
        ["conflict"] = "Fields assign conflicting values.",
        ["ambiguous-route"] = "A field matches more than one template route.",
        ["cardinality"] = "An occurrence count does not satisfy the template.",
        ["missing-required"] = "A field the template requires is missing.",
        ["wrong-type"] = "A value has an RM type the template does not permit.",
        ["template-mismatch"] = "The body's identity does not match the template.",
        ["unsupported-template"] = "The template has a route the format does not support.",
        ["unresolved-term"] = "A term cannot be resolved by the template or the server's terminology rows.",
        ["unsupported-offset"] = "An event offset of the template cannot be applied.",
        ["unrepresentable"] = "A value has no lossless field representation.",
        ["cycle"] = "The composition is a cyclic graph.",
        ["input-limit"] = Limit,
        ["key-limit"] = Limit,
        ["key-length-limit"] = Limit,
        ["segment-limit"] = Limit,
        ["suffix-limit"] = Limit,
        ["index-limit"] = Limit,
        ["array-limit"] = Limit,
        ["depth-limit"] = Limit,
        ["value-limit"] = Limit,
        ["node-limit"] = Limit,
        ["text-limit"] = Limit,
        ["work-limit"] = Limit,
        ["diagnostic-limit"] = Limit,
        ["output-limit"] = Limit,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Returns the problem of a read refused with <paramref name="refusal"/>.</summary>
    public static OpenEhrProblem Of(SdtIssue refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        string error = Sentences.TryGetValue(refusal.Code, out string? sentence) ? $"{sentence} ({refusal.Code})" : Generic;
        return InvalidCodes.Contains(refusal.Code) ? new OpenEhrProblem.Invalid([error]) : new OpenEhrProblem.Unprocessable([error]);
    }
}
