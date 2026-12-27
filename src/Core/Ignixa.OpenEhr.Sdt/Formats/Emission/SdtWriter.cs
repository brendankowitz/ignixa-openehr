// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Emission;

/// <summary>
/// The write pipeline of both shapes: admit the template's root spellings by the reader's rule, preflight the graph
/// (template identity, registered types, cycles, depth, mandatory attributes, an event composition's context), plan its
/// fields, and write them as FLAT or STRUCTURED into a buffer bounded by <see cref="SdtFormatOptions.MaxOutputBytes"/>
/// and <see cref="SdtFormatOptions.MaxInputBytes"/>.
/// Only a complete document is returned, as an independent value; any refusal throws <see cref="SdtWriteException"/>
/// and nothing is returned.
/// </summary>
internal static class SdtWriter
{
    private const string EventCategory = "433";

    public static JsonElement Write(Composition composition, WebTemplate template, SdtFormatOptions? options, SdtShape shape)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(template);
        var ledger = new SdtLedger(options ?? SdtFormatOptions.Default);
        try
        {
            // The reader's root rule, so that nothing is written that this template's reader refuses.
            SdtRootAdmission roots = SdtRootAdmission.Admit(template, ledger);
            Preflight(composition, template, ledger);
            SdtEmitter emission = SdtEmitter.Emit(composition, template, ledger);
            JsonElement written = SdtJsonOutput.Write(emission, roots.TemplateRoot, shape, ledger);
            ledger.Poll();
            return written;
        }
        catch (SdtRefusalException refusal)
        {
            ledger.ThrowIfCanceled();
            throw new SdtWriteException(refusal.Issue);
        }
        catch (OpenEhrJsonException)
        {
            ledger.ThrowIfCanceled();
            // A member with no canonical form (an unpaired surrogate, a non-finite real); its message may quote data.
            throw new SdtWriteException(new SdtIssue(SdtIssueCodes.RootPath, SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, SdtIssueSeverity.Error));
        }
    }

    /// <summary>Checks what must hold before any field is selected; each failure is a fixed refusal.</summary>
    private static void Preflight(Composition composition, WebTemplate template, SdtLedger ledger)
    {
        OperationalTemplate source = template.Source!; // admitted: SdtRootAdmission refuses a template without it
        if (composition.ArchetypeNodeId != source.Definition.ArchetypeId
            || composition.ArchetypeDetails?.ArchetypeId?.Value != source.Definition.ArchetypeId
            || composition.ArchetypeDetails?.TemplateId?.Value != source.TemplateId)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, ordinal: null);
        }

        SdtRmGraph.Check(composition, ledger, ledger.Options.MaxDepth, ordinal: null);

        // The validator is opaque: polled immediately before it starts and as soon as it returns.
        ledger.Poll();
        var findings = RmValidator.CheckMandatory(composition);
        ledger.Poll();
        if (findings is [var first, ..])
        {
            bool cardinality = first.Rule == RmValidationRules.Cardinality;
            throw SdtRefusals.Refuse(
                cardinality ? SdtIssueCodes.Cardinality : SdtIssueCodes.MissingRequired,
                cardinality ? SdtIssueCodes.CardinalityMessage : SdtIssueCodes.MissingRequiredMessage,
                ordinal: null,
                first.Path);
        }

        // Reading creates an event context for an event composition and where the template requires one, so a graph
        // without one has no field form that restores it (slice 4 ruling).
        bool requiresContext = composition.Category?.DefiningCode is { TerminologyId.Value: "openehr", CodeString: EventCategory }
            || template.Tree.Children.Any(child => child.Route is [{ Attribute: "context" }] && child.Min >= 1);
        if (composition.Context is null && requiresContext)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null, "/context");
        }
    }
}
