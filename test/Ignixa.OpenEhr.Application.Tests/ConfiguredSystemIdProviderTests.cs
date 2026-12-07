// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests;

public sealed class ConfiguredSystemIdProviderTests
{
    [Fact]
    public void GivenTenantOverride_WhenGettingSystemIds_ThenOverrideOrDefaultIsReturned()
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = "default.example" };
        options.TenantSystemIds[2] = "two.example";
        var provider = new ConfiguredSystemIdProvider(options);

        provider.GetSystemId(new TenantId(1)).ShouldBe("default.example");
        provider.GetSystemId(new TenantId(2)).ShouldBe("two.example");
    }

    [Fact]
    public void GivenOptionsChangedAfterConstruction_WhenGettingSystemId_ThenTheSnapshotIsUsed()
    {
        var options = new OpenEhrApplicationOptions();
        var provider = new ConfiguredSystemIdProvider(options);
        options.DefaultSystemId = "bad id";
        options.TenantSystemIds[1] = "other";

        provider.GetSystemId(new TenantId(1)).ShouldBe("ignixa-openehr");
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("a::b")]
    [InlineData(":leading")]
    [InlineData("trailing:")]
    [InlineData("with/slash")]
    public void GivenInvalidDefaultSystemId_WhenConstructing_ThenArgumentException(string systemId)
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = systemId };

        Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));
    }

    [Fact]
    public void GivenInvalidTenantSystemId_WhenConstructing_ThenArgumentException()
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[4] = "a::b";

        Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options)).Message.ShouldContain("TenantSystemIds[4]");
    }

    // A system id is stamped into every version uid, audit and ETag: a quote would break an ETag or a header, a control
    // character a log line or header, and a non-ASCII character an ASCII-only header or URI.
    [Theory]
    [InlineData("quo\"te")]
    [InlineData("bell\u0007")]
    [InlineData("nul\u0000x")]
    [InlineData("del\u007F")]
    [InlineData("caf\u00E9.example")]
    [InlineData("zero\u200Bwidth")]
    [InlineData("full\uFF0Ewidth")]
    public void GivenDefaultSystemIdWithAQuoteControlOrNonAsciiCharacter_WhenConstructing_ThenArgumentExceptionWithoutTheValue(string systemId)
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = systemId };

        ArgumentException exception = Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));

        exception.ParamName.ShouldBe("options");
        exception.Message.ShouldContain(nameof(OpenEhrApplicationOptions.DefaultSystemId));
        exception.Message.ShouldNotContain(systemId);
    }

    [Theory]
    [InlineData("quo\"te")]
    [InlineData("tab\u0009x")]
    [InlineData("esc\u001Bx")]
    [InlineData("\u00FCber.example")]
    public void GivenTenantSystemIdWithAQuoteControlOrNonAsciiCharacter_WhenConstructing_ThenArgumentExceptionNamingTheTenant(string systemId)
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[3] = systemId;

        ArgumentException exception = Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));

        exception.ParamName.ShouldBe("options");
        exception.Message.ShouldContain("TenantSystemIds[3]");
        exception.Message.ShouldNotContain(systemId);
    }

    [Theory]
    [InlineData("ignixa-openehr")]
    [InlineData("tenant-two.example")]
    [InlineData("sys_01.example.org")]
    public void GivenPrintableAsciiSystemIds_WhenConstructing_ThenTheyAreUsed(string systemId)
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = systemId };
        options.TenantSystemIds[2] = systemId;
        var provider = new ConfiguredSystemIdProvider(options);

        provider.GetSystemId(new TenantId(1)).ShouldBe(systemId);
        provider.GetSystemId(new TenantId(2)).ShouldBe(systemId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenSystemIdForReservedOrNegativeTenant_WhenConstructing_ThenArgumentException(int tenant)
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[tenant] = "fine";

        Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));
    }

    [Fact]
    public void GivenDefaultTenantId_WhenGettingSystemId_ThenArgumentException()
    {
        var provider = new ConfiguredSystemIdProvider(new OpenEhrApplicationOptions());

        Should.Throw<ArgumentException>(() => provider.GetSystemId(default));
    }
}