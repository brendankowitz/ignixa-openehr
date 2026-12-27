// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// Reads a FLAT or STRUCTURED document into a <see cref="SdtStagedDocument"/>: the shape reader yields fields, the
/// binding visitor maps each to a web template occurrence and slot, and the staging driver groups them. The first
/// refusal stops the call. Stateless and thread-safe; all state is call-local.
/// </summary>
internal static class SdtStaging
{
    /// <summary>Stages a FLAT document.</summary>
    public static SdtStagingResult Flat(JsonElement input, WebTemplate template, SdtFormatOptions? options = null) =>
        Stage(input, template, options, SdtShape.Flat);

    /// <summary>Stages a STRUCTURED document.</summary>
    public static SdtStagingResult Structured(JsonElement input, WebTemplate template, SdtFormatOptions? options = null) =>
        Stage(input, template, options, SdtShape.Structured);

    private static SdtStagingResult Stage(JsonElement input, WebTemplate template, SdtFormatOptions? options, SdtShape shape)
    {
        ArgumentNullException.ThrowIfNull(template);
        var ledger = new SdtLedger(options ?? SdtFormatOptions.Default);
        var context = new SdtContext(template, shape, ledger);
        try
        {
            // The input is checked before any template work: an undefined element has no raw value to measure, and the
            // size bound must hold before the template is indexed.
            if (input.ValueKind == JsonValueKind.Undefined)
            {
                throw SdtRefusals.Shape(ordinal: null);
            }

            SdtJsonGuards.CheckInput(input, context);
            var driver = new SdtStagingDriver(context);
            IEnumerable<SdtField> fields = shape == SdtShape.Flat ? FlatFieldReader.Read(input, context) : StructuredFieldReader.Read(input, context);
            foreach (SdtField field in fields)
            {
                driver.Stage(field);
            }

            return new SdtStagingResult(driver.Complete(), ledger);
        }
        catch (SdtRefusalException refusal)
        {
            ledger.ThrowIfCanceled();
            return new SdtStagingResult(refusal.Issue, ledger);
        }
    }
}
