// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Checks the leaf constraints independently of object traversal and candidate assignment.</summary>
internal static class ConstraintValue
{
    private static readonly StringPatternCache StringPatterns = new(TryCompilePattern);

    public static bool InRange<T>(T value, Interval<T>? range) where T : struct, IComparable<T> =>
        range is null
        || ((range.Lower is not { } lower || value.CompareTo(lower) >= (range.LowerIncluded ? 0 : 1))
            && (range.Upper is not { } upper || value.CompareTo(upper) <= (range.UpperIncluded ? 0 : -1)));

    public static bool IsScalarType(object value, string expected, CObject constraint) =>
        expected.ToUpperInvariant() switch
        {
            "ANY" => value is string or int or long or float or double or bool or byte or char or Uri,
            "STRING" => value is string,
            "INTEGER" => value is int or long,
            "INTEGER64" => value is long,
            "REAL" => value is double,
            "DOUBLE" => value is double,
            "BOOLEAN" => value is bool,
            "CHARACTER" => value is char,
            "OCTET" => value is byte,
            "URI" => value is Uri,
            "DATE" or "DATE_TIME" or "TIME" or "DURATION" => constraint is CPrimitiveObject && value is string,
            _ => TemporalConstraint.IsNamedType(expected) && value is string,
        };

    public static (string Code, string Message)? Check(object value, CObject constraint, bool acceptPatternText = false) =>
        (constraint, value) switch
        {
            (CPrimitiveObject primitive, _) => CheckPrimitive(value, primitive.Item, acceptPatternText),
            (CCodePhrase { ReferenceSetUri: not null }, _) => Unsupported("Terminology reference sets require an external terminology service."),
            (CCodePhrase codes, RmCodePhrase code) => CheckCode(codes, code),
            (CDvQuantity quantity, DvQuantity dv) => CheckQuantity(quantity, dv),
            (CDvOrdinal ordinal, DvOrdinal dv) => CheckOrdinal(ordinal, dv),
            (CCodePhrase or CDvQuantity or CDvOrdinal, _) => Unsupported("The specialized constraint has an incompatible RM type."),
            (ConstraintRef, _) => Unsupported("External constraint references cannot be resolved."),
            (CComplexObject { Children.Count: > 0 }, _) when !RmTypeRegistry.TryGetByClrType(value.GetType(), out _) =>
                Unsupported("A scalar cannot have constrained RM attributes."),
            (CComplexObject complex, string lexical) when TemporalConstraint.IsNamedType(complex.RmTypeName) =>
                TemporalConstraint.CheckNamed(complex.RmTypeName, lexical),
            _ => null,
        };

    public static bool HasValidTemporalValue(object value) =>
        value switch
        {
            DvDate date => Iso8601Date.TryParse(date.Value, out _),
            DvDateTime dateTime => Iso8601DateTime.TryParse(dateTime.Value, out _),
            DvTime time => Iso8601Time.TryParse(time.Value, out _),
            DvDuration duration => Iso8601Duration.TryParse(duration.Value, out _),
            _ => true,
        };

    public static (string Code, string Message)? CheckSlot(ArchetypeSlot slot, string id)
    {
        var included = slot.Includes.Count == 0;
        var explicitlyIncluded = false;
        foreach (var assertion in slot.Includes)
        {
            if (!TrySlotMatch(assertion, id, out var match, out var catchAll))
            {
                return Unsupported("A slot inclusion is not a supported archetype_id/value match.");
            }

            included |= match;
            explicitlyIncluded |= match && !catchAll;
        }

        var excluded = false;
        foreach (var assertion in slot.Excludes)
        {
            if (!TrySlotMatch(assertion, id, out var match, out var catchAll))
            {
                return Unsupported("A slot exclusion is not a supported archetype_id/value match.");
            }

            // OPT exporters use an exclude-all assertion to close a specific include list.
            excluded |= match && !(catchAll && explicitlyIncluded);
        }

        return included && !excluded ? null : ("slot", "The archetype id is not permitted in this slot.");
    }

    private static bool TrySlotMatch(Assertion assertion, string id, out bool match, out bool catchAll)
    {
        match = false;
        catchAll = false;
        if (assertion.Variables.Count != 0 || assertion.Expression is not ExprBinaryOperator
            {
                OperatorCode: 2007,
                LeftOperand: ExprLeaf { ReferenceType: "attribute", ItemText: "archetype_id/value" or "/archetype_id/value" },
                RightOperand: ExprLeaf { ReferenceType: "constraint", ItemConstraint: CString constraint },
            })
        {
            return false;
        }

        var failure = CheckString(id, constraint);
        match = failure is null;
        catchAll = constraint.Pattern is null or ".*" && (constraint.List.Count == 0 || constraint.ListOpen is true);
        return failure?.Code != "unsupported-constraint";
    }

