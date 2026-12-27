// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The route parameters of the EHR API and how they are read. An identifier the Application takes typed (a UUID or an
/// OBJECT_VERSION_ID) is parsed here, so malformed text normally yields <see cref="OpenEhrProblem.Invalid"/> (400) with a
/// fixed message naming the parameter, never its value. See <see cref="VersionedEhrId"/> for the versioned-read exception;
/// the VERSIONED_COMPOSITION reads also answer a malformed <c>versioned_object_uid</c> as an unknown one (404).
/// A UUID has one spelling, its canonical <c>8-4-4-4-12</c> layout of ASCII
/// hexadecimal digits (see <see cref="Uuid"/>), checked character by character before <see cref="Guid"/> reads it, since
/// <see cref="Guid.TryParseExact(string, string, out Guid)"/> alone also accepts <c>0x</c> prefixes and signs within its
/// groups. <c>uid_based_id</c> on a composition read is either form, so it is passed on as text and the Application reads
/// it, once <see cref="UidBased"/> has refused the spellings of a UUID other than its canonical one.
/// </summary>
internal static class EhrRouteParameters
{
    public const string EhrId = "ehr_id";
    public const string VersionUid = "version_uid";
    public const string UidBasedId = "uid_based_id";
    public const string VersionedObjectUid = "versioned_object_uid";
    public const string ContributionUid = "contribution_uid";

    /// <summary>
    /// Reads a UUID in its canonical hyphenated form (<c>8-4-4-4-12</c> ASCII hexadecimal digits, either case), the form
    /// this server writes EHR ids and versioned object uids in; braces, parentheses, the undelimited form, surrounding
    /// whitespace, and the <c>0x</c> prefixes and signs <see cref="Guid.TryParseExact(string, string, out Guid)"/> accepts
    /// within a group are refused, so one identifier has one spelling.
    /// </summary>
    public static OpenEhrResult<Guid> Uuid(string value, string name) =>
        TryParseUuid(value, out Guid uuid) ? uuid : new OpenEhrProblem.Invalid([$"{name} is not a UUID."]);

    // The ITS-REST 1.1.0 versioned EHR_STATUS and COMPOSITION reads list 404 for an unknown EHR and no 400 for ehr_id.
    public static OpenEhrResult<Guid> VersionedEhrId(string value) =>
        TryParseUuid(value, out Guid ehrId) ? ehrId : new OpenEhrProblem.EhrNotFound(Guid.Empty);

    /// <summary>Whether <paramref name="value"/> is a UUID in exactly its canonical hyphenated form (see <see cref="Uuid"/>).</summary>
    public static bool TryParseUuid([NotNullWhen(true)] string? value, out Guid uuid)
    {
        uuid = default;

        return value is not null && IsCanonicalLayout(value) && Guid.TryParseExact(value, "D", out uuid);
    }

    /// <summary>Reads an OBJECT_VERSION_ID (<c>object_id::creating_system_id::version_tree_id</c>).</summary>
    public static OpenEhrResult<ObjectVersionId> Version(string value, string name) =>
        ObjectVersionId.TryParse(value, out ObjectVersionId? version)
            ? version
            : new OpenEhrProblem.Invalid([$"{name} is not a version uid (object_id::creating_system_id::version_tree_id)."]);

    /// <summary>
    /// Checks a composition read's <c>uid_based_id</c> before the Application reads it: nothing around it (no leading or
    /// trailing whitespace), and, without a <c>::</c>, a UUID in its canonical form (see <see cref="Uuid"/>), so a
    /// versioned object uid has the one spelling it has everywhere else. A value with <c>::</c> is left to the
    /// Application's OBJECT_VERSION_ID and HIER_OBJECT_ID reading. The message is the Application's for a value that is
    /// neither form.
    /// </summary>
    public static OpenEhrResult<string> UidBased(string value) =>
        IsUidBased(value)
            ? value
            : new OpenEhrProblem.Invalid(
                ["uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);

    /// <summary>Whether <paramref name="value"/> passes the <see cref="UidBased"/> check.</summary>
    public static bool IsUidBased(string value)
    {
        bool padded = value.Length != value.AsSpan().Trim().Length;

        return !padded && (value.Contains("::", StringComparison.Ordinal) || TryParseUuid(value, out _));
    }

    // The layout is checked here rather than left to Guid.TryParseExact's "D" format, which also reads a 36-character
    // value with a 0x or 0X prefix or a sign inside a group ("0xABCDEF-1234-...", "01234567-+123-...") and trims
    // surrounding whitespace.
    private static bool IsCanonicalLayout(string value)
    {
        const int CanonicalLength = 36;
        if (value.Length != CanonicalLength)
        {
            return false;
        }

        for (int index = 0; index < CanonicalLength; index++)
        {
            bool valid = index is 8 or 13 or 18 or 23 ? value[index] == '-' : char.IsAsciiHexDigit(value[index]);
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }
}
