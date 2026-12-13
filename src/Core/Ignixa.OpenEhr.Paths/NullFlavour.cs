// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// The RM rules for <c>ELEMENT.null_flavour</c>: its code is one of the openEHR null flavours, and it excludes
/// <c>ELEMENT.value</c>. The code rule applies to the materialized flavour whether or not the template declares the attribute.
/// </summary>
internal static class NullFlavour
{
    public const string Attribute = "null_flavour";

    public const string ValueAttribute = "value";

    /// <summary>Whether <paramref name="attribute"/> of <paramref name="owner"/> is <c>ELEMENT.null_flavour</c>.</summary>
    public static bool Is(RmTypeInfo owner, RmAttributeInfo attribute) =>
        attribute.Name == Attribute && attribute.RmTypeName == "DV_CODED_TEXT" && owner.Conforms("ELEMENT");

    /// <summary>The attribute that cannot be populated together with <paramref name="attribute"/> on an ELEMENT, if any.</summary>
    public static string? Counterpart(RmTypeInfo owner, string attribute) =>
        owner.Conforms("ELEMENT") ? attribute switch
        {
            Attribute => ValueAttribute,
            ValueAttribute => Attribute,
            _ => null,
        } : null;

    /// <summary>
    /// Checks the defining code of <paramref name="flavour"/> and never echoes it. A missing defining code is left to
    /// the mandatory-attribute check.
    /// </summary>
    public static BuildFinding? Check(DvCodedText flavour, DiagnosticPath path)
    {
        if (flavour.DefiningCode is not { } phrase)
        {
            return null;
        }

        var code = path.Child("defining_code");
        if (phrase.TerminologyId?.Value != "openehr")
        {
            var terminology = code.Child("terminology_id");
            return new BuildFinding(phrase.TerminologyId is null ? terminology : terminology.Child("value"),
                "A null flavour must be coded in the 'openehr' terminology.");
        }

        // 253 unknown, 271 no information, 272 masked, 273 not applicable.
        return phrase.CodeString is "253" or "271" or "272" or "273"
            ? null
            : new BuildFinding(code.Child("code_string"), "The code is not an openEHR null flavour (253, 271, 272, 273).");
    }
}
