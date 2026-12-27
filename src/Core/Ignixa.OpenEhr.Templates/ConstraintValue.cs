// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Numerics;
using Ignixa.OpenEhr.Rm;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Checks the leaf constraints independently of object traversal and candidate assignment.</summary>
internal static class ConstraintValue
{
    private static readonly StringPatternCache StringPatterns = new(StringPatternCache.Compile);

    /// <summary>Checks candidate text against a bare pattern using validation's gate, engines, and pattern allowance.</summary>
    /// <returns><see langword="null"/> for unsupported patterns; otherwise whether the whole value matches.</returns>
    /// <remarks>The caller owns any work-unit accounting and translation of the pattern limit to its own refusal.</remarks>
    internal static bool? MatchStringPattern(
        string pattern, string value, TemplateValidationWorkBudget patternBudget, CancellationToken cancellationToken = default) =>
        StringPatterns.Get(pattern, patternBudget, cancellationToken) is { } matchers
            ? StringPatterns.IsMatch(pattern, matchers, value, patternBudget, cancellationToken)
            : null;

    public static bool InRange<T>(T value, Interval<T>? range) where T : struct, IComparable<T> =>
        range is null
        || ((range.Lower is not { } lower || value.CompareTo(lower) >= (range.LowerIncluded ? 0 : 1))
            && (range.Upper is not { } upper || value.CompareTo(upper) <= (range.UpperIncluded ? 0 : -1)));

    public static bool IsScalarType(object value, string expected, CObject constraint) =>
        expected switch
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

    public static (string Code, string Message)? Check(
        object value, CObject constraint, Action<long> spendWork, bool acceptPatternText = false,
        Action<string>? observeOptText = null, TemplateValidationOptions? options = null,
        TemplateValidationWorkBudget? patternBudget = null, CancellationToken cancellationToken = default) =>
        (constraint, value) switch
        {
            (CPrimitiveObject primitive, _) => CheckPrimitive(
                value, primitive.Item, spendWork, acceptPatternText, observeOptText, patternBudget, cancellationToken),
            (CCodePhrase { ReferenceSetUri: not null } reference, RmCodePhrase code) => CheckReference(reference, code, spendWork, options),
            (CCodePhrase codes, RmCodePhrase code) => CheckCode(codes, code, spendWork),
            (CDvQuantity quantity, DvQuantity dv) => CheckQuantity(quantity, dv, spendWork),
            (CDvOrdinal ordinal, DvOrdinal dv) => CheckOrdinal(ordinal, dv, spendWork),
            (CCodePhrase or CDvQuantity or CDvOrdinal, _) => Unsupported("The specialized constraint has an incompatible RM type."),
            (ConstraintRef, _) => Unsupported("External constraint references cannot be resolved."),
            (CComplexObject { Children.Count: > 0 }, _) when !RmTypeRegistry.TryGetByClrType(value.GetType(), out _) =>
                Unsupported("A scalar cannot have constrained RM attributes."),
            (CComplexObject complex, string lexical) when TemporalConstraint.IsNamedType(complex.ValidationType.ScalarName) =>
                TemporalConstraint.CheckNamed(complex.ValidationType.ScalarName, lexical, spendWork),
            _ => null,
        };

    public static bool HasValidTemporalValue(object value, Action<long> spendWork)
    {
        var lexical = value switch
        {
            DvDate date => date.Value,
            DvDateTime dateTime => dateTime.Value,
            DvTime time => time.Value,
            DvDuration duration => duration.Value,
            _ => null,
        };
        if (lexical is not null)
        {
            spendWork(TextWork.Units(lexical));
        }

        return value switch
        {
            DvDate => Iso8601Date.TryParse(lexical, out _),
            DvDateTime => Iso8601DateTime.TryParse(lexical, out _),
            DvTime => Iso8601Time.TryParse(lexical, out _),
            DvDuration => Iso8601Duration.TryParse(lexical, out _),
            _ => true,
        };
    }

    /// <summary>
    /// Evaluates each slot assertion in turn, debiting one unit for every assertion examined through
    /// <paramref name="spendWork"/>.
    /// </summary>
    public static (string Code, string Message)? CheckSlot(
        ArchetypeSlot slot, string id, Action<long> spendWork, Action<string>? observeOptText = null,
        TemplateValidationWorkBudget? patternBudget = null, CancellationToken cancellationToken = default)
    {
        patternBudget ??= new TemplateValidationWorkBudget(1);
        var included = slot.Includes.Count == 0;
        var explicitlyIncluded = false;
        foreach (var assertion in slot.Includes)
        {
            spendWork(1);
            if (!TrySlotMatch(assertion, id, spendWork, observeOptText, patternBudget, cancellationToken, out var match, out var catchAll))
            {
                return Unsupported("A slot inclusion is not a supported archetype_id/value match.");
            }

            included |= match;
            explicitlyIncluded |= match && !catchAll;
        }

        var excluded = false;
        foreach (var assertion in slot.Excludes)
        {
            spendWork(1);
            if (!TrySlotMatch(assertion, id, spendWork, observeOptText, patternBudget, cancellationToken, out var match, out var catchAll))
            {
                return Unsupported("A slot exclusion is not a supported archetype_id/value match.");
            }

            // OPT exporters use an exclude-all assertion to close a specific include list.
            excluded |= match && !(catchAll && explicitlyIncluded);
        }

        return included && !excluded ? null : ("slot", "The archetype id is not permitted in this slot.");
    }

