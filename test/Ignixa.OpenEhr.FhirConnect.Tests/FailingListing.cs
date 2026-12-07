// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// A single-use directory listing that yields some entries and then throws, recording whether the caller disposed
/// it. It is its own enumerator, so a failure raised from <see cref="MoveNext"/> cannot be masked by an iterator's
/// own <c>finally</c>.
/// </summary>
internal sealed class FailingListing(IReadOnlyList<FileSystemInfo> before, Exception failure) : IEnumerable<FileSystemInfo>, IEnumerator<FileSystemInfo>
{
    private int _position = -1;

    public bool Disposed { get; private set; }

    public FileSystemInfo Current => before[_position];

    object IEnumerator.Current => Current;

    public IEnumerator<FileSystemInfo> GetEnumerator() => this;

    IEnumerator IEnumerable.GetEnumerator() => this;

    public bool MoveNext()
    {
        _position++;
        return _position < before.Count ? true : throw failure;
    }

    public void Reset() => throw new NotSupportedException();

    public void Dispose() => Disposed = true;
}
