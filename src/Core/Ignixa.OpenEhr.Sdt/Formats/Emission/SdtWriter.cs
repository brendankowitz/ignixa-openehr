// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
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
            return SdtJsonOutput.Write(emission, roots.TemplateRoot, shape, ledger);
        }
        catch (SdtRefusalException refusal)
        {
            throw new SdtWriteException(refusal.Issue);
        }
        catch (OpenEhrJsonException)
        {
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

        CheckGraph(composition, ledger);
        if (RmValidator.CheckMandatory(composition) is [var first, ..])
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

    /// <summary>
    /// Walks every RM object reachable through registered attributes with an explicit stack: each must be of a
    /// registered type (an unknown subclass would be lost), none may be its own ancestor (<c>cycle</c>) and none deeper
    /// than <see cref="SdtFormatOptions.MaxDepth"/>. Shared subgraphs are walked, and charged, once per path.
    /// </summary>
    private static void CheckGraph(Composition composition, SdtLedger ledger)
    {
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(object Value, int Depth, bool Exit)>();
        pending.Push((composition, 1, false));
        while (pending.TryPop(out (object Value, int Depth, bool Exit) current))
        {
            if (current.Exit)
            {
                active.Remove(current.Value);
                continue;
            }

            ledger.ChargeWork(1);
            if (current.Depth > ledger.Options.MaxDepth)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal: null);
            }

            if (!RmTypeRegistry.TryGetByClrType(current.Value.GetType(), out RmTypeInfo? info))
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null);
            }

            if (!active.Add(current.Value))
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Cycle, SdtIssueCodes.CycleMessage, ordinal: null);
            }

            pending.Push((current.Value, current.Depth, true));
            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                ledger.ChargeWork(1);
                if (attribute.Get(current.Value) is not { } member || IsLeaf(member))
                {
                    continue;
                }

                IEnumerable items = member switch
                {
                    IDictionary dictionary => dictionary.Values,
                    IEnumerable enumerable => enumerable,
                    _ => new[] { member },
                };
                foreach (object? item in items)
                {
                    ledger.ChargeWork(1);
                    if (item is not null && !IsLeaf(item))
                    {
                        pending.Push((item, current.Depth + 1, false));
                    }
                }
            }
        }
    }

    private static bool IsLeaf(object member) => member is string or byte[] || member.GetType().IsValueType;
}
