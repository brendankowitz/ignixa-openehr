// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The FHIRPath work of one conversion (<see cref="SourceLimits.MaxWork"/>), charged as it happens while a read runs:
/// each evaluated expression node and its results, and each child the evaluator visits, including the visits of a
/// comparison it makes without evaluating a node. Past the budget the charge throws, which stops the evaluator where it
/// is; the read then fails closed.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class SourceWork(CancellationToken cancellationToken)
{
    private long _spent;
    private bool _reading;

    /// <summary>Gets whether a read is running, so its work is charged.</summary>
    public bool Reading => _reading;

    /// <summary>Gets whether the budget is spent, so no later read runs.</summary>
    public bool Spent => _spent > SourceLimits.MaxWork;

    /// <summary>Runs <paramref name="read"/> with charging on. Navigation outside a read is the reader's own and is not charged.</summary>
    public T Read<T>(Func<T> read)
    {
        _reading = true;
        try
        {
            return read();
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>Charges <paramref name="steps"/> of the reader's own work outside a read (comparing subjects).</summary>
    /// <returns>False once the budget is spent: the work must not be done.</returns>
    public bool TrySpend(long steps)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _spent += steps;
        return !Spent;
    }

    /// <summary>Charges <paramref name="steps"/> during a read.</summary>
    /// <exception cref="InvalidOperationException">The budget is spent; the read stops.</exception>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public void Charge(long steps)
    {
        if (!_reading)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _spent += steps;
        if (Spent)
        {
            throw new InvalidOperationException("The FHIRPath work budget is spent.");
        }
    }
}
