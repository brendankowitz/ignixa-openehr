// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// The budget of one FLAT or STRUCTURED operation: work, staged nodes, text and keys, each debited before the work it
/// pays for and never credited back. Exhausting a counter refuses the operation with its limit code. Call-local and
/// not thread-safe; immutable <see cref="SdtContext"/> instances share it, so forking a context never restores credit.
/// </summary>
/// <remarks>
/// Every charge, zero units included, first checks the operation's tokens and, on the first charge and every 64th
/// charge (calls 1, 64, 128, …), the elapsed time since the ledger was created (<see cref="SdtFormatOptions.MaxElapsedTime"/>): a canceled token
/// throws <see cref="OperationCanceledException"/>, an expired one refuses with <c>work-limit</c> at <c>/</c>. One
/// ledger serves every phase of an operation, so neither the time nor the poll count restarts between phases.
/// </remarks>
internal sealed class SdtLedger
{
    private readonly WorkDeadline _deadline;
    private readonly TemplateValidationWorkBudget _patternBudget;
    private readonly CancellationToken _operationToken;

    /// <summary>Starts the budget of one operation, reading its start time from <see cref="SdtFormatOptions.WorkClock"/>.</summary>
    /// <param name="options">The limits, clock and the options token.</param>
    /// <param name="cancellationToken">The operation's own token, observed before the options token.</param>
    public SdtLedger(SdtFormatOptions options, CancellationToken cancellationToken = default)
    {
        Options = options;
        _operationToken = cancellationToken;
        _deadline = new WorkDeadline(options.WorkClock, options.MaxElapsedTime, options.CancellationToken, cancellationToken);
        // Only the pattern-time meter is used here; the SDT ledger still owns all work units.
        _patternBudget = new TemplateValidationWorkBudget(1, options.WorkClock, _deadline.RemainingAt);
    }

    /// <summary>Gets the options whose limits this ledger enforces.</summary>
    public SdtFormatOptions Options { get; }

    /// <summary>Gets the work units spent.</summary>
    public long Work { get; private set; }

    /// <summary>Gets the staged occurrences and RM objects created.</summary>
    public int Nodes { get; private set; }

    /// <summary>Gets the UTF-16 code units of decoded, copied and generated text.</summary>
    public long Text { get; private set; }

    /// <summary>Gets the physical property visits.</summary>
    public int Keys { get; private set; }

    /// <summary>Gets the logical leaf fields.</summary>
    public int Leaves { get; private set; }

    /// <summary>
    /// The extra units of scanning, hashing, comparing or copying <paramref name="length"/> code units or bytes:
    /// one per started KiB.
    /// </summary>
    public static long ScanUnits(long length) => (length + 1023) / 1024;

    /// <summary>Debits <paramref name="units"/> work units (<c>work-limit</c>); zero units still count as a charge.</summary>
    public void ChargeWork(long units, int? ordinal = null)
    {
        Tick();
        Debit(units, ordinal);
    }

    /// <summary>
    /// Debits the work of hashing or comparing <paramref name="key"/> in a lookup whose own unit the caller charges: one
    /// unit per whole KiB, so with the lookup's unit every started KiB is paid, and a key under 1 KiB adds nothing. The
    /// same request text (the composition language, a context short form) can be looked up once per occurrence or per
    /// listed item, and neither it nor template text has a length bound of its own short of the value limits.
    /// </summary>
    public void ChargeKey(string key) => ChargeWork(key.Length / 1024);

    /// <summary>Debits <paramref name="length"/> code units of text (<c>text-limit</c>) and the work of scanning them.</summary>
    public void ChargeText(long length, int? ordinal = null)
    {
        Tick();
        if (length > Options.MaxTextCharacters - Text)
        {
            throw Exceeded(SdtIssueCodes.TextLimit, ordinal);
        }

        Debit(ScanUnits(length), ordinal);
        Text += length;
    }

