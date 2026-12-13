// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Values: the RM type a FHIR value converts to, its conversion (C-DT@1) and its staging.</summary>
internal sealed partial class ToOpenEhrRun
{
    private const string NullFlavourTarget = "NULL_FLAVOUR";

    /// <summary>
    /// Converts the value of <paramref name="match"/> for <paramref name="target"/> and stages it as one group. The target
    /// takes a value when it is a leaf, a construction-context field, an ELEMENT (its <c>value</c>) or a point event (its
    /// <c>time</c>); for a leaf mapping anything else is <c>unsupported-construct</c> ("not a data value"), and with
    /// <c>followedBy</c> it is structure. A match without a value (a primitive with only metadata) maps nothing.
    /// </summary>
    private void WriteValue(MappingType? hint, OpenEhrTarget target, SourceMatch match, InboundFrame frame, SourceReadOrigin origin, bool isLeaf)
    {
        // With followedBy, only an ELEMENT still takes the match's value; an event or other structure is what the children
        // write into (as the openEHR → FHIR direction reads it).
        if (!isLeaf && (target.Kind != OpenEhrTargetKind.Occurrence || !target.OwnerType!.Logical.Conforms("ELEMENT")))
        {
            return;
        }

        if (ValueLeaf(target, origin, out var notAValue) is not { } leaf)
        {
            if (notAValue is not null && isLeaf)
            {
                Report(origin, FhirConnectIssueCodes.UnsupportedConstruct, notAValue + ", so nothing is mapped", match.Element, Fidelity.Unmapped);
            }

            return;
        }

        if (IsResource(match.Element))
        {
            if (isLeaf)
            {
                Report(origin, FhirConnectIssueCodes.UnsupportedConstruct, "a whole resource is not a data value, so nothing is mapped", match.Element, Fidelity.Unmapped);
            }

            return;
        }

        if (_source.ValueOf(match.Element) is not { } value)
        {
            return;
        }

        if (Convert(value, hint, leaf, match.Element, origin) is { } converted)
        {
            Stage(origin, frame.Scope, new OpenEhrWrite(leaf, converted), frame.Resource);
        }
    }

    /// <summary>
    /// The leaf a value for <paramref name="target"/> is written to: the target itself when it is a leaf or a
    /// construction-context field (a party is not converted in v0.1, so the caller's stays), an ELEMENT's <c>value</c>,
    /// or a point event's <c>time</c>. Null otherwise; <paramref name="notAValue"/> then says why, unless resolving the
    /// member was itself reported.
    /// </summary>
    private OpenEhrTarget? ValueLeaf(OpenEhrTarget target, SourceReadOrigin origin, out string? notAValue)
    {
        notAValue = null;
        switch (target.Kind)
        {
            case OpenEhrTargetKind.Managed when target.Managed is ManagedContextField.Composer or ManagedContextField.HealthCareFacility:
                notAValue = "a party is not converted from FHIR in v0.1 (the caller's construction context supplies it)";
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
    /// by a fixed category; a usable lossy value is returned and staged, an unmapped one is not.
    /// </summary>
    private object? Convert(FhirValue value, MappingType? hint, OpenEhrTarget leaf, SourceElement source, SourceReadOrigin origin)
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
            Report(origin, FhirConnectIssueCodes.AmbiguousType, problem!, source, Fidelity.Unmapped);
            return null;
        }

        var options = TerminologyOf(constraint) is { } terminology ? _options with { TemplateTerminologyId = terminology } : _options;
        var result = _converter.ToOpenEhr(value, rmType, options);
        foreach (var issue in result.Issues)
        {
            var fatal = issue.Severity == ConversionIssueSeverity.Fatal;
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.DataType,
                $"the FHIR {value.FhirType} value {(fatal ? "cannot be converted to" : "loses information when converted to")} openEHR {rmType}",
                _source.DiagnosticPath(source), fatal ? Fidelity.Unmapped : Fidelity.Lossy, origin, dataTypeIssue: Redacted(issue, value.FhirType));
        }

        var converted = result.Fidelity == Fidelity.Unmapped ? null : nullFlavour && result.Value is NullFlavour flavour ? flavour.Value : result.Value;
        if (converted is null && !result.Issues.Any(issue => issue.Severity == ConversionIssueSeverity.Fatal))
        {
            Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.DataType, $"the FHIR {value.FhirType} value cannot be converted to openEHR {rmType}",
                _source.DiagnosticPath(source), Fidelity.Unmapped, origin);
        }

        return converted;
    }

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

    // The terminology a coded constraint binds its defining code to: the coding context of the value, not proof of membership.
    private static string? TerminologyOf(CObject? constraint) =>
        constraint?.Children.Where(attribute => attribute.RmAttributeName == "defining_code")
            .SelectMany(attribute => attribute.Children).OfType<CCodePhrase>()
            .Select(code => code.TerminologyId).FirstOrDefault(terminology => !string.IsNullOrEmpty(terminology));

    /// <summary>
    /// Stages one write under <paramref name="scope"/>. A route through an <c>INTERVAL_EVENT</c> is reported as not
    /// constructible before staging: it needs a width, a math function and period semantics that no FHIR value supplies.
    /// </summary>
    private bool Stage(SourceReadOrigin origin, OpenEhrScope scope, OpenEhrWrite write, SourceElement resource)
    {
        if (write.Target.Steps.Any(step => step.Type.Logical.Conforms("INTERVAL_EVENT")))
        {
            ReportOnce(origin with { OpenEhrPath = write.Target.Path.Text }, FhirConnectIssueCodes.UnsupportedConstruct,
                "an INTERVAL_EVENT needs a width, a math function and period semantics that no FHIR source supplies, so this occurrence is not constructed", null, Fidelity.Unmapped);
            return false;
        }

        if (!_plan.Stage(origin with { OpenEhrPath = write.Target.Path.Text }, scope, [write]))
        {
            return false;
        }

        NoteEvents(write, scope, resource, origin);
        return true;
    }

    /// <summary>
    /// The converter's issue with a fixed category in place of its message (it may quote the source value) and its path
    /// and ledger row kept only when they are built of names and indices; otherwise the FHIR type stands for the path.
    /// </summary>
    private static ConversionIssue Redacted(ConversionIssue issue, string fhirType) => new(
        SafeName().IsMatch(issue.Path) ? issue.Path : fhirType,
        issue.Severity,
        issue.LedgerRow is { } row && SafeRow().IsMatch(row) ? row : null,
        issue.Severity == ConversionIssueSeverity.Fatal
            ? "The value was not converted (data-type converter, fatal)."
            : "Information at this field was not carried (data-type converter, warning).");

    private static Paths.ArchetypePath? ArchetypePathOf(OpenEhrTarget target, string member) =>
        Paths.ArchetypePath.TryParse(target.Path.IsRoot ? "/" + member : target.Path.Text + "/" + member, out var path) ? path : null;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}(\[[0-9]{1,9}\])?(\.[A-Za-z_][A-Za-z0-9_]{0,63}(\[[0-9]{1,9}\])?){0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeName();

    [GeneratedRegex(@"^[A-Za-z0-9_.#\-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeRow();
}
