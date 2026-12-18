// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class PurgeValueTypesTests
{
    private static readonly TenantId Tenant = new(1);
    private static readonly Guid EhrId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Stamp = new(2026, 12, 18, 1, 2, 3, 456, TimeSpan.Zero);
    private static readonly PurgeAudit Audit = new("admin-1", PurgeReason.GdprErasure);
    private static readonly SourceKeyDigest DigestA = new("k1", new string('a', 64));
    private static readonly SourceKeyDigest DigestB = new("k1", new string('b', 64));

    [Fact]
    public void GivenAnEhrTarget_WhenBuilt_ThenItIsTheEhr()
    {
        PurgeTarget.Ehr(EhrId).ShouldBe(new PurgeTarget(EhrId, null));
        PurgeTarget.Ehr(EhrId).IsEhr.ShouldBeTrue();
    }

    [Fact]
    public void GivenACompositionTarget_WhenBuilt_ThenItNamesTheCompositionInTheEhr()
    {
        var uid = Guid.NewGuid();

        PurgeTarget target = PurgeTarget.Composition(EhrId, uid);

        target.ShouldBe(new PurgeTarget(EhrId, uid));
        target.IsEhr.ShouldBeFalse();
    }

    [Theory]
    [InlineData("a")]
    [InlineData("user@example.org")]
    [InlineData(" spaced actor ")]
    [InlineData("\u00e9l\u00e8ve \ud83d\ude00")]
    public void GivenAValidActorId_WhenTheAuditIsBuilt_ThenItKeepsTheActorAndReason(string actorId)
    {
        var audit = new PurgeAudit(actorId, PurgeReason.AdministrativeCorrection);

        PurgeAudit.IsValidActorId(actorId).ShouldBeTrue();
        audit.ActorId.ShouldBe(actorId);
        audit.Reason.ShouldBe(PurgeReason.AdministrativeCorrection);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("admin\n1")]
    [InlineData("admin\u00001")]
    [InlineData("admin\u007f")]
    public void GivenAnInvalidActorId_WhenTheAuditIsBuilt_ThenItThrows(string actorId)
    {
        PurgeAudit.IsValidActorId(actorId).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new PurgeAudit(actorId, PurgeReason.GdprErasure));
    }

    // Not attribute data: an unpaired surrogate does not survive the attribute's metadata encoding.
    [Fact]
    public void GivenAnActorIdWithAnUnpairedSurrogate_WhenTheAuditIsBuilt_ThenItThrows()
    {
        foreach (string actorId in (string[])["admin\ud800", "\udc00admin", "a\ude00\ud83d"])
        {
            PurgeAudit.IsValidActorId(actorId).ShouldBeFalse(actorId.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Should.Throw<ArgumentException>(() => new PurgeAudit(actorId, PurgeReason.GdprErasure));
        }
    }

    [Fact]
    public void GivenAnActorIdAtAndOverTheBound_WhenChecked_ThenOnlyTheBoundIsValid()
    {
        PurgeAudit.IsValidActorId(new string('x', PurgeAudit.MaxActorIdLength)).ShouldBeTrue();
        PurgeAudit.IsValidActorId(new string('x', PurgeAudit.MaxActorIdLength + 1)).ShouldBeFalse();
        PurgeAudit.MaxActorIdLength.ShouldBe(256);
    }

    [Fact]
    public void GivenANullActorId_WhenChecked_ThenItIsInvalid()
    {
        PurgeAudit.IsValidActorId(null).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new PurgeAudit(null!, PurgeReason.GdprErasure));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    public void GivenAnUndefinedReason_WhenTheAuditIsBuilt_ThenItThrows(int reason)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new PurgeAudit("admin-1", (PurgeReason)reason));
    }

    [Fact]
    public void GivenTheReasons_WhenRead_ThenTheirCodesAreFixed()
    {
        ((int)PurgeReason.GdprErasure).ShouldBe(1);
        ((int)PurgeReason.AdministrativeCorrection).ShouldBe(2);
    }

    [Theory]
    [InlineData("k1")]
    [InlineData("prod.2026-12_a:b")]
    public void GivenAValidKeyIdAndHmac_WhenADigestIsBuilt_ThenItKeepsThem(string keyId)
    {
        string hmac = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        var digest = new SourceKeyDigest(keyId, hmac);

        digest.KeyId.ShouldBe(keyId);
        digest.Hmac.ShouldBe(hmac);
    }

    [Theory]
    [InlineData("")]
    [InlineData("k 1")]
    [InlineData("k/1")]
    [InlineData("k\u00e91")]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234")]
    public void GivenAnInvalidKeyId_WhenADigestIsBuilt_ThenItThrows(string keyId)
    {
        PurgeKey.IsValidKeyId(keyId).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new SourceKeyDigest(keyId, new string('a', 64)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    public void GivenAnHmacThatIsNotSixtyFourLowerCaseHexDigits_WhenADigestIsBuilt_ThenItThrows(string hmac)
    {
        Should.Throw<ArgumentException>(() => new SourceKeyDigest("k1", hmac));
    }

    [Fact]
    public void GivenNullParts_WhenADigestIsBuilt_ThenItThrows()
    {
        Should.Throw<ArgumentException>(() => new SourceKeyDigest(null!, new string('a', 64)));
        Should.Throw<ArgumentException>(() => new SourceKeyDigest("k1", null!));
    }

    [Fact]
    public void GivenSourceKeysOutOfOrderWithADuplicate_WhenATombstoneIsBuilt_ThenTheyAreDistinctAndOrderedAndACopy()
    {
        var other = new SourceKeyDigest("k0", new string('c', 64));
        List<SourceKeyDigest> keys = [DigestB, DigestA, other, new SourceKeyDigest("k1", new string('a', 64))];

        var tombstone = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, keys);
        keys.Clear();

        tombstone.SourceKeys.ShouldBe([other, DigestA, DigestB]);
        Should.Throw<NotSupportedException>(() => ((IList<SourceKeyDigest>)tombstone.SourceKeys).Add(DigestA));
    }

    [Fact]
    public void GivenVersionDigests_WhenATombstoneIsBuilt_ThenTheyAreKeptApartDistinctOrderedAndCompared()
    {
        var plain = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA]);
        var withVersions = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA], [DigestB, DigestA, DigestB]);

        plain.SourceVersionKeys.ShouldBeEmpty();
        withVersions.SourceKeys.ShouldBe([DigestA]);
        withVersions.SourceVersionKeys.ShouldBe([DigestA, DigestB]);
        withVersions.ShouldNotBe(plain);
        withVersions.ShouldBe(new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA], [DigestA, DigestB]));
        Should.Throw<ArgumentNullException>(() => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [], [null!]));
    }

    [Fact]
    public void GivenTwoTombstonesWithEqualPartsAndKeysInAnotherOrder_WhenCompared_ThenTheyAreEqualWithOneHashCode()
    {
        var left = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA, DigestB]);
        var right = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, new PurgeAudit("admin-1", PurgeReason.GdprErasure), [DigestB, DigestA]);

        left.ShouldBe(right);
        left.GetHashCode().ShouldBe(right.GetHashCode());
    }

    [Fact]
    public void GivenTombstonesThatDifferInOnePart_WhenCompared_ThenTheyAreNotEqual()
    {
        var tombstone = new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA]);

        tombstone.ShouldNotBe(new PurgeTombstone(new TenantId(2), PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestA]));
        tombstone.ShouldNotBe(new PurgeTombstone(Tenant, PurgeTarget.Composition(EhrId, Guid.NewGuid()), Stamp, Audit, [DigestA]));
        tombstone.ShouldNotBe(new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp.AddMilliseconds(1), Audit, [DigestA]));
        tombstone.ShouldNotBe(new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, new PurgeAudit("admin-2", PurgeReason.GdprErasure), [DigestA]));
        tombstone.ShouldNotBe(new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [DigestB]));
        tombstone.ShouldNotBe(new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, []));
    }

    [Fact]
    public void GivenADeletionTimeThatIsNotWholeMillisecondsOrNotUtc_WhenATombstoneIsBuilt_ThenItThrows()
    {
        Should.Throw<ArgumentException>(() => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp.AddTicks(1), Audit, []));
        Should.Throw<ArgumentException>(
            () => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), new DateTimeOffset(2026, 12, 18, 14, 2, 3, 456, TimeSpan.FromHours(13)), Audit, []));
    }

    [Fact]
    public void GivenAnInstantWithTicksAndAnOffset_WhenItIsStamped_ThenItIsTheSameInstantInUtcTruncatedToTheMillisecond()
    {
        var now = new DateTimeOffset(2026, 12, 18, 14, 2, 3, 456, TimeSpan.FromHours(13)).AddTicks(9999);

        DateTimeOffset stamped = PurgeTombstone.DeletionTimeOf(now);

        stamped.ShouldBe(Stamp);
        stamped.Offset.ShouldBe(TimeSpan.Zero);
        new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), stamped, Audit, []).DeletedAt.ShouldBe(Stamp);
    }

    [Fact]
    public void GivenTheDefaultTenantOrNullParts_WhenATombstoneIsBuilt_ThenItThrows()
    {
        Should.Throw<ArgumentException>(() => new PurgeTombstone(default, PurgeTarget.Ehr(EhrId), Stamp, Audit, []));
        Should.Throw<ArgumentNullException>(() => new PurgeTombstone(Tenant, null!, Stamp, Audit, []));
        Should.Throw<ArgumentNullException>(() => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, null!, []));
        Should.Throw<ArgumentNullException>(() => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, null!));
        Should.Throw<ArgumentNullException>(() => new PurgeTombstone(Tenant, PurgeTarget.Ehr(EhrId), Stamp, Audit, [null!]));
    }

    [Fact]
    public void GivenCounts_WhenTheirRowsAreRead_ThenTheyAreTheSumOfEveryCount()
    {
        new PurgeCounts(1, 2, 3, 4, 5, 6, 7, 8, 9, 10).Rows.ShouldBe(55);
        new PurgeCounts(int.MaxValue, int.MaxValue, 0, 0, 0, 0, 0, 0, 0, 0).Rows.ShouldBe(2L * int.MaxValue);
    }

    [Fact]
    public void GivenANegativeCount_WhenCountsAreBuilt_ThenItThrows()
    {
        for (int negative = 0; negative < 10; negative++)
        {
            int[] values = new int[10];
            values[negative] = -1;
            Should.Throw<ArgumentOutOfRangeException>(
                () => new PurgeCounts(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8], values[9]),
                negative.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
