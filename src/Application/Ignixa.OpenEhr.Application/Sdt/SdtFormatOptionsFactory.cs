// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// Creates the <see cref="SdtFormatOptions"/> of one read or write of a simplified format. Reads and writes alike get the
/// operator's <see cref="SdtSettings.TerminologyRows"/> and a clock fixed at the attempt's captured instant, so every
/// time a format derives (a missing composition time, an event time, a history origin) is the same across the versions
/// of one contribution and across a retry of the attempt. Every operation, web template generations included
/// (<see cref="CreateWebTemplate"/>), gets the operator's <see cref="SdtSettings.MaxElapsedTime"/> measured on
/// <c>workClock</c>, the host's monotonic clock (not the fixed clinical clock); the caller adds the request's token to
/// each call's copy. Every limit not shared with other payloads is the <see cref="SdtFormatOptions"/> default. Thread-safe.
/// </summary>
/// <remarks>
/// One attempt that decodes <c>N</c> payloads (the compositions of one contribution) shares an aggregate budget of
/// 8,000,000 work units, 400,000 nodes, 64 Mi UTF-16 code units of text and 64 MiB of output (a written document, and the
/// canonical JSON a write takes of each decoded composition) between them, and the payloads are processed one after
/// another: each gets the lesser of the Sdt default and its <c>1/N</c> share of the aggregate, rounded down, so the
/// payloads together can never spend more than the aggregate. One payload keeps the defaults; two keep them for work,
/// nodes and text, whose aggregates are twice the defaults, and halve the output. There is no floor under a share: one
/// would let the payloads together pass the aggregate, and the transport's version count (500 by default) leaves each
/// payload 134,217 bytes of output at its most.
/// </remarks>
public sealed class SdtFormatOptionsFactory(SdtSettings settings, TimeProvider workClock)
{
    /// <summary>
    /// The most payloads one attempt may share its aggregate budget between: with more, a payload's node share would round
    /// down to zero, which no limit can be.
    /// </summary>
    public const int MaxPayloads = AggregateMaxNodes;

    private const int AggregateMaxWorkUnits = 8_000_000;
    private const int AggregateMaxNodes = 400_000;
    private const long AggregateMaxTextCharacters = 64L * 1024 * 1024;
    private const int AggregateMaxOutputBytes = 64 * 1024 * 1024;

    private readonly SdtSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly TimeProvider _workClock = workClock ?? throw new ArgumentNullException(nameof(workClock));

    /// <summary>
    /// Creates a factory whose operations measure the elapsed-time limit on <see cref="TimeProvider.System"/>: the
    /// constructor of earlier releases, kept for callers that construct the factory themselves.
    /// </summary>
    public SdtFormatOptionsFactory(SdtSettings settings)
        : this(settings, TimeProvider.System)
    {
    }

    /// <summary>
    /// Creates the options of one web template generation: the operator's <see cref="SdtSettings.MaxElapsedTime"/> measured
    /// on the host's clock, and the request's token; every other limit is the generator's default.
    /// </summary>
    /// <param name="cancellationToken">The request's token, observed on every charge of the generation.</param>
    public WebTemplateOptions CreateWebTemplate(CancellationToken cancellationToken) => new()
    {
        MaxElapsedTime = _settings.MaxElapsedTime,
        WorkClock = _workClock,
        CancellationToken = cancellationToken,
    };

    /// <summary>Creates the options of one read or write.</summary>
    /// <param name="capturedUtc">The instant the attempt captured; the options' clock reads it, as UTC, every time.</param>
    /// <param name="payloadCount">How many payloads the attempt decodes or encodes, which share the aggregate budget; 1 for a single composition.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="payloadCount"/> is not between 1 and <see cref="MaxPayloads"/>.</exception>
    public SdtFormatOptions Create(DateTimeOffset capturedUtc, int payloadCount = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(payloadCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payloadCount, MaxPayloads);
        var defaults = new SdtFormatOptions();
        return new SdtFormatOptions
        {
            Clock = new FixedTimeProvider(capturedUtc),
            TerminologyRows = _settings.TerminologyRows,
            MaxElapsedTime = _settings.MaxElapsedTime,
            WorkClock = _workClock,
            MaxWorkUnits = Math.Min(defaults.MaxWorkUnits, AggregateMaxWorkUnits / payloadCount),
            MaxNodes = Math.Min(defaults.MaxNodes, AggregateMaxNodes / payloadCount),
            MaxTextCharacters = Math.Min(defaults.MaxTextCharacters, AggregateMaxTextCharacters / payloadCount),
            MaxOutputBytes = Math.Min(defaults.MaxOutputBytes, AggregateMaxOutputBytes / payloadCount),
        };
    }
}
