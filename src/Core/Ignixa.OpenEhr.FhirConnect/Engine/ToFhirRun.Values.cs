// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Writing values: converted data values (C-DT@1), null flavours and manual constants.</summary>
internal sealed partial class ToFhirRun
{
    /// <summary>True once the converter produced no value or the writer refused a value or primitive constant outright.</summary>
    public bool HasUnmappedValue { get; private set; }

    /// <summary>
    /// Converts the data value an openEHR match holds with the data-type converter and writes it. Each converter issue
    /// is carried as a <see cref="FhirConnectIssueCodes.DataType"/> issue (an unmapped value writes nothing). A match that
    /// is no data value is reported only for a leaf mapping; with <c>followedBy</c> it is structure, not a value.
    /// </summary>
    private bool WriteValue(Mapping mapping, RmSelection match, FhirPosition target, bool isLeaf)
    {
        var value = ValueOf(match, isLeaf, out var notAValue);
        if (value is null)
        {
            if (notAValue is not null && isLeaf)
            {
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, mapping.Location, notAValue + ", so nothing is written", target.PathText, match.Path.Text);
            }

            return !isLeaf && match.Node is not Element;
        }

        if (target is not WriterPosition position)
        {
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, mapping.Location, $"a value cannot be written at {target.PathText}", target.PathText, match.Path.Text);
            return false;
        }

        var allowed = position.Writer.ElementTypes(position.Target);
        if (value is NullFlavour nullFlavour)
        {
            return WriteNullFlavour(mapping, match, position, nullFlavour, allowed);
        }

        if (FhirTypeChoice.Choose(value, allowed, mapping.Type) is not { } fhirType)
        {
            Report(
                FhirConnectIssueSeverity.Warning,
                FhirConnectIssueCodes.AmbiguousType,
                mapping.Name,
                mapping.Location,
                $"no FHIR type can be chosen for a {FhirTypeChoice.RmTypeOf(value)} at a choice of {string.Join(", ", allowed.Select(type => type.Code))}; add ofType()/as() or a mapping type",
                position.PathText,
                match.Path.Text);
            return false;
        }

        return Convert(mapping, match, position, value, fhirType);
    }

    /// <summary>
    /// An ELEMENT with a null flavour: written as a data-absent reason only where the destination's role is one, decided by
    /// the element and not by its resolved type (a cast makes <c>value.ofType(CodeableConcept)</c> look fixed): a
    /// <c>dataAbsentReason</c> (a CodeableConcept) or an <c>extension</c>/<c>modifierExtension</c> (the data-absent-reason
    /// extension). Anywhere else it would turn absence into a value, so it is reported and nothing is written.
    /// </summary>
    private bool WriteNullFlavour(Mapping mapping, RmSelection match, WriterPosition position, NullFlavour nullFlavour, IReadOnlyList<FhirElementType> allowed)
    {
        var role = position.Writer.ElementName(position.Target);
        if (allowed is [{ Code: var type } only]
            && ((type == "CodeableConcept" && role == "dataAbsentReason") || (type == "Extension" && role is "extension" or "modifierExtension")))
        {
            return Convert(mapping, match, position, nullFlavour, only.Code);
        }

        Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.NullFlavour, mapping.Name, mapping.Location, "the ELEMENT has a null flavour instead of a value, and the target has no place for a data-absent reason, so nothing is written", position.PathText, match.Path.Text);
        return false;
    }

    private bool Convert(Mapping mapping, RmSelection match, WriterPosition position, object value, string fhirType)
    {
        var result = _converter.ToFhir(value, fhirType, _context.ConversionOptions);
        foreach (var issue in result.Issues)
        {
            var what = issue.Severity == ConversionIssueSeverity.Fatal ? "cannot be converted to" : "loses information when converted to";
            Report(
                FhirConnectIssueSeverity.Warning,
                FhirConnectIssueCodes.DataType,
                mapping.Name,
                mapping.Location,
                $"the {FhirTypeChoice.RmTypeOf(value)} value {what} FHIR {fhirType} ({issue.LedgerRow ?? issue.Path})",
                position.PathText,
                match.Path.Text,
                Redacted(issue));
        }

        if (result.Value is not { } converted || !position.Writer.SetValue(position.Target, fhirType, converted.Value, converted.PrimitiveElement)
            || (Issues.Guard is not null && !AllLabelsWritten(position.Target, converted.Value)))
        {
            HasUnmappedValue = true;
            return false;
        }

        return true;
    }

    // The writer accepts empty complex objects as no-ops. On a protected path these are not completed writes,
    // including an empty coding among otherwise valid labels in a whole-resource or whole-Meta import.
    private static bool AllLabelsWritten(FhirWriteTarget target, JsonNode value)
    {
        if (!HasContent(value))
        {
            return false;
        }

        var meta = target.Node.Parent is null ? value["meta"] : FhirTargetWriter.IsResourceMeta(target.Node) ? value : null;
        return meta?["security"] is not JsonArray labels || (labels.Count != 0 && labels.All(HasContent));

        static bool HasContent(JsonNode? node) => node switch
        {
            JsonObject obj => obj.Any(property => HasContent(property.Value)),
            JsonArray array => array.Any(HasContent),
            JsonValue scalar => !scalar.TryGetValue<string>(out var text) || !string.IsNullOrEmpty(text),
            _ => false,
        };
    }

    /// <summary>
    /// The converter's issue with its path, severity and ledger row, and a fixed category in place of its message: a
    /// converter message may quote the source value (a malformed date-time, a URI), and issues never carry clinical values.
    /// </summary>
    private static ConversionIssue Redacted(ConversionIssue issue) => new(
        issue.Path,
        issue.Severity,
        issue.LedgerRow,
        issue.Severity == ConversionIssueSeverity.Fatal
            ? "The value was not converted (data-type converter, fatal)."
            : "Information at this field was not carried (data-type converter, warning).");

    /// <summary>
    /// Writes the <c>fhir</c> constants of each manual item whose <c>openehrCondition</c> holds at the match. Inside a
    /// manual item <c>$openehrRoot</c> and <c>$fhirRoot</c> are the mapping's own match and target, and all its entries
    /// share the occurrences they create (one Coding for <c>system</c> and <c>code</c>).
    /// </summary>
    private void WriteManual(Mapping mapping, RmSelection match, MappingScope inner, SecurityGuard? pending)
    {
        var previous = Issues.Guard;
        var remaining = _security.RemainingItems(mapping);
        try
        {
            for (var i = 0; i < mapping.Manual.Count; i++)
            {
                var item = mapping.Manual[i];
                Issues.Guard = SecurityGuard.Bind(remaining[i], inner, pending);
                if (item.Unidirectional == MappingDirection.FhirToOpenEhr || item.Fhir.Count == 0
                    || !Holds(item.OpenEhrCondition, match, inner.Archetype, match, inner.Bindings, mapping.Name, inner.FhirRoot.PathText))
                {
                    continue;
                }

                var shared = new Dictionary<(WriteNode Parent, string Step), FhirWriteTarget>();
                var entries = _security.RemainingEntries(item);
                for (var j = 0; j < item.Fhir.Count; j++)
                {
                    Issues.Guard = SecurityGuard.Bind(entries[j] | remaining[i + 1], inner, pending);
                    WriteConstant(mapping, item, item.Fhir[j], match, inner, shared);
                }
            }
        }
        finally
        {
            Issues.Guard = previous;
        }
    }

    /// <summary>
    /// A <c>with.value</c> constant, openFHIR's manual FHIR value (core HelpersCreator.java:251-258 at 554a83b5): written
    /// at the mapping's target, converted to its primitive type, in place of the matched value.
    /// </summary>
    private void WriteWithValue(Mapping mapping, string constant, FhirPosition target, string openEhrPath)
    {
        if (target is WriterPosition position)
        {
            WritePrimitive(position, constant);
            return;
        }

        Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, mapping.Location, $"a with.value constant cannot be written at {target.PathText}", target.PathText, openEhrPath);
    }

    private void WriteConstant(Mapping mapping, ManualMapping item, ManualEntry entry, RmSelection match, MappingScope inner, Dictionary<(WriteNode Parent, string Step), FhirWriteTarget> shared)
    {
        if (entry.Value is null)
        {
            var path = entry.Path.StartsWith('$') ? entry.Path : inner.FhirRoot.PathText + "." + entry.Path;
            Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, item.Location, $"manual item '{item.Name}' gives no value for '{entry.Path}', so nothing is written", path, match.Path.Text);
            return;
        }

        switch (ResolveTarget(entry.Path, inner, mapping.Name, item.Location, match.Path.Text, shared))
        {
            case WriterPosition position:
                WritePrimitive(position, entry.Value);
                break;
            case BundlePosition bundle:
                Report(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnsupportedConstruct, mapping.Name, item.Location, $"a manual constant cannot be written at {bundle.PathText}", bundle.PathText, match.Path.Text);
                break;
        }
    }

    private void WritePrimitive(WriterPosition position, string value)
    {
        if (!position.Writer.SetPrimitive(position.Target, value))
        {
            HasUnmappedValue = true;
        }
    }

    /// <summary>
    /// The value an openEHR match holds: an ELEMENT's value (or its null flavour), a data value or CODE_PHRASE itself, an
    /// integer attribute, or, for a leaf mapping, a POINT_EVENT's time (with <c>followedBy</c> an event is the structure
    /// its children are read from, as openFHIR treats it: ToFhirMappingEngine.java isChildrenOnlyIteration). Null
    /// otherwise; <paramref name="notAValue"/> then says why, unless the match is an ELEMENT with neither value nor null
    /// flavour (no data).
    /// </summary>
    private static object? ValueOf(RmSelection match, bool isLeaf, out string? notAValue)
    {
        notAValue = null;
        switch (match.Node)
        {
            case Element element:
                return (object?)element.Value ?? (element.NullFlavour is { } nullFlavour ? new NullFlavour(nullFlavour) : null);
            case DataValue or CodePhrase or int:
                return match.Node;
        }

        if (RmTypeRegistry.TryGetByClrType(match.Node.GetType(), out var info) && info.Conforms("EVENT"))
        {
            if (!isLeaf)
            {
                return null;
            }

            if (info.Conforms("POINT_EVENT"))
            {
                return info.FindAttribute("time")!.Get(match.Node);
            }

            notAValue = $"a {match.RmTypeName} has no single FHIR value in v0.1 (only a POINT_EVENT's time is mapped)";
            return null;
        }

        notAValue = $"a {match.RmTypeName} is not a data value";
        return null;
    }
}
