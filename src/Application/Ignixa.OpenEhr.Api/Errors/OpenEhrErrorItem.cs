// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>An error item in the spec's <c>DV_CODED_TEXT</c> shape.</summary>
public sealed record OpenEhrErrorItem
{
    private const string LocalTerminology = "local";

    private OpenEhrErrorItem(string value, OpenEhrErrorDefiningCode definingCode)
    {
        Value = value;
        DefiningCode = definingCode;
    }

    /// <summary>Gets the RM type name, always <c>DV_CODED_TEXT</c>.</summary>
    [JsonPropertyName("_type")]
    public string Type => "DV_CODED_TEXT";

    /// <summary>Gets the human-readable text.</summary>
    [JsonPropertyName("value")]
    public string Value { get; }

    /// <summary>Gets the code that identifies the error.</summary>
    [JsonPropertyName("defining_code")]
    public OpenEhrErrorDefiningCode DefiningCode { get; }

    /// <summary>Creates an item whose code belongs to the <c>local</c> terminology.</summary>
    public static OpenEhrErrorItem Local(string value, string codeString) =>
        new(value, new OpenEhrErrorDefiningCode(new OpenEhrTerminologyId(LocalTerminology), codeString));
}
