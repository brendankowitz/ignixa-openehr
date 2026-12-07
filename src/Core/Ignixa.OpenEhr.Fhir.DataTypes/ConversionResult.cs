// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>The outcome of one conversion: the value produced (if any), its fidelity and its issues.</summary>
/// <typeparam name="T">The produced value's type.</typeparam>
/// <remarks>
/// The constructor enforces the IG's fidelity rules, so every instance is consistent:
/// <see cref="Fidelity.Lossless"/> has a value and no issues; <see cref="Fidelity.Lossy"/> has a value and
/// at least one issue, none fatal; <see cref="Fidelity.Unmapped"/> has no value and at least one fatal issue.
/// </remarks>
public sealed class ConversionResult<T>
    where T : class
{
    /// <exception cref="ArgumentException">The value, fidelity and issues are inconsistent.</exception>
    public ConversionResult(T? value, Fidelity fidelity, IReadOnlyList<ConversionIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ConversionIssue[] copied = [.. issues];
        var hasFatal = copied.Any(i => i.Severity == ConversionIssueSeverity.Fatal);
        var consistent = fidelity switch
        {
            Fidelity.Lossless => value is not null && copied.Length == 0,
            Fidelity.Lossy => value is not null && copied.Length > 0 && !hasFatal,
            Fidelity.Unmapped => value is null && hasFatal,
            _ => throw new ArgumentOutOfRangeException(nameof(fidelity), fidelity, "Unknown fidelity."),
        };

        if (!consistent)
        {
            throw new ArgumentException(
                $"A {fidelity} result cannot have {(value is null ? "no value" : "a value")} with {copied.Length} issue(s) ({(hasFatal ? "some" : "none")} fatal).",
                nameof(fidelity));
        }

        Value = value;
        Fidelity = fidelity;
        Issues = copied;
    }

    /// <summary>The produced value; <see langword="null"/> exactly when <see cref="Fidelity"/> is <see cref="Fidelity.Unmapped"/>.</summary>
    public T? Value { get; }

    public Fidelity Fidelity { get; }

    /// <summary>The issues, in the order the converter found them.</summary>
    public IReadOnlyList<ConversionIssue> Issues { get; }
}
