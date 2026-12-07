// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The stable ids carried in <see cref="RmValidationIssue.Rule"/>. Ids never change meaning; new rules get new ids.
/// </summary>
/// <remarks>
/// <see cref="RmValidator.CheckMandatory"/> reports only <see cref="Mandatory"/>, <see cref="Cardinality"/> and
/// <see cref="NullElement"/>; <see cref="RmValidator.Validate"/> reports every id. Rules other than the structural ones are
/// checked only on non-null values (a null mandatory value is a <see cref="Mandatory"/> issue only).
/// </remarks>
public static class RmValidationRules
{
    /// <summary>A mandatory attribute is null.</summary>
    public const string Mandatory = "mandatory";

    /// <summary>A container holds fewer non-null elements than its BMM cardinality lower bound.</summary>
    public const string Cardinality = "cardinality";

    /// <summary>A container element (or dictionary value) is null.</summary>
    public const string NullElement = "null_element";

    /// <summary>
    /// <c>DV_DATE.value</c> or an <c>Iso8601_date</c> attribute is not an openEHR ISO 8601 date (<c>YYYY</c>,
    /// <c>YYYY-MM</c>, <c>YYYY-MM-DD</c>, <c>YYYYMMDD</c>) of a real calendar day; see <see cref="Iso8601Date"/>.
    /// </summary>
    public const string Iso8601Date = "iso8601_date";

    /// <summary>
    /// <c>DV_TIME.value</c> or an <c>Iso8601_time</c> attribute is not an openEHR ISO 8601 time with an optional
    /// <c>Z</c>, <c>±hh</c>, <c>±hh:mm</c> or <c>±hhmm</c> zone; see <see cref="Iso8601Time"/>.
    /// </summary>
    public const string Iso8601Time = "iso8601_time";

    /// <summary>
    /// <c>DV_DATE_TIME.value</c> or an <c>Iso8601_date_time</c> attribute (<c>EVENT.time</c>'s value,
    /// <c>SERVICE_USE.start_time</c>, ...) is not an openEHR ISO 8601 date-time; see <see cref="Iso8601DateTime"/>.
    /// </summary>
    public const string Iso8601DateTime = "iso8601_date_time";

    /// <summary>
    /// <c>DV_DURATION.value</c> or an <c>Iso8601_duration</c> attribute is not an openEHR ISO 8601 duration; see
    /// <see cref="Iso8601Duration"/>.
    /// </summary>
    public const string Iso8601Duration = "iso8601_duration";
}
