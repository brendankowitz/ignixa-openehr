// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// A thread-safe <see cref="IPurgeKeyProvider"/> with fixed, published test keys (never use them outside tests), the same
/// for every tenant, that a test can rotate (<see cref="Rotate"/>) and forget (<see cref="Forget"/>).
/// </summary>
public sealed class TestPurgeKeyProvider : IPurgeKeyProvider
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PurgeKey> _retained = new(StringComparer.Ordinal);
    private PurgeKey? _current;
    private PurgeKey? _alternate;

    /// <summary>Initializes a new instance of the <see cref="TestPurgeKeyProvider"/> class with <paramref name="current"/> as the current key.</summary>
    public TestPurgeKeyProvider(PurgeKey current)
    {
        Rotate(current);
    }

    /// <summary>Gets the first test key: id <c>test-key-1</c>, the bytes 1 to 32.</summary>
    public static PurgeKey FirstKey { get; } = new("test-key-1", [.. Enumerable.Range(1, 32).Select(i => (byte)i)]);

    /// <summary>Gets the second test key: id <c>test-key-2</c>, the bytes 101 to 132.</summary>
    public static PurgeKey SecondKey { get; } = new("test-key-2", [.. Enumerable.Range(101, 32).Select(i => (byte)i)]);

    /// <summary>Makes <paramref name="next"/> the current key and keeps every earlier key retained.</summary>
    public void Rotate(PurgeKey next)
    {
        ArgumentNullException.ThrowIfNull(next);
        lock (_gate)
        {
            _retained[next.KeyId] = next;
            _current = next;
        }
    }

    /// <summary>
    /// Makes each read of the current key alternate between the current key and <paramref name="other"/> (both retained),
    /// as a provider rotating its key while a purge runs would.
    /// </summary>
    public void AlternateWith(PurgeKey other)
    {
        ArgumentNullException.ThrowIfNull(other);
        lock (_gate)
        {
            _retained[other.KeyId] = other;
            _alternate = other;
        }
    }
    /// <summary>Drops the key <paramref name="keyId"/>: no longer retained, and no longer current if it was.</summary>
    public void Forget(string keyId)
    {
        lock (_gate)
        {
            _retained.Remove(keyId);
            if (_current is not null && string.Equals(_current.KeyId, keyId, StringComparison.Ordinal))
            {
                _current = null;
            }
        }
    }

    /// <inheritdoc />
    public PurgeKey? GetCurrentKey(TenantId tenantId)
    {
        lock (_gate)
        {
            PurgeKey? current = _current;
            if (_alternate is not null)
            {
                (_current, _alternate) = (_alternate, _current);
            }

            return current;
        }
    }

    /// <inheritdoc />
    public PurgeKey? FindKey(TenantId tenantId, string keyId)
    {
        lock (_gate)
        {
            return _retained.GetValueOrDefault(keyId);
        }
    }
}
