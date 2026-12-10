// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The route parameters of the EHR API and how they are read. An identifier the Application takes typed (a UUID or an
/// OBJECT_VERSION_ID) is parsed here, so malformed text is <see cref="OpenEhrProblem.Invalid"/> (400) with a fixed message
/// naming the parameter, never its value. <c>uid_based_id</c> on a composition read is either form, so it is passed on as
/// text and the Application reads it.
/// </summary>
internal static class EhrRouteParameters
{
    public const string EhrId = "ehr_id";
    public const string VersionUid = "version_uid";
    public const string UidBasedId = "uid_based_id";
    public const string VersionedObjectUid = "versioned_object_uid";
    public const string ContributionUid = "contribution_uid";

    /// <summary>
    /// Reads a UUID in its canonical hyphenated form (<c>8-4-4-4-12</c> hexadecimal digits, either case), the form this
    /// server writes EHR ids and versioned object uids in; braces, parentheses and the undelimited form are refused, so
    /// one identifier has one spelling.
    /// </summary>
    public static OpenEhrResult<Guid> Uuid(string value, string name) =>
        Guid.TryParseExact(value, "D", out Guid uuid) ? uuid : new OpenEhrProblem.Invalid([$"{name} is not a UUID."]);

    /// <summary>Reads an OBJECT_VERSION_ID (<c>object_id::creating_system_id::version_tree_id</c>).</summary>
    public static OpenEhrResult<ObjectVersionId> Version(string value, string name) =>
        ObjectVersionId.TryParse(value, out ObjectVersionId? version)
            ? version
            : new OpenEhrProblem.Invalid([$"{name} is not a version uid (object_id::creating_system_id::version_tree_id)."]);
}
