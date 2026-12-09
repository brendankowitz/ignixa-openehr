// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class AuditTimeCommittedTests
{
    [Theory]
    [InlineData("2026-01-01T10:00:00.001Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T23:00:00.001+13:00", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T05:30:00.001-04:30", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00Z", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01T10:00:00.5+00", "2026-01-01T10:00:00.500Z")]
    [InlineData("2026-01-01T10:00:00,25+0000", "2026-01-01T10:00:00.250Z")]
    [InlineData("20260101T100000.001Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-02T00:30:00.000+14:00", "2026-01-01T10:30:00.000Z")]
    [InlineData("0000-12-31T23:00:00-01:00", "0001-01-01T00:00:00.000Z")]
    [InlineData("0000-12-31T10:00:00.001-14:00", "0001-01-01T00:00:00.001Z")]
    [InlineData("9999-12-31T23:59:59.999+00:00", "9999-12-31T23:59:59.999Z")]
    [InlineData("9999-12-31T23:59:60.000+00:01", "9999-12-31T23:59:00.000Z")]
    public void GivenAuditTimeNamingTheInstantToTheMillisecond_WhenMatched_ThenTrue(string auditTime, string timeCommitted)
    {
        AuditTimeCommitted.Matches(Audit(auditTime), Instant(timeCommitted)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.000Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.001+13:00", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.001", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.0010Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00Z", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01T10Z", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01", "2026-01-01T00:00:00.000Z")]
    [InlineData("2026-01", "2026-01-01T00:00:00.000Z")]
    [InlineData("not a date-time", "2026-01-01T10:00:00.000Z")]
    [InlineData("", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01T10:00:00.000Z", "2026-01-01T10:00:00.0005Z")]
    public void GivenAuditTimeThatDoesNotNameTheInstantToTheMillisecond_WhenMatched_ThenFalse(string auditTime, string timeCommitted)
    {
        AuditTimeCommitted.Matches(Audit(auditTime), Instant(timeCommitted)).ShouldBeFalse();
    }

    [Fact]
    public void GivenAuditWithoutTimeCommittedOrItsValue_WhenMatched_ThenFalse()
    {
        DateTimeOffset time = Instant("2026-01-01T10:00:00.000Z");

        AuditTimeCommitted.Matches(new AuditDetails(), time).ShouldBeFalse();
        AuditTimeCommitted.Matches(new AuditDetails { TimeCommitted = new DvDateTime() }, time).ShouldBeFalse();
    }

    // Each denotes an instant outside the DateTimeOffset range, which Iso8601DateTime.ToDateTimeOffset would throw for.
    // Year 0000 is out of range only once its offset is applied: 0000-12-31T22:59:59.999-01:00 is still a millisecond
    // before 0001-01-01T00:00:00Z.
    [Theory]
    [InlineData("0000-06-01T10:00:00.000Z", "0001-01-01T00:00:00.000Z")]
    [InlineData("0000-12-31T22:59:59.999-01:00", "0001-01-01T00:00:00.000Z")]
    [InlineData("0000-12-31T23:59:59.999Z", "0001-01-01T00:00:00.000Z")]
    [InlineData("0000-02-29T10:00:00.000Z", "0001-01-01T00:00:00.000Z")]
    [InlineData("0001-01-01T00:00:00.000+14:00", "0001-01-01T00:00:00.000Z")]
    [InlineData("9999-12-31T23:59:59.999-14:00", "9999-12-31T23:59:59.999Z")]
    [InlineData("9999-12-31T23:59:60.000Z", "9999-12-31T23:59:59.999Z")]
    public void GivenAuditTimeOutsideTheDateTimeOffsetRange_WhenMatched_ThenFalseWithoutThrowing(string auditTime, string timeCommitted)
    {
        AuditTimeCommitted.Matches(Audit(auditTime), Instant(timeCommitted)).ShouldBeFalse();
    }

    [Fact]
    public void GivenNullAudit_WhenMatched_ThenThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => AuditTimeCommitted.Matches(null!, DateTimeOffset.UnixEpoch));
    }

    private static AuditDetails Audit(string timeCommitted) => new() { TimeCommitted = new DvDateTime { Value = timeCommitted } };

    private static DateTimeOffset Instant(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
