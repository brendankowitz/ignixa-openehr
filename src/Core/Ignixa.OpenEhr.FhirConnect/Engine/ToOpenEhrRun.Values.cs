// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Values: the RM type a FHIR value converts to, its conversion (C-DT@1) and its staging.</summary>
internal sealed partial class ToOpenEhrRun
{
    private const string NullFlavourTarget = "NULL_FLAVOUR";
    private const string DataAbsentReasonMember = "dataAbsentReason";

    /// <summary>
    /// Converts the value of <paramref name="match"/> for <paramref name="target"/> and stages it as one group. The target
    /// takes a value when it is a leaf, a construction-context field, an ELEMENT (its <c>value</c>) or a point event (its
    /// <c>time</c>); for a leaf mapping anything else is <c>unsupported-construct</c> ("not a data value"), and with
    /// <c>followedBy</c> it is structure. A match without a value (a primitive with only metadata) maps nothing.
    /// </summary>
    private void WriteValue(MappingType? hint, OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin, bool isLeaf)
    {
        // With followedBy, structure (an event, a cluster, an item tree) is what the children write into, as the openEHR →
        // FHIR direction reads it; an ELEMENT, an explicit leaf (an event's /time) and a construction-context field still
        // take the match's value, and the children run as well.
        if (!isLeaf && target.Kind == OpenEhrTargetKind.Occurrence && !target.OwnerType!.Logical.Conforms("ELEMENT"))
        {
            return;
        }

        if (target.Managed is ManagedContextField.Composer or ManagedContextField.HealthCareFacility)
        {
            WriteParty(hint, target, match, frame, origin);
            return;
        }

        if (ValueLeaf(target, origin, out var notAValue) is not { } leaf)
        {
            if (notAValue is not null && isLeaf)
            {
                Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, notAValue + ", so nothing is mapped", match.Element, Fidelity.Unmapped);
            }

            return;
        }

        if (IsResource(match.Element))
        {
            if (isLeaf)
            {
                Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, "a whole resource is not a data value, so nothing is mapped", match.Element, Fidelity.Unmapped);
            }