    /// <summary>Debits one staged occurrence or RM object (<c>node-limit</c>) and its work unit.</summary>
    public void ChargeNode(int? ordinal = null)
    {
        Tick();
        if (Nodes == Options.MaxNodes)
        {
            throw Exceeded(SdtIssueCodes.NodeLimit, ordinal);
        }

        Debit(1, ordinal);
        Nodes++;
    }

    /// <summary>Debits <paramref name="count"/> property visits (<c>key-limit</c>) before any of them is read.</summary>
    public void ChargeKeys(int count, int? ordinal = null)
    {
        Tick();
        if (count > Options.MaxKeys - Keys)
        {
            throw Exceeded(SdtIssueCodes.KeyLimit, ordinal);
        }

        Debit(count, ordinal);
        Keys += count;
    }

    /// <summary>Debits one logical leaf field (<c>key-limit</c>).</summary>
    public void ChargeLeaf(int ordinal)
    {
        Tick();
        if (Leaves == Options.MaxKeys)
        {
            throw Exceeded(SdtIssueCodes.KeyLimit, ordinal);
        }

        Leaves++;
    }

    /// <summary>
    /// Checks the tokens and the elapsed time whatever the number of charges: before an operation succeeds, and before
    /// a batch whose own steps are not charged.
    /// </summary>
    /// <exception cref="OperationCanceledException">A token is canceled.</exception>
    /// <exception cref="SdtRefusalException">The elapsed time reached <see cref="SdtFormatOptions.MaxElapsedTime"/> (<c>work-limit</c>).</exception>
    public void Poll()
    {
        if (_deadline.Poll())
        {
            throw Expired();
        }
    }

    /// <summary>
    /// Throws when a token is canceled: a refusal handler calls it so that a canceled operation is not answered with a
    /// refusal, whichever was raised first.
    /// </summary>
    /// <exception cref="OperationCanceledException">A token is canceled.</exception>
    public void ThrowIfCanceled() => _deadline.ThrowIfCanceled();

    /// <summary>Runs a constraint check against the operation's shared pattern allowance.</summary>
    public T CheckPattern<T>(Func<TemplateValidationWorkBudget, CancellationToken, T> check)
    {
        Poll();
        CancellationToken optionsToken = Options.CancellationToken;
        // A cache wait must be interruptible by either token, but callers see the original token, not the link.
        using var linked = _operationToken.CanBeCanceled && optionsToken.CanBeCanceled && _operationToken != optionsToken
            ? CancellationTokenSource.CreateLinkedTokenSource(_operationToken, optionsToken)
            : null;
        CancellationToken token = linked?.Token ?? (_operationToken.CanBeCanceled ? _operationToken : optionsToken);
        try
        {
            T result = check(_patternBudget, token);
            Poll();
            return result;
        }
        catch (TemplateValidationWorkBudget.PatternLimitExceededException)
        {
            // Cancellation racing expiry takes precedence over the work-limit refusal.
            ThrowIfCanceled();
            throw Expired();
        }
        catch (OperationCanceledException) when (linked is not null)
        {
            ThrowIfCanceled();
            throw;
        }
    }

    /// <summary>A refusal for exceeding the limit <paramref name="code"/>, at the document root.</summary>
    public static SdtRefusalException Exceeded(string code, int? ordinal, SdtSpan? span = null) =>
        new(new SdtIssue(SdtIssueCodes.RootPath, code, SdtIssueCodes.LimitMessage, SdtIssueSeverity.Error, SdtIssueKind.Limit, span, ordinal));

    // Expiry is the operation's, not a field's: no ordinal or span.
    private static SdtRefusalException Expired() => Exceeded(SdtIssueCodes.WorkLimit, ordinal: null);

    private void Tick()
    {
        if (_deadline.Charge())
        {
            throw Expired();
        }
    }

    private void Debit(long units, int? ordinal)
    {
        if (units > Options.MaxWorkUnits - Work)
        {
            throw Exceeded(SdtIssueCodes.WorkLimit, ordinal);
        }

        Work += units;
    }
}
