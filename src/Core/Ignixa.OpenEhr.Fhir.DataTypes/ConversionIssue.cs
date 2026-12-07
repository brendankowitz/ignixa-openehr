// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>One piece of source information a conversion could not carry, or the reason it produced nothing.</summary>
public sealed record ConversionIssue
{
    /// <param name="path">
    /// The source field, in the IG ledger's style: an RM path such as <c>DV_QUANTITY.accuracy</c> for
    /// openEHR sources, or a FHIR element path such as <c>Quantity.comparator</c> for FHIR sources.
    /// </param>
    /// <param name="severity">Whether the issue prevented a value (<see cref="ConversionIssueSeverity.Fatal"/>).</param>
    /// <param name="ledgerRow">
    /// The IG mapping-ledger row as <c>{mapping id}#{row id}</c>, for example
    /// <c>dv-boolean-to-boolean#dv-boolean.value</c>; <see langword="null"/> when no ledger row covers the field.
    /// </param>
    /// <param name="message">Why the information was not carried.</param>
    public ConversionIssue(string path, ConversionIssueSeverity severity, string? ledgerRow, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Enum.IsDefined(severity))
        {
            throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown issue severity.");
        }

        if (ledgerRow is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ledgerRow);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Path = path;
        Severity = severity;
        LedgerRow = ledgerRow;
        Message = message;
    }

    public string Path { get; }

    public ConversionIssueSeverity Severity { get; }

    public string? LedgerRow { get; }

    public string Message { get; }
}