    private static bool TrySlotMatch(
        Assertion assertion, string id, Action<long> spendWork, Action<string>? observeOptText,
        TemplateValidationWorkBudget patternBudget, CancellationToken cancellationToken, out bool match, out bool catchAll)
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

        var failure = CheckString(id, constraint, spendWork, false, observeOptText, patternBudget, cancellationToken);
        match = failure is null;
        catchAll = constraint.Pattern is null or ".*" && (constraint.List.Count == 0 || constraint.ListOpen is true);
        return failure?.Code != "unsupported-constraint";
    }

    private static (string Code, string Message)? CheckPrimitive(
        object value, CPrimitive constraint, Action<long> spendWork, bool acceptPatternText, Action<string>? observeOptText,
        TemplateValidationWorkBudget? patternBudget, CancellationToken cancellationToken)
    {
        switch (constraint)
        {
            case CString text when value is string lexical:
                return CheckString(lexical, text, spendWork, acceptPatternText, observeOptText, patternBudget, cancellationToken);
            case CTemporal or CDuration when value is string lexical:
                return TemporalConstraint.Check(lexical, constraint, spendWork, observeOptText);
            case CInteger integer when TryInteger(value, out var number) && IntegerMatches(number, integer, spendWork):
            case CReal real when value is double realNumber && double.IsFinite(realNumber)
                && (real.List.Count == 0 || IsListed(real.List, realNumber, spendWork)) && InRange(realNumber, real.Range):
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

    private static bool IntegerMatches(long value, CInteger constraint, Action<long> spendWork)
    {
        var range = constraint.Range;
        return (constraint.List.Count == 0
                || (value is >= int.MinValue and <= int.MaxValue && IsListed(constraint.List, (int)value, spendWork)))
            && (range?.Lower is not { } lower || (range.LowerIncluded ? value >= lower : value > lower))
            && (range?.Upper is not { } upper || (range.UpperIncluded ? value <= upper : value < upper));
    }

    private static (string Code, string Message)? CheckString(
        string value, CString constraint, Action<long> spendWork, bool acceptPatternText,
        Action<string>? observeOptText, TemplateValidationWorkBudget? patternBudget, CancellationToken cancellationToken)
    {
        if (constraint.Pattern is { } pattern)
        {
            patternBudget ??= new TemplateValidationWorkBudget(1);
            if (StringPatterns.Get(pattern, patternBudget, cancellationToken, observeOptText) is not { } matchers)
            {
                return Unsupported("The string constraint uses an invalid or unsupported regular expression.");
            }

            if (!(acceptPatternText && TextWork.EqualsOrdinal(value, pattern, spendWork)))
            {
                spendWork(1 + TextWork.Units(value));
                if (!StringPatterns.IsMatch(pattern, matchers, value, patternBudget, cancellationToken))
                {
                    return ("primitive", "The text does not match the required pattern.");
                }
            }
        }

        return constraint.List.Count == 0 || constraint.ListOpen is true
            || IsListed(constraint.List, value, spendWork, TextWork.Units(value))
            ? null : ("primitive", "The text is not in the permitted list.");
    }

    /// <summary>
    /// Returns whether <paramref name="value"/> is an entry of <paramref name="list"/> by the entry type's default
    /// equality (ordinal for strings). A parsed list is indexed once, so the lookup needs no linear scan; a list the
    /// caller supplied is read as supplied, so later changes to it count, and each entry examined costs one unit.
    /// </summary>
    private static bool IsListed<T>(IReadOnlyList<T> list, T value, Action<long> spendWork, long textUnits = 0)
    {
        if (list is IndexedList<T> indexed)
        {
            if (textUnits != 0)
            {
                // Reserve the maximum binary-search comparisons before entering the runtime search.
                var probes = indexed.IsOrdered ? BitOperations.Log2((uint)indexed.Count) + 1 : 1;
                spendWork(textUnits * probes);
            }

            return indexed.ContainsMember(value);
        }

        var comparer = EqualityComparer<T>.Default;
        foreach (var entry in list)
        {
            spendWork(1 + textUnits);
            if (comparer.Equals(entry, value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Compiles the whole-string matcher, or returns <see langword="null"/> when the syntax is invalid or unsupported.</summary>
    private static (string Code, string Message)? CheckReference(
        CCodePhrase constraint, RmCodePhrase value, Action<long> spendWork, TemplateValidationOptions? options)
    {
        if (constraint.Reference is not { } reference)
        {
            return Unsupported("The code reference set has an unrecognized form.");
        }

        var codeReferences = options?.CodeReferenceMembership;
        if (reference.IsValueSet && codeReferences is null && options?.ValueSetMembershipPolicy != ValueSetMembershipPolicy.LexicalOnly)
        {
            return Unsupported("A membership provider is required to validate the code reference set.");
        }

        if (CheckCode(constraint, value, spendWork) is { } failure)
        {
            return failure;
        }

        // CheckCode has established that both strings are non-empty.
        var terminology = value.TerminologyId!.Value!;
        var code = value.CodeString!;
        if (!(TextWork.EqualsOrdinal(terminology, reference.Name, spendWork)
            || (reference.IsValueSet && TextWork.EqualsOrdinal(terminology, reference.Text, spendWork))))
        {
            return ("code-phrase", "The terminology does not match the code reference set.");
        }

        spendWork(TextWork.Units(code));
        if (!IsFhirCode(code))
        {
            return ("code-phrase", "The code is not a well-formed code.");
        }

        if (codeReferences is null)
        {
            return null;
        }

        // The host receives the reference and both instance strings, so their length is paid before the call.
        spendWork(1 + TextWork.Units(reference.Text) + TextWork.Units(terminology) + TextWork.Units(code));
        return codeReferences.Contains(reference, terminology, code) switch
        {
            CodeMembership.Member => null,
            CodeMembership.NotMember => ("code-phrase", "The code is not a member of the code reference set."),
            _ => Unsupported("The code reference set membership could not be determined."),
        };
    }

    // Mirrors the FHIR code grammar: no leading, trailing or repeated spaces; no whitespace other than U+0020.
    private static bool IsFhirCode(string code)
    {
        var previousSpace = true;
        foreach (var character in code)
        {
            if (character == ' ')
            {
                if (previousSpace)
                {
                    return false;
                }

                previousSpace = true;
            }
            else if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                return false;
            }
            else
            {
                previousSpace = false;
            }
        }

        return code.Length != 0 && !previousSpace;
    }

    private static (string Code, string Message)? CheckCode(CCodePhrase constraint, RmCodePhrase value, Action<long> spendWork) =>
        !string.IsNullOrEmpty(value.CodeString)
        && !string.IsNullOrEmpty(value.TerminologyId?.Value)
        && (constraint.TerminologyId is null || TextWork.EqualsOrdinal(value.TerminologyId.Value, constraint.TerminologyId, spendWork))
        && (constraint.CodeList.Count == 0 || IsListed(constraint.CodeList, value.CodeString, spendWork, TextWork.Units(value.CodeString)))
            ? null : ("code-phrase", "The terminology or code is not permitted.");

    private static (string Code, string Message)? CheckQuantity(CDvQuantity constraint, DvQuantity value, Action<long> spendWork)
    {
        if (constraint.Property is not null && constraint.List.Count == 0)
        {
            return Unsupported("A quantity property without unit rows requires a units-to-property mapping.");
        }

        if (string.IsNullOrEmpty(value.Units) || !double.IsFinite(value.Magnitude)
            || (constraint.List.Count != 0 && !AnyRowMatches(constraint.List, value, spendWork)))
        {
            return ("quantity", "The quantity units, magnitude or precision are not permitted together.");
        }

        return null;
    }

    // Rows are ranges, not exact members, so they cannot be indexed; each row examined costs one unit.
    private static bool AnyRowMatches(IReadOnlyList<CQuantityItem> rows, DvQuantity value, Action<long> spendWork)
    {
        foreach (var row in rows)
        {
            spendWork(1);
            if (QuantityMatches(row, value, spendWork))
            {
                return true;
            }
        }

        return false;
    }

    private static bool QuantityMatches(CQuantityItem item, DvQuantity value, Action<long> spendWork) =>
        TextWork.EqualsOrdinal(value.Units, item.Units, spendWork)
        && (item.UnitsSystem is null || TextWork.EqualsOrdinal(value.UnitsSystem, item.UnitsSystem, spendWork))
        && InRange(value.Magnitude, item.Magnitude)
        && (value.Precision is not { } precision || InRange(precision, item.Precision));

    private static (string Code, string Message)? CheckOrdinal(CDvOrdinal constraint, DvOrdinal value, Action<long> spendWork) =>
        value.Symbol?.DefiningCode is { } code
        && !string.IsNullOrEmpty(code.CodeString)
        && !string.IsNullOrEmpty(code.TerminologyId?.Value)
        && (constraint.List.Count == 0
            || IsListed(constraint.List, new Ordinal(value.Value, new CodePhrase(code.TerminologyId.Value, code.CodeString)), spendWork,
                TextWork.Units(code.TerminologyId.Value) + TextWork.Units(code.CodeString)))
            ? null : ("ordinal", "The ordinal value and symbol are not permitted together.");

    private static (string Code, string Message) Unsupported(string message) => ("unsupported-constraint", message);
}
