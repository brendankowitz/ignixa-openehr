// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Parses the <c>openehr-version</c> and <c>openehr-audit-details</c> request headers into an <see cref="AuditInput"/>
/// (ITS-REST 1.1.0 overview, "openehr-version and openehr-audit-details", specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>). Header names compare case-insensitively, so the legacy
/// <c>openEHR-VERSION</c> is the same header; the legacy <c>openEHR-AUDIT_DETAILS</c> is read with the current name.
/// </summary>
/// <remarks>
/// <para>
/// Each header is a comma-separated list, over any number of lines, of <c>key="value"</c> items (whitespace around the
/// <c>,</c> and <c>=</c> is allowed; a value is an RFC 9110 quoted string, so <c>\"</c> and <c>\\</c> are escapes). Keys
/// are exact and may appear once across both header names: <c>openehr-version</c> takes
/// <c>lifecycle_state.code_string</c>; <c>openehr-audit-details</c> takes <c>change_type.code_string</c>,
/// <c>description.value</c>, <c>committer.name</c>, <c>committer.external_ref.id</c>,
/// <c>committer.external_ref.namespace</c>, <c>committer.external_ref.type</c> and <c>system_id</c>. A <c>system_id</c> is
/// accepted and ignored: the server stamps the tenant's own system id (see <see cref="AuditInput"/>). An unknown key or
/// any syntax error is <see cref="OpenEhrProblem.Invalid"/> with a fixed message per header that never quotes it.
/// </para>
/// <para>
/// Codes become <c>DV_CODED_TEXT</c> in the <c>openehr</c> terminology with the code's openEHR rubric as the value (the
/// code itself when the terminology group has no such code, so the Application judges it). The committer is a
/// <c>PARTY_IDENTIFIED</c>; its <c>external_ref.id</c> is a <c>HIER_OBJECT_ID</c> and must parse as one. The Application
/// checks the result against the operation and the RM.
/// </para>
/// </remarks>
public static partial class OpenEhrAuditHeaders
{
    /// <summary>The <c>openehr-version</c> header (also the legacy <c>openEHR-VERSION</c>, by case-insensitivity).</summary>
    public const string VersionHeader = "openehr-version";

    /// <summary>The <c>openehr-audit-details</c> header.</summary>
    public const string AuditDetailsHeader = "openehr-audit-details";

    /// <summary>The legacy name of <see cref="AuditDetailsHeader"/>.</summary>
    public const string LegacyAuditDetailsHeader = "openEHR-AUDIT_DETAILS";

    /// <summary>The message for a malformed <c>openehr-version</c> header.</summary>
    public const string InvalidVersionMessage = "The openehr-version header is not valid.";

    /// <summary>The message for a malformed <c>openehr-audit-details</c> header.</summary>
    public const string InvalidAuditDetailsMessage = "The openehr-audit-details header is not valid.";

    private const string LifecycleStateKey = "lifecycle_state.code_string";
    private const string ChangeTypeKey = "change_type.code_string";
    private const string DescriptionKey = "description.value";
    private const string CommitterNameKey = "committer.name";
    private const string ExternalRefIdKey = "committer.external_ref.id";
    private const string ExternalRefNamespaceKey = "committer.external_ref.namespace";
    private const string ExternalRefTypeKey = "committer.external_ref.type";
    private const string SystemIdKey = "system_id";

    private static readonly string[] VersionKeys = [LifecycleStateKey];

    private static readonly string[] AuditDetailsKeys =
        [ChangeTypeKey, DescriptionKey, CommitterNameKey, ExternalRefIdKey, ExternalRefNamespaceKey, ExternalRefTypeKey, SystemIdKey];

    /// <summary>Reads the audit headers of <paramref name="request"/>.</summary>
    public static OpenEhrResult<AuditInput> From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Parse(request.Headers);
    }

    /// <summary>Parses the audit headers in <paramref name="headers"/>; with neither header, <see cref="AuditInput.Empty"/>.</summary>
    public static OpenEhrResult<AuditInput> Parse(IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        Dictionary<string, string>? version = Items(headers[VersionHeader], VersionKeys);
        Dictionary<string, string>? details = Items(StringValues.Concat(headers[AuditDetailsHeader], headers[LegacyAuditDetailsHeader]), AuditDetailsKeys);
        PartyIdentified? committer = null;
        bool committerValid = details is not null && TryBuildCommitter(details, out committer);

        List<string> errors = [];
        if (version is null)
        {
            errors.Add(InvalidVersionMessage);
        }

        if (!committerValid)
        {
            errors.Add(InvalidAuditDetailsMessage);
        }

        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        var input = new AuditInput(
            committer,
            details!.TryGetValue(DescriptionKey, out string? description) ? new DvText { Value = description } : null,
            details.TryGetValue(ChangeTypeKey, out string? changeType) ? Coded(changeType, OpenEhrTerms.TryGetChangeTypeRubric) : null,
            version!.TryGetValue(LifecycleStateKey, out string? lifecycleState) ? Coded(lifecycleState, OpenEhrTerms.TryGetLifecycleStateRubric) : null);

        return input == AuditInput.Empty ? AuditInput.Empty : input;
    }

    // The items of every line, or null when a line is malformed, a key is not allowed, or a key repeats.
    private static Dictionary<string, string>? Items(StringValues lines, string[] allowedKeys)
    {
        Dictionary<string, string> items = new(StringComparer.Ordinal);
        foreach (string? line in lines)
        {
            foreach (string item in HeaderValueText.Split(line ?? string.Empty, ',') ?? [string.Empty])
            {
                Match match = Item().Match(item);
                string? value = match.Success ? HeaderValueText.Unquote(match.Groups["value"].Value) : null;
                string key = match.Groups["key"].Value;
                if (value is null || !allowedKeys.Contains(key, StringComparer.Ordinal) || !items.TryAdd(key, value))
                {
                    return null;
                }
            }
        }

        return items;
    }

    private static bool TryBuildCommitter(Dictionary<string, string> details, out PartyIdentified? committer)
    {
        committer = null;
        bool hasName = details.TryGetValue(CommitterNameKey, out string? name);
        bool hasId = details.TryGetValue(ExternalRefIdKey, out string? id);
        bool hasNamespace = details.TryGetValue(ExternalRefNamespaceKey, out string? idNamespace);
        bool hasType = details.TryGetValue(ExternalRefTypeKey, out string? type);
        HierObjectId? hierObjectId = null;
        if (hasId && !HierObjectId.TryParse(id, out hierObjectId))
        {
            return false;
        }

        if (hasName || hasId || hasNamespace || hasType)
        {
            committer = new PartyIdentified
            {
                Name = name,
                ExternalRef = hasId || hasNamespace || hasType
                    ? new PartyRef { Id = hierObjectId, Namespace = idNamespace, Type = type }
                    : null,
            };
        }

        return true;
    }

    private static DvCodedText Coded(string code, TryGetRubric tryGetRubric) => new()
    {
        Value = tryGetRubric(code, out string? rubric) ? rubric : code,
        DefiningCode = new CodePhrase
        {
            TerminologyId = new TerminologyId { Value = OpenEhrTerms.TerminologyId },
            CodeString = code,
        },
    };

    // key="value" with optional whitespace; the quoted string is checked and unescaped by HeaderValueText.Unquote.
    [GeneratedRegex(@"\A[ \t]*(?<key>[A-Za-z0-9_.]+)[ \t]*=[ \t]*(?<value>"".*"")[ \t]*\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Item();

    private delegate bool TryGetRubric(string code, out string? rubric);
}
