// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// The meaning of each payload of a command as its first attempt decoded it: the digest of the decoded composition's
/// canonical JSON (<see cref="CanonicalSnapshot.Digest"/>), taken before planning and before the server's uid. A retry
/// decodes every original payload again under the template as it is then; a payload that now decodes to another
/// composition is refused with <see cref="SdtRefusals.ChangedMeaning"/> rather than committed with a meaning its client
/// did not send. Owned by one command, across its attempts, and used by it alone, one call at a time; not thread-safe.
/// </summary>
internal sealed class SdtMeanings(int payloads)
{
    private readonly byte[]?[] _first = new byte[payloads][];

    /// <summary>
    /// Records the meaning of the payload at <paramref name="index"/> on its first decode, and compares it with that on
    /// every later one: <see cref="OpenEhrProblem.AlreadyExists"/> with <see cref="SdtRefusals.ChangedMeaning"/> when they
    /// differ, otherwise null.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public OpenEhrProblem? Compare(int index, CanonicalSnapshot content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        byte[] meaning = content.Digest();
        cancellationToken.ThrowIfCancellationRequested();
        if (_first[index] is not { } first)
        {
            _first[index] = meaning;
            return null;
        }

        return meaning.AsSpan().SequenceEqual(first) ? null : new OpenEhrProblem.AlreadyExists(SdtRefusals.ChangedMeaning);
    }
}
