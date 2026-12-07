// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>The outcome of one FHIR Connect conversion: the value produced (if any), its fidelity and every issue.</summary>
/// <typeparam name="T">The produced value's type (a FHIR Bundle as JSON for <see cref="FhirConnectEngine.ToFhir"/>).</typeparam>
/// <remarks>
/// The constructor enforces the result's invariants, so every instance is consistent: <see cref="Value"/> is null exactly
/// when an issue is <see cref="FhirConnectIssueSeverity.Fatal"/>, and then <see cref="Fidelity"/> is
/// <see cref="Fidelity.Unmapped"/>; <see cref="Fidelity.Lossless"/> exactly when there is no issue. With a value,
/// <see cref="Fidelity.Unmapped"/> means the converter could not represent a source value, or the writer refused a
/// converted value or primitive constant outright; the Bundle still contains the successful writes.
/// </remarks>
public sealed class FhirConnectResult<T>
    where T : class
{
    /// <exception cref="ArgumentException">The value, fidelity and issues are inconsistent.</exception>
    public FhirConnectResult(T? value, Fidelity fidelity, IReadOnlyList<FhirConnectIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        FhirConnectIssue[] copied = [.. issues];
        var hasFatal = copied.Any(issue => issue.Severity == FhirConnectIssueSeverity.Fatal);
        if (!Enum.IsDefined(fidelity))
        {
            throw new ArgumentOutOfRangeException(nameof(fidelity), fidelity, "Unknown fidelity.");
        }

        if ((value is null) != hasFatal || (hasFatal && fidelity != Fidelity.Unmapped) || ((fidelity == Fidelity.Lossless) != (copied.Length == 0)))
        {
            throw new ArgumentException(
                $"A {fidelity} result cannot have {(value is null ? "no value" : "a value")} with {copied.Length} issue(s) ({(hasFatal ? "some" : "none")} fatal).",
                nameof(fidelity));
        }

        Value = value;
        Fidelity = fidelity;
        Issues = copied;
    }

    /// <summary>Gets the produced value; null exactly when an issue is fatal.</summary>
    public T? Value { get; }

    /// <summary>Gets the worst fidelity of every contribution: each converted value, each refused write and each skipped mapping.</summary>
    public Fidelity Fidelity { get; }

    /// <summary>Gets the issues, in the order they were found.</summary>
    public IReadOnlyList<FhirConnectIssue> Issues { get; }
}
