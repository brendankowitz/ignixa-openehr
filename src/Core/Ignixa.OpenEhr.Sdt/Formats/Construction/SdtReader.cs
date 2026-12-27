// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// The read pipeline of both shapes: stage the fields (shape reader, binding), resolve context, materialize the typed
/// composition and check its mandatory attributes. One ledger for the whole call; the first refusal of any stage is the
/// result and nothing built before it escapes.
/// </summary>
internal static class SdtReader
{
    public static SdtReadResult Read(JsonElement input, WebTemplate template, SdtFormatOptions? options, SdtShape shape)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (template.Source is null)
        {
            return new SdtReadResult(new SdtIssue(SdtIssueCodes.RootPath, SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, SdtIssueSeverity.Error));
        }

        SdtStagingResult staged = shape == SdtShape.Flat ? SdtStaging.Flat(input, template, options) : SdtStaging.Structured(input, template, options);
        if (!staged.IsSuccess)
        {
            return new SdtReadResult(staged.Issue);
        }

        try
        {
            SdtContextPlan plan = SdtContextResolver.Resolve(staged.Document, staged.Ledger);
            (Composition composition, var warnings) = SdtMaterializer.Materialize(staged.Document, plan, staged.Ledger);
            staged.Ledger.Poll();
            return new SdtReadResult(composition, warnings);
        }
        catch (SdtRefusalException refusal)
        {
            staged.Ledger.ThrowIfCanceled();
            return new SdtReadResult(refusal.Issue);
        }
    }
}
