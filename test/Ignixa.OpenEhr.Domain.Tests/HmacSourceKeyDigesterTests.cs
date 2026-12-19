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

    // The known vectors were computed independently of this code: HMAC-SHA256 over the parts, each written as its UTF-16
    // code unit count (32-bit little-endian) followed by its UTF-16 code units (little-endian, unpaired surrogates kept):
    // "ignixa-openehr/purge-source-key/v1", the tenant in decimal, the endpoint, the resource type and the logical id; a
    // version digest has "ignixa-openehr/purge-source-version/v1" and the version id last.
    private const string ObservationTenant1Key1 = "d1f7efe65707b89577167521e6fb2c72926f01c0e01da125508ee71170b88a8c";
    private const string ObservationTenant2Key1 = "19a83e162af0652c1878aed2b256c18a495845d5ca95edf53ef6bece8503d290";
    private const string ObservationTenant1Key2 = "0389ef1d3ee31a83a566ce116e2a26f7798fe4a76368df5f442ebad2bccc3f9f";
    private const string PatientTenant1Key1 = "90910ac7a1c310fd7cbb946cba0bb2e770e26b6316e5817912aa7cf1ad2bb4d1";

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

        digest.ShouldBe(new SourceKeyDigest("k1", "596972bb918a2bc6e2dee0b4a96f4586cb57f01d4e0edb527cd1cb020e7031f7"));
        digester.Digest(Tenant1, new SourceVersionKey(Observation, "2"), "k1")
            .ShouldBe(new SourceKeyDigest("k1", "0c032909dda007e01908a02d57ea4249b69588863e04b7154c532b7ec5770ef2"));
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

    // Not attribute data: an unpaired surrogate does not survive the attribute's metadata encoding.
    [Fact]
    public void GivenIdsWithUnpairedSurrogates_WhenDigested_ThenTheyAreTheKnownVectorsAndDistinctFromOtherSurrogates()
    {
        var digester = new HmacSourceKeyDigester(new Keys(Key1));
        var resource = new SourceResourceKey(Endpoint, "Observation", "obs-\ud800");
        var version = new SourceVersionKey(resource, "v\udc00");

        digester.Digest(Tenant1, resource).Hmac.ShouldBe("c23e2ce70633f85c45d239b22e59db625b93e0365b924268360814461bf4d6c3");
        digester.Digest(Tenant1, version, "k1").Hmac.ShouldBe("36e9e1a43087d905e461f05d74ae6f3120da0f1521a8dc95683cd80a01755f78");

        // Each unpaired surrogate keeps its own code unit: nothing collapses to a replacement character.
        string[] ids = ["obs-\ud800", "obs-\udbff", "obs-\udc00", "obs-\ufffd", "obs-"];
        ids.Select(id => digester.Digest(Tenant1, new SourceResourceKey(Endpoint, "Observation", id)).Hmac)
            .Distinct(StringComparer.Ordinal).Count().ShouldBe(ids.Length);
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