            return;
        }

        if (ThroughIntervalEvent(leaf, origin) || _source.ValueOf(match.Element, origin) is not { } value)
        {
            return;
        }

        // Handed to the converter: consumed, its losses reported by the conversion itself.
        Consume(match.Element);
        if (Convert(value, hint, leaf, match.Element, origin, FhirConnectIssueCategory.SourceData) is { } converted)
        {
            Stage(origin, frame.Scope, Converted(leaf, converted, match.Element), SourceOf(match.Element));
        }
    }

    /// <summary>
    /// The data-absent-reason role of an ELEMENT (design sections 4 and 5). A converted-value mapping at an ELEMENT whose
    /// FHIR path ends in <c>value</c> and selected nothing (a complete read) reads the <c>dataAbsentReason</c> sibling of
    /// that absent <c>value[x]</c>, which R4 defines only where it says why that value is absent (an Observation and its
    /// components); the reason is converted to the ELEMENT's null flavour (the converter's null-flavour role) and staged in
    /// the occurrence the value would have taken. The holder of the value must be exactly one element whose R4 definition
    /// has that sibling; on any other element, or without a reason, nothing is read in its place and nothing is written.
    /// The data-absent-reason extension is not consulted.
    /// </summary>
    private void WriteDataAbsentReason(Mapping mapping, OpenEhrTarget target, InboundFrame frame, SourceReadOrigin origin)
    {
        if (mapping.Manual.Count != 0 || mapping.Reference is not null || mapping.SlotArchetype is not null || mapping.SlotContext is not null
            || mapping.With.Value is not null || mapping.Type == MappingType.None
            || ValueHolder(mapping.With.Fhir) is not { } holderPath || ValueElement(target, origin) is not { } element)
        {
            return;
        }

        IReadOnlyList<SourceMatch>? holders = holderPath.Length == 0 ? [new SourceMatch(frame.FhirRoot, frame.Trail)] : ReadForDispatch(holderPath, frame, origin, out _);
        if (holders is not [var holder] || _source.ChildTypes(FhirSource.DefinitionOf(holder.Element.Element), DataAbsentReasonMember).Count == 0
            || ReadForDispatch(DataAbsentReasonMember, frame with { FhirRoot = holder.Element, Trail = holder.Trail }, origin, out _) is not [var reason]
            || !_source.TrySpend(1, mapping.With.Fhir, origin)
            || !Holds(mapping.FhirCondition, reason, frame, frame.FhirRoot, origin)
            || ArchetypePathOf(element, "null_flavour") is not { } path
            || _plan.Resolve(path, origin with { OpenEhrPath = path.Text }) is not { } leaf
            || ThroughIntervalEvent(leaf, origin)
            || _source.ValueOf(reason.Element, origin) is not { } value)
        {
            return;
        }

        // Handed to the converter: consumed, its losses reported by the conversion itself.
        Consume(reason.Element);
        if (Convert(value, null, leaf, reason.Element, origin, FhirConnectIssueCategory.SourceData) is not { } converted)
        {
            return;
        }

        var scope = Drive(mapping, element, frame.Scope, ReadIdentity(origin, mapping.With.Fhir, frame), 0, origin);
        if (!ReferenceEquals(scope, frame.Scope))
        {
            _frameSources[scope.Identity] = SourceOf(reason.Element);
        }

        Stage(origin, scope, Converted(leaf, converted, reason.Element), SourceOf(reason.Element));
    }

    // The ELEMENT whose value a target denotes: the ELEMENT itself, or its explicit `value` member (the same write spelled
    // `…/items[atNNNN]/value`). Null for any other target, so no other leaf takes a data-absent reason.
    private OpenEhrTarget? ValueElement(OpenEhrTarget target, SourceReadOrigin origin)
    {
        if (target.Kind == OpenEhrTargetKind.Occurrence)
        {
            return target.OwnerType!.Logical.Conforms("ELEMENT") ? target : null;
        }

        return target.Kind == OpenEhrTargetKind.Leaf && target.LeafAttribute?.Name == "value" && target.OwnerType?.Logical.Conforms("ELEMENT") == true
            && Prefix(target.Path, target.Path.Segments.Length - 1) is { } owner
            ? _plan.Resolve(owner, origin with { OpenEhrPath = owner.Text })
            : null;
    }

    // The FHIRPath of the element holding the value[x] a path ending in `value` selects: empty for the current focus,
    // null for any other path.
    private static string? ValueHolder(string? fhirPath)
    {
        const string member = ".value";
        var text = fhirPath?.Trim();
        return text == "value" ? string.Empty
            : text is not null && text.Length > member.Length && text.EndsWith(member, StringComparison.Ordinal) ? text[..^member.Length]
            : null;
    }

    /// <summary>
    /// The leaf a value for <paramref name="target"/> is written to: the target itself when it is a leaf or a
    /// construction-context field (a party only through <c>WriteParty</c>, never as a constant or manual value), an ELEMENT's <c>value</c>,
    /// or a point event's <c>time</c>. Null otherwise; <paramref name="notAValue"/> then says why, unless resolving the
    /// member was itself reported.
    /// </summary>
    private OpenEhrTarget? ValueLeaf(OpenEhrTarget target, SourceReadOrigin origin, out string? notAValue)
    {
        notAValue = null;
        switch (target.Kind)
        {
            case OpenEhrTargetKind.Managed when target.Managed is ManagedContextField.Composer or ManagedContextField.HealthCareFacility:
                notAValue = "a party is converted only from a FHIR Reference resolved within the source, not from a constant or a manual item";
                return null;
            case OpenEhrTargetKind.Leaf or OpenEhrTargetKind.Managed:
                return target;
        }

        var type = target.OwnerType!.Logical;
        var member = type.Conforms("ELEMENT") ? "value" : type.Conforms("POINT_EVENT") ? "time" : null;
        if (member is null)
        {
            notAValue = type.Conforms("EVENT")
                ? $"a {type.RmName} needs a width and a math function that no FHIR value supplies, so it is not constructed"
                : $"a {type.RmName} is not a data value";
            return null;
        }

        return ArchetypePathOf(target, member) is { } path ? _plan.Resolve(path, origin with { OpenEhrPath = path.Text }) : null;
    }

    /// <summary>
    /// Converts <paramref name="value"/> to the RM type the leaf takes (see <see cref="ChooseType"/>). Each converter issue
    /// becomes a positioned <c>data-type</c> issue with its nested path and ledger row sanitized and its message replaced
    /// by a fixed category; a usable lossy value is returned for staging, an unmapped one is not. Its caller stages it
    /// as projectable (<see cref="OpenEhrWrite.Projectable"/>).
    /// </summary>
    /// <param name="valueCategory">
    /// Whose value it is, for its issues (F130): <see cref="FhirConnectIssueCategory.SourceData"/> for a value read from the
    /// source, <see cref="FhirConnectIssueCategory.Configuration"/> for a mapping's own <c>with.value</c> constant.
    /// </param>
    private object? Convert(FhirValue value, MappingType? hint, OpenEhrTarget leaf, SourceElement source, SourceReadOrigin origin, FhirConnectIssueCategory valueCategory)
    {
        var nullFlavour = leaf.LeafAttribute?.Name == "null_flavour" && leaf.OwnerType?.Logical.Conforms("ELEMENT") == true;
        string rmType;
        CObject? constraint = null;
        if (nullFlavour)
        {
            rmType = NullFlavourTarget;
        }
        else if (ChooseType(leaf, value.FhirType, hint, out var problem) is { } choice)
        {
            (rmType, constraint) = choice;
        }
        else
        {
            Report(origin, valueCategory, FhirConnectIssueCodes.AmbiguousType, problem!, source, Fidelity.Unmapped);
            return null;
        }

        var options = TerminologyOf(constraint) is { } terminology ? _options with { TemplateTerminologyId = terminology } : _options;
        var result = _converter.ToOpenEhr(value, rmType, options);
        foreach (var issue in result.Issues)
        {
            var fatal = issue.Severity == ConversionIssueSeverity.Fatal;
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, valueCategory, FhirConnectIssueCodes.DataType,
                $"the FHIR {value.FhirType} value {(fatal ? "cannot be converted to" : "loses information when converted to")} openEHR {rmType}",
                _source.DiagnosticPath(source), fatal ? Fidelity.Unmapped : Fidelity.Lossy, origin, dataTypeIssue: Redacted(issue, value.FhirType));
        }

        var converted = result.Fidelity == Fidelity.Unmapped ? null : nullFlavour && result.Value is NullFlavour flavour ? flavour.Value : result.Value;
        if (converted is null && !result.Issues.Any(issue => issue.Severity == ConversionIssueSeverity.Fatal))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, valueCategory, FhirConnectIssueCodes.DataType, $"the FHIR {value.FhirType} value cannot be converted to openEHR {rmType}",
                _source.DiagnosticPath(source), Fidelity.Unmapped, origin);
        }

        return converted;
    }

    // A converted value's write: admission projects it (DECISION p11-value-projection) and its issues name the source.
    private OpenEhrWrite Converted(OpenEhrTarget leaf, object converted, SourceElement source) =>
        new(leaf, converted) { Projectable = true, FhirPath = _source.DiagnosticPath(source) };

    /// <summary>
    /// The RM type a FHIR value converts to at a leaf, and the template alternative it selects. An explicit mapping
    /// <c>type</c> must accept the FHIR wire type (<c>ID</c> is a FHIR <c>id</c>, not an identifier generator). Then, among
    /// the RM types the template admits there (the RM attribute's own type when it declares none): the one admitted type;
    /// else the hint's RM type if admitted; else the first admitted type of the documented preference for the FHIR type
    /// (Quantity → DV_QUANTITY, Coding and CodeableConcept → DV_CODED_TEXT, string → DV_TEXT, dateTime → DV_DATE_TIME,
    /// Ratio → DV_PROPORTION, Identifier → DV_IDENTIFIER then DV_CODED_TEXT, ...). A tie or an incompatible hint is null:
    /// conversions are never tried speculatively until one works.
    /// </summary>
    private static (string RmType, CObject? Constraint)? ChooseType(OpenEhrTarget leaf, string fhirType, MappingType? hint, out string? problem)
    {
        problem = null;
        if (hint is { } explicitType && HintAccepts(explicitType) is { } accepted && !accepted.Contains(fhirType, StringComparer.Ordinal))
        {
            problem = $"the mapping type {explicitType} does not accept a FHIR {fhirType}, so nothing is mapped";
            return null;
        }

        List<(string RmType, CObject? Constraint)> admitted = leaf.LeafCandidates.IsEmpty
            ? [(leaf.RmTypeName, null)]
            : [.. leaf.LeafCandidates.Select(candidate => (candidate.RmTypeName, (CObject?)candidate)).DistinctBy(candidate => candidate.RmTypeName, StringComparer.Ordinal)];
        if (admitted.Count == 1)
        {
            return admitted[0];
        }

        string[] preferred = [.. (hint is { } h && HintRmType(h) is { } hinted ? [hinted] : Array.Empty<string>()), .. Preferred(fhirType)];
        foreach (var rmType in preferred)
        {
            if (admitted.FindIndex(candidate => candidate.RmType == rmType) is var index and >= 0)
            {
                return admitted[index];
            }
        }

        problem = $"no single openEHR type among {string.Join(", ", admitted.Select(candidate => candidate.RmType))} is chosen for a FHIR {fhirType}; add a mapping type, or constrain the template";
        return null;
    }

    // The FHIR wire types an explicit mapping type accepts; null for NONE (structural) and DOSAGE (rejected at load).
    private static string[]? HintAccepts(MappingType type) => type switch
    {
        MappingType.Quantity => ["Quantity", "SimpleQuantity", "Age", "Distance", "Duration", "Count", "MoneyQuantity"],
        MappingType.DateTime => ["dateTime", "instant", "date"],
        MappingType.CodeableConcept => ["CodeableConcept"],
        MappingType.Coding => ["Coding"],
        MappingType.String => ["string", "markdown"],
        MappingType.Id => ["id"],
        MappingType.Identifier => ["Identifier"],
        MappingType.Proportion => ["Ratio"],
        _ => null,
    };

    private static string? HintRmType(MappingType type) => type switch
    {
        MappingType.Quantity => "DV_QUANTITY",
        MappingType.DateTime => "DV_DATE_TIME",
        MappingType.CodeableConcept or MappingType.Coding => "DV_CODED_TEXT",
        MappingType.String => "DV_TEXT",
        MappingType.Identifier => "DV_IDENTIFIER",
        MappingType.Proportion => "DV_PROPORTION",
        _ => null,
    };

    private static string[] Preferred(string fhirType) => fhirType switch
    {
        "Quantity" or "SimpleQuantity" => ["DV_QUANTITY"],
        "Coding" or "CodeableConcept" => ["DV_CODED_TEXT"],
        "string" or "markdown" => ["DV_TEXT"],
        "dateTime" or "instant" => ["DV_DATE_TIME"],
        "date" => ["DV_DATE"],
        "time" => ["DV_TIME"],
        "boolean" => ["DV_BOOLEAN"],
        "Ratio" => ["DV_PROPORTION"],
        "Identifier" => ["DV_IDENTIFIER", "DV_CODED_TEXT"],
        _ => [],
    };

    // The terminology a coded constraint binds its defining code to: the coding context of the value, not proof of
    // membership. A C_CODE_REFERENCE supplies it too (design §2): a terminology:{id} reference names the terminology, and
    // a value-set reference is used as the template writes it, which the template validator matches and openFHIR emits.
    // An unrecognized reference supplies none, so no terminology is guessed.
    private static string? TerminologyOf(CObject? constraint) =>
        constraint?.Children.Where(attribute => attribute.RmAttributeName == "defining_code")
            .SelectMany(attribute => attribute.Children).OfType<CCodePhrase>()
            .Select(code => code.ReferenceSetUri is null ? code.TerminologyId : code.Reference is { } reference ? reference.IsValueSet ? reference.Text : reference.Name : null)
            .FirstOrDefault(terminology => !string.IsNullOrEmpty(terminology));

    /// <summary>
    /// Stages one write under <paramref name="scope"/>. A route through an <c>INTERVAL_EVENT</c> is reported as not
    /// constructible before staging (see <see cref="ThroughIntervalEvent"/>).
    /// </summary>
    /// <param name="source">The source resource of the value written (see <c>SourceOf</c>); it owns an event it creates when no frame does.</param>
    private bool Stage(SourceReadOrigin origin, OpenEhrScope scope, OpenEhrWrite write, SourceElement source)
    {
        if (ThroughIntervalEvent(write.Target, origin))
        {
            return false;
        }

        if (!_plan.Stage(origin with { OpenEhrPath = write.Target.Path.Text }, scope, [write]))
        {
            return false;
        }

        NoteEvents(write, scope, source, origin);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="target"/> lies below an <c>INTERVAL_EVENT</c>, which needs a width, a math function and
    /// period semantics that no FHIR value supplies, so it is never constructed: reported once per mapping position as
    /// configuration (F130). A value read from the source is checked before it is consumed, so it stays uncovered and its
    /// loss is reported apart (<c>unmapped-source</c>), never by the configuration diagnostic alone.
    /// </summary>
    private bool ThroughIntervalEvent(OpenEhrTarget target, SourceReadOrigin origin)
    {
        if (!target.Steps.Any(step => step.Type.Logical.Conforms("INTERVAL_EVENT")))
        {
            return false;
        }

        ReportOnce(origin with { OpenEhrPath = target.Path.Text }, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct,
            "an INTERVAL_EVENT needs a width, a math function and period semantics that no FHIR source supplies, so this occurrence is not constructed", null, Fidelity.Unmapped);
        return true;
    }

    /// <summary>
    /// The manual items of a mapping at one match. Each item replaces the ordinary converter: its own <c>fhirCondition</c>
    /// (with <c>$fhirRoot</c> at the mapping's match) dispatches it, and its openEHR entries are grouped into one typed
    /// atomic write for the mapping's target (an ELEMENT takes it as its <c>value</c>): a <c>DV_CODED_TEXT</c> from
    /// <c>value</c>, <c>defining_code[/code_string]</c> and <c>[defining_code/]terminology_id</c>, or a <c>DV_TEXT</c> from
    /// <c>value</c> or the whole (<c>$openehrRoot</c>). Its FHIR entries are never read as openEHR assignments, and an item
    /// without openEHR entries does nothing here. Any other entry is reported and the item writes nothing. For an absence
    /// (<paramref name="absence"/>) only an item under an explicit <c>empty</c> condition acts.
    /// </summary>
    private void WriteManual(Mapping mapping, OpenEhrTarget target, SourceMatch match, InboundFrame inner, SourceReadOrigin origin, bool absence)
    {
        foreach (var item in mapping.Manual)
        {
            if (item.Unidirectional == MappingDirection.OpenEhrToFhir)
            {
                continue;
            }

            // Each item dispatched is charged like a mapping occurrence; a spent budget stops the rest.
            var at = new SourceReadOrigin(mapping.Name, item.Location, origin.OpenEhrPath);
            if (!_source.TrySpend(1, null, at))
            {
                return;
            }

            if (item.OpenEhr.Count == 0)
            {
                if (item.Unidirectional == MappingDirection.FhirToOpenEhr && item.Value is not null)
                {
                    ReportOnce(at, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, $"manual item '{item.Name}' gives a value without an openEHR entry to write it to, so nothing is mapped", null, Fidelity.Unmapped);
                }

                continue;
            }

            if ((absence && mapping.FhirCondition is not { Operator: ConditionOperator.Empty } && item.FhirCondition is not { Operator: ConditionOperator.Empty })
                || !Holds(item.FhirCondition, match, inner, match.Element, at))
            {
                continue;
            }

            if (ValueLeaf(target, at, out var notAValue) is not { } leaf)
            {
                if (notAValue is not null)
                {
                    Report(at, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, notAValue + ", so the manual item writes nothing", match.Element, Fidelity.Unmapped);
                }

                continue;
            }

            if (ManualValue(item, at) is { } value)
            {
                Stage(at, inner.Scope, new OpenEhrWrite(leaf, value), SourceOf(match.Element));
            }
        }
    }

    // One typed value from a manual item's openEHR entries (see WriteManual); null when an entry cannot be lowered (reported).
    private DvText? ManualValue(ManualMapping item, SourceReadOrigin origin)
    {
        string? text = null;
        string? code = null;
        string? terminology = null;
        foreach (var entry in item.OpenEhr)
        {
            var path = ManualMember(entry.Path);
            string? problem = entry.Value is null ? "gives no value" : null;
            ref var slot = ref text;
            switch (path)
            {
                case "" or "value":
                    break;
                case "defining_code" or "defining_code/code_string" or "code_string":
                    slot = ref code;
                    break;
                case "terminology_id" or "defining_code/terminology_id" or "defining_code/terminology_id/value":
                    slot = ref terminology;
                    break;
                default:
                    problem ??= "names a member that is not part of a coded or plain text";
                    break;
            }

            if (problem is null && slot is not null && slot != entry.Value)
            {
                problem = "gives two different values for one member";
            }

            if (problem is not null)
            {
                ReportOnce(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, $"manual item '{item.Name}' {problem} at an openEHR entry, so it writes nothing", null, Fidelity.Unmapped);
                return null;
            }

            slot = entry.Value;
        }

        if (code is null && terminology is null)
        {
            return new DvText { Value = text };
        }

        if (code is null || terminology is null || text is null)
        {
            ReportOnce(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, $"manual item '{item.Name}' needs a text, a code and a terminology for a coded text, so it writes nothing", null, Fidelity.Unmapped);
            return null;
        }

        return new DvCodedText { Value = text, DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code } };
    }

    // A manual entry's member relative to the value: without a leading $openehrRoot (any case) or '/', and an ELEMENT's
    // value/ prefix (manual shorthand relative to a data value resolves inside value).
    private static string ManualMember(string path)
    {
        var member = path;
        if (member.StartsWith('$', StringComparison.Ordinal))
        {
            var end = member.IndexOf('/', StringComparison.Ordinal);
            var variable = end < 0 ? member : member[..end];
            member = string.Equals(variable, "$openehrRoot", StringComparison.OrdinalIgnoreCase) ? (end < 0 ? string.Empty : member[end..]) : "\0";
        }

        member = member.TrimStart('/');
        return member.StartsWith("value/", StringComparison.Ordinal) ? member["value/".Length..] : member;
    }

    /// <summary>
    /// A <c>with.value</c> constant. Inbound it is written to openEHR only when the mapping is explicitly
    /// <c>fhir-&gt;openehr</c>, as a FHIR <c>string</c> (<c>dateTime</c> or <c>id</c> under that mapping type) converted to
    /// the target like any value; otherwise it is the FHIR side's constant (openFHIR HelpersCreator.java:251-258 at
    /// 554a83b5) and nothing is inferred backwards from it.
    /// </summary>
    private void WriteConstant(Mapping mapping, string constant, OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin)
    {
        if (mapping.Unidirectional != MappingDirection.FhirToOpenEhr)
        {
            return;
        }

        if (ValueLeaf(target, origin, out var notAValue) is not { } leaf)
        {
            if (notAValue is not null)
            {
                Report(origin, FhirConnectIssueCategory.Configuration, FhirConnectIssueCodes.UnsupportedConstruct, notAValue + ", so the constant is not mapped", match.Element, Fidelity.Unmapped);
            }

            return;
        }

        var fhirType = mapping.Type switch
        {
            MappingType.DateTime => "dateTime",
            MappingType.Id => "id",
            _ => "string",
        };
        if (Convert(new FhirValue(fhirType, FhirVersion.R4, JsonValue.Create(constant), null), mapping.Type, leaf, match.Element, origin, FhirConnectIssueCategory.Configuration) is { } converted)
        {
            Stage(origin, frame.Scope, Converted(leaf, converted, match.Element), SourceOf(match.Element));
        }
    }

    /// <summary>
    /// The converter's issue with a fixed category in place of its message (it may quote the source value). Its nested
    /// path and ledger row are kept by provenance, not syntax: only from the engine's own C-DT converter
    /// (<see cref="DataTypeConverter"/>, whose paths are built of FHIR names and fixed members, and whose ledger rows are
    /// constants), and then only when they are built of names and indices (it spells an unknown extension's URL into a
    /// path). A caller-supplied converter's path and row are not shown: the FHIR type stands for the path. The converter
    /// keys an extension by its URL, so whatever follows the first <c>extension</c> step may be supplied text, whatever its
    /// shape (<c>1].foo[2</c> spells an index and a name): the path is cut after that step before it is checked.
    /// </summary>
    private ConversionIssue Redacted(ConversionIssue issue, string fhirType)
    {
        var trusted = _converter.GetType() == typeof(DataTypeConverter);
        return new(
            trusted && UpToFirstExtension(issue.Path) is var path && SafeName().IsMatch(path) ? path : fhirType,
            issue.Severity,
            trusted && issue.LedgerRow is { } row && SafeRow().IsMatch(row) ? row : null,
            issue.Severity == ConversionIssueSeverity.Fatal
                ? "The value was not converted (data-type converter, fatal)."
                : "Information at this field was not carried (data-type converter, warning).");
    }

    private static Paths.ArchetypePath? ArchetypePathOf(OpenEhrTarget target, string member) =>
        Paths.ArchetypePath.TryParse(target.Path.IsRoot ? "/" + member : target.Path.Text + "/" + member, out var path) ? path : null;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}(\[[0-9]{1,9}\])?(\.[A-Za-z_][A-Za-z0-9_]{0,63}(\[[0-9]{1,9}\])?){0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeName();

    [GeneratedRegex(@"^[A-Za-z0-9_.#\-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeRow();

    // The converter's path up to and including its first extension step; the rest may spell an extension's URL.
    private static string UpToFirstExtension(string path) =>
        ExtensionStep().Match(path) is { Success: true } step ? path[..(step.Index + step.Length)] : path;

    // An extension step: the whole name, at the start or after a dot, and followed by a key, a step or the end.
    [GeneratedRegex(@"(^|\.)extension(?=[\[.]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionStep();
}
