// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class HmacSourceKeyDigesterTests
{
    private const string Endpoint = "https://fhir.example/r4";

    // The known vectors were computed independently of this code: HMAC-SHA256 over the length-prefixed (32-bit
    // big-endian byte count) UTF-8 parts "ignixa-openehr/purge-source-key/v1", the tenant in decimal, the endpoint, the
    // resource type and the logical id.
    private const string ObservationTenant1Key1 = "e17280ae5520e079a178eb2583f5d3976df8df296fa55c726b6f7ddd25ac6b86";
    private const string ObservationTenant2Key1 = "66e3245dca37a5ee5ce0fb9309e553897f8b3396602faeeaae434902f7c10f6c";
    private const string ObservationTenant1Key2 = "c72ca84f4812dfab5371093a41ac084843c61d7ad93abdf5a88243ec06c0b65f";
    private const string PatientTenant1Key1 = "b86ffbd4d75e2c7bff9554a2f1ccdab948dc02390906a9333e6884dbc08dc49c";

    private static readonly TenantId Tenant1 = new(1);
    private static readonly TenantId Tenant2 = new(2);
    private static readonly PurgeKey Key1 = new("k1", [.. Enumerable.Range(0, 32).Select(i => (byte)i)]);
    private static readonly PurgeKey Key2 = new("k2", [.. Enumerable.Range(32, 32).Select(i => (byte)i)]);
    private static readonly SourceResourceKey Observation = new(Endpoint, "Observation", "obs-1");

    [Fact]
    public void GivenAVersionKey_WhenItIsDigestedUnderAKeyId_ThenItIsTheKnownVersionVectorAndNeverTheResourceDigest()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));
        var version1 = new SourceVersionKey(Observation, "1");

        SourceKeyDigest digest = digester.Digest(Tenant1, version1, "k1");

        digest.ShouldBe(new SourceKeyDigest("k1", "45e89da6e78f787aa5ddd397bb23f795baf2f5eec7edc9bd93974bf4848bc9a8"));
        digester.Digest(Tenant1, new SourceVersionKey(Observation, "2"), "k1")
            .ShouldBe(new SourceKeyDigest("k1", "65d2ecaee0c4234addda40f5d385d8bd95b8045d6fd4f3dfbfff1ddee25a9729"));
        digest.ShouldNotBe(digester.Digest(Tenant1, Observation, "k1"));
        digester.Digest(Tenant2, version1, "k1").ShouldNotBe(digest);
    }

    [Fact]
    public void GivenAVersionKeyUnderAKeyNoLongerRetainedOrNullArguments_WhenDigested_ThenItThrows()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key2));
        var version1 = new SourceVersionKey(Observation, "1");

        Should.Throw<PurgeKeyUnavailableException>(() => digester.Digest(Tenant1, version1, "k1"));
        Should.Throw<ArgumentException>(() => digester.Digest(default, version1, "k2"));
        Should.Throw<ArgumentNullException>(() => digester.Digest(Tenant1, (SourceVersionKey)null!, "k2"));
        Should.Throw<ArgumentNullException>(() => digester.Digest(Tenant1, version1, null!));
    }

    [Fact]
    public void GivenAnotherKeyId_WhenAVersionKeyIsDigested_ThenItIsLabelledWithIt()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key2, Key1));

        digester.Digest(Tenant1, new SourceVersionKey(Observation, "1"), "k2").KeyId.ShouldBe("k2");
    }

    [Fact]
    public void GivenTheCurrentKey_WhenASourceKeyIsDigested_ThenItIsTheKnownVectorUnderThatKeyId()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));

        digester.Digest(Tenant1, Observation).ShouldBe(new SourceKeyDigest("k1", ObservationTenant1Key1));
        digester.Digest(Tenant1, new SourceResourceKey(Endpoint, "Patient", "p-\u00e9"))
            .ShouldBe(new SourceKeyDigest("k1", PatientTenant1Key1));
    }

    [Fact]
    public void GivenTwoTenants_WhenTheSameSourceKeyIsDigested_ThenTheDigestsDiffer()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));

        digester.Digest(Tenant2, Observation).ShouldBe(new SourceKeyDigest("k1", ObservationTenant2Key1));
    }

    [Fact]
    public void GivenPartsThatConcatenateAlike_WhenDigested_ThenTheDigestsDiffer()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));

        SourceKeyDigest[] digests =
        [
            digester.Digest(Tenant1, new SourceResourceKey("a", "bc", "x")),
            digester.Digest(Tenant1, new SourceResourceKey("ab", "c", "x")),
            digester.Digest(Tenant1, new SourceResourceKey("a", "b", "cx")),
            digester.Digest(new TenantId(11), new SourceResourceKey("1", "b", "c")),
            digester.Digest(Tenant1, new SourceResourceKey("11", "b", "c")),
        ];

        digests.Select(digest => digest.Hmac).Distinct(StringComparer.Ordinal).Count().ShouldBe(digests.Length);
    }

    [Fact]
    public void GivenTwoVersionsOfOneSourceResource_WhenTheirResourcesAreDigested_ThenTheVersionDoesNotEnterTheDigest()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));
        var first = new SourceVersionKey(Observation, "1");
        var second = new SourceVersionKey(new SourceResourceKey(Endpoint, "Observation", "obs-1"), "7");

        digester.Digest(Tenant1, first.Resource).ShouldBe(digester.Digest(Tenant1, second.Resource));
    }

    [Fact]
    public void GivenARotatedKey_WhenAnOldDigestIsMatched_ThenItMatchesUnderItsOwnRetainedKey()
    {
        SourceKeyDigest old = new HmacSourceKeyDigester(new Keys(Key1)).Digest(Tenant1, Observation);
        var rotated = new HmacSourceKeyDigester(new Keys(Key2, Key1));

        rotated.Digest(Tenant1, Observation).ShouldBe(new SourceKeyDigest("k2", ObservationTenant1Key2));
        rotated.Digest(Tenant1, Observation, "k1").ShouldBe(old);
        rotated.Matches(Tenant1, Observation, old).ShouldBeTrue();
        rotated.Matches(Tenant1, Observation, rotated.Digest(Tenant1, Observation)).ShouldBeTrue();
    }

    [Fact]
    public void GivenADigestOfAnotherSourceOrTenant_WhenMatched_ThenItDoesNotMatch()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));
        SourceKeyDigest digest = digester.Digest(Tenant1, Observation);

        digester.Matches(Tenant1, new SourceResourceKey(Endpoint, "Observation", "obs-2"), digest).ShouldBeFalse();
        digester.Matches(Tenant2, Observation, digest).ShouldBeFalse();
        digester.Matches(Tenant1, Observation, new SourceKeyDigest("k1", ObservationTenant1Key2)).ShouldBeFalse();
    }

    [Fact]
    public void GivenADigestUnderAKeyNoLongerRetained_WhenMatched_ThenItThrowsRatherThanAnsweringNo()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key2));

        Should.Throw<PurgeKeyUnavailableException>(() => digester.Matches(Tenant1, Observation, new SourceKeyDigest("k1", ObservationTenant1Key1)));
        Should.Throw<PurgeKeyUnavailableException>(() => digester.Digest(Tenant1, Observation, "k1"));
    }

    [Fact]
    public void GivenNoKeys_WhenAskedToDigest_ThenThereIsNoCurrentKeyIdAndItThrows()
    {
        var digester = new HmacSourceKeyDigester(NoPurgeKeys.Instance);

        digester.CurrentKeyId(Tenant1).ShouldBeNull();
        Should.Throw<PurgeKeyUnavailableException>(() => digester.Digest(Tenant1, Observation));
        new HmacSourceKeyDigester(new Keys(Key1)).CurrentKeyId(Tenant1).ShouldBe("k1");
    }

    [Fact]
    public void GivenAProviderThatAnswersAnotherKeyId_WhenAskedForARetainedKey_ThenItThrows()
    {
        var digester = new HmacSourceKeyDigester(new WrongKeys());

        Should.Throw<InvalidOperationException>(() => digester.Digest(Tenant1, Observation, "k1"));
    }

    [Fact]
    public void GivenTheDefaultTenantOrNullArguments_WhenUsed_ThenItThrows()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));
        SourceKeyDigest digest = digester.Digest(Tenant1, Observation);

        Should.Throw<ArgumentNullException>(() => new HmacSourceKeyDigester(null!));
        Should.Throw<ArgumentException>(() => digester.CurrentKeyId(default));
        Should.Throw<ArgumentException>(() => digester.Digest(default, Observation));
        Should.Throw<ArgumentException>(() => digester.Digest(default, Observation, "k1"));
        Should.Throw<ArgumentException>(() => digester.Matches(default, Observation, digest));
        Should.Throw<ArgumentNullException>(() => digester.Digest(Tenant1, null!));
        Should.Throw<ArgumentNullException>(() => digester.Digest(Tenant1, Observation, null!));
        Should.Throw<ArgumentNullException>(() => digester.Matches(Tenant1, null!, digest));
        Should.Throw<ArgumentNullException>(() => digester.Matches(Tenant1, Observation, null!));
    }

    [Fact]
    public void GivenKeyMaterial_WhenAPurgeKeyIsBuilt_ThenItCopiesItAndNeverPrintsIt()
    {
        byte[] material = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
        var key = new PurgeKey("k1", material);
        material[0] = 255;

        new HmacSourceKeyDigester(new Keys(key)).Digest(Tenant1, Observation).Hmac.ShouldBe(ObservationTenant1Key1);
        key.ToString().ShouldBe("PurgeKey k1");
        key.KeyId.ShouldBe("k1");
    }

    [Fact]
    public void GivenShortKeyMaterialOrAnInvalidKeyId_WhenAPurgeKeyIsBuilt_ThenItThrows()
    {
        Should.Throw<ArgumentException>(() => new PurgeKey("k1", new byte[PurgeKey.MinKeyBytes - 1]));
        Should.Throw<ArgumentException>(() => new PurgeKey("k 1", new byte[PurgeKey.MinKeyBytes]));
        Should.Throw<ArgumentException>(() => new PurgeKey(null!, new byte[PurgeKey.MinKeyBytes]));
        PurgeKey.MinKeyBytes.ShouldBe(32);
    }

    // Every tenant has the first key as its current key and every key as a retained one.
    private sealed class Keys(params PurgeKey[] keys) : IPurgeKeyProvider
    {
        public PurgeKey? GetCurrentKey(TenantId tenantId) => keys[0];

        public PurgeKey? FindKey(TenantId tenantId, string keyId) =>
            keys.FirstOrDefault(key => string.Equals(key.KeyId, keyId, StringComparison.Ordinal));
    }

    private sealed class WrongKeys : IPurgeKeyProvider
    {
        public PurgeKey? GetCurrentKey(TenantId tenantId) => Key2;

        public PurgeKey? FindKey(TenantId tenantId, string keyId) => Key2;
    }
}