    private static (string Code, string Message)? CheckPrimitive(object value, CPrimitive constraint, bool acceptPatternText)
    {
        switch (constraint)
        {
            case CString text when value is string lexical:
                return CheckString(lexical, text, acceptPatternText);
            case CTemporal or CDuration when value is string lexical:
                return TemporalConstraint.Check(lexical, constraint);
            case CInteger integer when TryInteger(value, out var number) && IntegerMatches(number, integer):
            case CReal real when value is double realNumber && double.IsFinite(realNumber)
                && (real.List.Count == 0 || real.List.Contains(realNumber)) && InRange(realNumber, real.Range):
            case CBoolean boolean when value is bool flag && (flag ? boolean.TrueValid : boolean.FalseValid):
                return null;
            default:
                return ("primitive", "The value does not satisfy the primitive constraint.");
        }
    }

    private static bool TryInteger(object value, out long number)
    {
        number = value switch { long large => large, int small => small, _ => 0 };
        return value is long or int;
    }

    private static bool IntegerMatches(long value, CInteger constraint)
    {
        var range = constraint.Range;
        return (constraint.List.Count == 0 || (value is >= int.MinValue and <= int.MaxValue && constraint.List.Contains((int)value)))
            && (range?.Lower is not { } lower || (range.LowerIncluded ? value >= lower : value > lower))
            && (range?.Upper is not { } upper || (range.UpperIncluded ? value <= upper : value < upper));
    }

    private static (string Code, string Message)? CheckString(string value, CString constraint, bool acceptPatternText = false)
    {
        if (constraint.Pattern is { } pattern)
        {
            if (StringPatterns.Get(constraint) is not { } regex)
            {
                return Unsupported("The string constraint uses an invalid or unsupported regular expression.");
            }

            try
            {
                if (!(acceptPatternText && value == pattern) && !regex.IsMatch(value))
                {
                    return ("primitive", "The text does not match the required pattern.");
                }
            }
            catch (RegexMatchTimeoutException)
            {
                return Unsupported("The string constraint exceeded the regular expression match time limit.");
            }
        }

        return constraint.List.Count == 0 || constraint.ListOpen is true || IsListed(constraint.List, value)
            ? null : ("primitive", "The text is not in the permitted list.");
    }

    // A parsed list is indexed once; a list the caller supplied is read as supplied, so later changes to it count.
    private static bool IsListed(IReadOnlyList<string> list, string value) =>
        list is OrdinalStringList indexed ? indexed.ContainsOrdinal(value) : list.Contains(value, StringComparer.Ordinal);

    /// <summary>Compiles the whole-string matcher, or returns <see langword="null"/> when the syntax is invalid or unsupported.</summary>
    private static Regex? TryCompilePattern(string pattern)
    {
        var timeout = TimeSpan.FromMilliseconds(100);
        try
        {
            // The wrapper can make an invalid standalone pattern syntactically valid.
            _ = new Regex(pattern, RegexOptions.CultureInvariant, timeout);
            return new Regex(@"\A(?:" + pattern + @")\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, timeout);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static (string Code, string Message)? CheckCode(CCodePhrase constraint, RmCodePhrase value) =>
        !string.IsNullOrEmpty(value.CodeString)
        && !string.IsNullOrEmpty(value.TerminologyId?.Value)
        && (constraint.TerminologyId is null || constraint.TerminologyId == value.TerminologyId.Value)
        && (constraint.CodeList.Count == 0 || constraint.CodeList.Contains(value.CodeString, StringComparer.Ordinal))
            ? null : ("code-phrase", "The terminology or code is not permitted.");

    private static (string Code, string Message)? CheckQuantity(CDvQuantity constraint, DvQuantity value)
    {
        if (constraint.Property is not null && constraint.List.Count == 0)
        {
            return Unsupported("A quantity property without unit rows requires a units-to-property mapping.");
        }

        if (string.IsNullOrEmpty(value.Units) || !double.IsFinite(value.Magnitude)
            || (constraint.List.Count != 0 && !constraint.List.Any(item => QuantityMatches(item, value))))
        {
            return ("quantity", "The quantity units, magnitude or precision are not permitted together.");
        }

        return null;
    }

    private static bool QuantityMatches(CQuantityItem item, DvQuantity value) =>
        item.Units == value.Units
        && (item.UnitsSystem is null || item.UnitsSystem == value.UnitsSystem)
        && InRange(value.Magnitude, item.Magnitude)
        && (value.Precision is not { } precision || InRange(precision, item.Precision));

    private static (string Code, string Message)? CheckOrdinal(CDvOrdinal constraint, DvOrdinal value) =>
        value.Symbol?.DefiningCode is { } code
        && !string.IsNullOrEmpty(code.CodeString)
        && !string.IsNullOrEmpty(code.TerminologyId?.Value)
        && (constraint.List.Count == 0 || constraint.List.Any(item => item.Value == value.Value
            && item.Symbol.CodeString == code.CodeString && item.Symbol.TerminologyId == code.TerminologyId.Value))
            ? null : ("ordinal", "The ordinal value and symbol are not permitted together.");

    private static (string Code, string Message) Unsupported(string message) => ("unsupported-constraint", message);
}
