// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// The openEHR null flavours of <c>ELEMENT.null_flavour</c> (RM 1.1.0 Data Structures IM, ELEMENT; openEHR terminology
/// group "null flavours"): 253 unknown, 271 no information, 272 masked, 273 not applicable. A short restatement per
/// decision 1a (design section 11, option A; design section 3, ELEMENT row), not a copy of <c>Ignixa.OpenEhr.Paths</c>;
/// follow-up M1-F28 moves both onto one public helper. The list also lets a FLAT <c>_null_flavour|code</c> omit the
/// terminology and display, which the group determines.
/// </summary>
internal static class SdtNullFlavours
{
    private const string OpenEhr = "openehr";

    private static readonly (string Code, string Display)[] Flavours =
    [
        ("253", "unknown"),
        ("271", "no information"),
        ("272", "masked"),
        ("273", "not applicable"),
    ];

    /// <summary>
    /// Gets a node whose coded input lists the flavours in the openEHR terminology with their English rubrics, so the
    /// coded-text descriptor derives an omitted terminology or display exactly as for a template-listed code.
    /// </summary>
    public static WebTemplateNode Node { get; } = new("null_flavour", "DV_CODED_TEXT", string.Empty, 0, 1)
    {
        Inputs =
        [
            new WebTemplateInput(WebTemplateInputType.CodedText)
            {
                Suffix = "code",
                Terminology = OpenEhr,
                List = [.. Flavours.Select(flavour => new WebTemplateInputValue(flavour.Code)
                {
                    Label = flavour.Display,
                    LocalizedLabels = new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = flavour.Display },
                })],
            },
        ],
    };

    /// <summary>True when <paramref name="flavour"/> is coded in the openEHR terminology with one of the four flavour codes.</summary>
    public static bool IsFlavour(DvCodedText flavour) =>
        flavour.DefiningCode is { TerminologyId.Value: OpenEhr, CodeString: var code } && Flavours.Any(known => known.Code == code);
}
