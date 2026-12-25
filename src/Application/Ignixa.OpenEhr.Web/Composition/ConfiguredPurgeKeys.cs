// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Security.Cryptography;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>The deployment-wide immutable purge key ring, read from protected configuration at startup.</summary>
internal sealed class ConfiguredPurgeKeys : IPurgeKeyProvider
{
    private const string CurrentKeyId = "CurrentKeyId";
    private const string Keys = "Keys";
    private const string Id = "Id";
    private const string Material = "Material";

    private readonly PurgeKey _current;
    private readonly FrozenDictionary<string, PurgeKey> _keys;

    private ConfiguredPurgeKeys(PurgeKey current, FrozenDictionary<string, PurgeKey> keys)
    {
        _current = current;
        _keys = keys;
    }

    internal int Count => _keys.Count;

    /// <inheritdoc />
    public PurgeKey GetCurrentKey(TenantId tenantId) => _current;

    /// <inheritdoc />
    public PurgeKey? FindKey(TenantId tenantId, string keyId) => _keys.GetValueOrDefault(keyId);

    internal static ConfiguredPurgeKeys? Read(IConfiguration configuration)
    {
        // Exists() misses a present empty object (for example, a JSON provider's explicit null-valued node).
        IConfigurationSection? section = configuration.GetSection("OpenEhr").GetChildren()
            .FirstOrDefault(child => child.Key.Equals("PurgeKeys", StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            return null;
        }

        if (section.Value is not null || !HasOnly(section, CurrentKeyId, Keys))
        {
            throw Invalid("Invalid structure; use only CurrentKeyId and Keys.");
        }

        string? currentId = section.GetSection(CurrentKeyId).ScalarValue();
        if (!PurgeKey.IsValidKeyId(currentId))
        {
            throw Invalid("CurrentKeyId must be a valid key ID.");
        }

        IConfigurationSection keySection = section.GetSection(Keys);
        IConfigurationSection[] entries = [.. keySection.GetChildren()];
        if (keySection.Value is not null || entries.Length == 0)
        {
            throw Invalid("Keys must be a nonempty indexed collection.");
        }

        Dictionary<string, PurgeKey> ring = new(StringComparer.Ordinal);
        foreach (IConfigurationSection entry in entries)
        {
            ReadEntry(entry, ring);
        }

        if (!ring.TryGetValue(currentId, out PurgeKey? current))
        {
            throw Invalid("CurrentKeyId must exactly match an entry in Keys.");
        }

        return new ConfiguredPurgeKeys(current, ring.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private static void ReadEntry(IConfigurationSection entry, Dictionary<string, PurgeKey> ring)
    {
        if (entry.Key.Length == 0 || !entry.Key.All(char.IsAsciiDigit))
        {
            throw Invalid("Keys must be indexed by decimal digits.");
        }

        IConfigurationSection id = entry.GetSection(Id);
        IConfigurationSection material = entry.GetSection(Material);
        if (entry.Value is not null || !HasOnly(entry, Id, Material) || id.GetChildren().Any() || material.GetChildren().Any())
        {
            throw Invalid("Key entries must contain only scalar Id and Material fields.");
        }

        string? keyId = id.Value;
        if (!PurgeKey.IsValidKeyId(keyId))
        {
            throw Invalid("Each entry must have a valid key ID.");
        }

        if (ring.ContainsKey(keyId))
        {
            throw Invalid("Keys must not contain duplicate IDs.");
        }

        ring.Add(keyId, Decode(keyId, material.Value));
    }

    private static PurgeKey Decode(string id, string? material)
    {
        const string failure = "Each entry's material must be Base64 encoding at least 32 bytes.";
        if (string.IsNullOrEmpty(material))
        {
            throw Invalid(failure);
        }

        byte[] decoded = new byte[material.Length / 4 * 3 + 3];
        try
        {
            if (!Convert.TryFromBase64String(material, decoded, out int bytesWritten) || bytesWritten < PurgeKey.MinKeyBytes)
            {
                throw Invalid(failure);
            }

            return new PurgeKey(id, decoded.AsSpan(0, bytesWritten));
        }
        finally
        {
            // PurgeKey owns its copy; even a failed conversion may have written part of the temporary buffer.
            CryptographicOperations.ZeroMemory(decoded);
        }
    }

    private static bool HasOnly(IConfigurationSection section, string first, string second) =>
        section.GetChildren().All(child => child.Key.Equals(first, StringComparison.OrdinalIgnoreCase)
            || child.Key.Equals(second, StringComparison.OrdinalIgnoreCase));

    private static InvalidOperationException Invalid(string reason) => new($"OpenEhr:PurgeKeys: {reason}");
}
