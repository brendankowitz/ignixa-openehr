// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>The outcome of one FHIR Connect conversion: the value produced (if any), its fidelity and every issue.</summary>
/// <typeparam name="T">
/// The produced value's type: a FHIR Bundle as JSON for <see cref="FhirConnectEngine.ToFhir"/>, a <c>Composition</c> for
/// <c>FhirConnectEngine.ToOpenEhr</c>.
/// </typeparam>
/// <remarks>
/// Only an engine-level <see cref="FhirConnectIssueSeverity.Fatal"/> issue makes <see cref="Value"/> null.
/// A per-value <see cref="Fidelity.Unmapped"/> converter result (with a <see cref="ConversionIssueSeverity.Fatal"/>
/// issue), or a refused write of a converted value or constant, makes the overall fidelity
/// <see cref="Fidelity.Unmapped"/> but does not stop conversion. The engine reports a positioned warning without
/// the clinical value and returns the value with the successful writes. The converter's severity is preserved
/// in <see cref="FhirConnectIssue.DataTypeIssue"/>, and <see cref="FhirConnectIssue.Category"/> tells which issues
/// are configuration and which lost source data.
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

    /// <summary>Gets the produced value; null exactly when an engine-level issue is fatal.</summary>
    public T? Value { get; }

    /// <summary>Gets the worst fidelity of every contribution: each converted value, each refused write and each skipped mapping.</summary>
    public Fidelity Fidelity { get; }

    /// <summary>Gets the issues, in the order they were found.</summary>
    public IReadOnlyList<FhirConnectIssue> Issues { get; }

    /// <summary>Whether <c>ToOpenEhr</c> admitted a source whose identity may be reported. False for refused,
    /// unexamined or protected input, and for conversions in the other direction. Independent of <see cref="Value"/>.
    /// A true value does not imply complete admission. Individual entries may have been dropped;
    /// see <see cref="Issues"/>.</summary>
    public bool SourceAdmitted => SourceRoot is not null;

    /// <summary>The supplied root of an admitted <c>ToOpenEhr</c> source, or null if not admitted for reporting.</summary>
    public FhirSourceRoot? SourceRoot { get; internal init; }

    /// <summary>The single Patient name proved by an admitted source. Null when there is no such name,
    /// the evidence is unavailable or inconclusive, or the only id is private to a containing resource.</summary>
    public FhirSubjectIdentity? Subject { get; internal init; }
}
