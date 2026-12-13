// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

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

    // The rule is Rm's UID rule (a HIER_OBJECT_ID root without an extension): a UUID, an ISO OID or an INTERNET_ID. Every
    // UUID and OID is also an INTERNET_ID, so "1.02" (a leading-zero OID arc) is still accepted as an internet id, and Rm
    // tolerates underscores inside a label, as real system ids (the CNF fixtures' EMR_APP) use them.
    [Theory]
    [InlineData("EMR_APP")]
    [InlineData("under_score")]
    [InlineData("a_b.c_d")]
    [InlineData("ignixa-openehr")]
    [InlineData("tenant-two.example")]
    [InlineData("openehr.example.org")]
    [InlineData("a1.b-2.c")]
    [InlineData("a")]
    [InlineData("7")]
    [InlineData("a--b")]
    [InlineData("2.16.840.1.113883")]
    [InlineData("1.0.2")]
    [InlineData("0.0")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("0F8FAD5B-D9CB-469F-A165-70867728950E")]
    [InlineData("1.02")]
    public void GivenBaseUidShapedSystemIds_WhenConstructing_ThenTheyAreUsed(string systemId)
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = systemId };
        options.TenantSystemIds[2] = systemId;
        var provider = new ConfiguredSystemIdProvider(options);

        provider.GetSystemId(new TenantId(1)).ShouldBe(systemId);
        provider.GetSystemId(new TenantId(2)).ShouldBe(systemId);
    }

    [Theory]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("a..b")]
    [InlineData(".a")]
    [InlineData("a.")]
    [InlineData("a.-b")]
    [InlineData("a-.b")]
    [InlineData("_leading")]
    [InlineData("trailing_")]
    [InlineData("has space")]
    [InlineData("colon:x")]
    [InlineData("a::b")]
    [InlineData("with/slash")]
    [InlineData("a@b")]
    [InlineData("1.2.")]
    public void GivenSystemIdOutsideTheBaseUidGrammar_WhenConstructing_ThenArgumentExceptionNamingTheOptionButNotTheValue(string systemId)
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = systemId };

        ArgumentException exception = Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));

        exception.ParamName.ShouldBe("options");
        exception.Message.ShouldContain(nameof(OpenEhrApplicationOptions.DefaultSystemId));
        exception.Message.ShouldContain("UUID");
        exception.Message.ShouldNotContain(systemId);
    }

    [Theory]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("a..b")]
    [InlineData(".a")]
    [InlineData("a.")]
    [InlineData("_leading")]
    [InlineData("has space")]
    [InlineData("colon:x")]
    [InlineData("quo\"te")]
    [InlineData("caf\u00E9.example")]
    [InlineData("bell\u0007")]
    public void GivenTenantSystemIdOutsideTheBaseUidGrammar_WhenConstructing_ThenArgumentExceptionNamingTheTenantButNotTheValue(string systemId)
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[5] = systemId;

        ArgumentException exception = Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options));

        exception.ParamName.ShouldBe("options");
        exception.Message.ShouldContain("TenantSystemIds[5]");
        exception.Message.ShouldNotContain(systemId);
    }

    /// <summary>
    /// One table for the provider and Rm's identifier types: each value with whether it is a valid system id. A system id
    /// is a <c>HIER_OBJECT_ID</c> root without an extension and becomes the <c>creating_system_id</c> of every version uid
    /// the server mints, so all three readings must agree.
    /// </summary>
    public static TheoryData<string, bool> SystemIdTable => new()
    {
        { "EMR_APP", true },
        { "1.02", true },
        { "0f8fad5b-d9cb-469f-a165-70867728950e", true },
        { "2.16.840.1.113883", true },
        { "ignixa-openehr", true },
        { "openehr.example.org", true },
        { "-leading", false },
        { "trailing-", false },
        { "_leading", false },
        { "trailing_", false },
        { "a..b", false },
        { "caf\u00E9.example", false },
        { "quo\"te", false },
        { "bell\u0007", false },
        { "line\nbreak", false },
        { "trailing-newline\n", false },
        { "has space", false },
        { "a::b", false },
        { "a::", false },
        { string.Empty, false },
    };

    [Theory]
    [MemberData(nameof(SystemIdTable))]
    public void GivenTheSharedSystemIdTable_WhenConfiguringEachValue_ThenTheProviderAgreesWithRmHierObjectIdAndObjectVersionId(
        string systemId, bool valid)
    {
        bool acceptedAsDefault = Accepts(new OpenEhrApplicationOptions { DefaultSystemId = systemId });
        var tenantOptions = new OpenEhrApplicationOptions();
        tenantOptions.TenantSystemIds[7] = systemId;
        bool acceptedAsTenant = Accepts(tenantOptions);
        bool rootWithoutExtension = HierObjectId.TryParse(systemId, out HierObjectId? hierId) && hierId.Extension is null;
        bool creatingSystemId = ObjectVersionId.TryParse($"{Guid.NewGuid():D}::{systemId}::1", out _);

        acceptedAsDefault.ShouldBe(valid);
        acceptedAsTenant.ShouldBe(valid);
        rootWithoutExtension.ShouldBe(valid);
        creatingSystemId.ShouldBe(valid);
    }

    [Fact]
    public void GivenTheDefaultOptions_WhenMintingAVersionUid_ThenTheDefaultSystemIdIsItsCreatingSystemId()
    {
        var provider = new ConfiguredSystemIdProvider(new OpenEhrApplicationOptions());

        ObjectVersionId.Create(Guid.NewGuid().ToString("D"), provider.GetSystemId(new TenantId(1)), 1)
            .CreatingSystemId.ShouldBe("ignixa-openehr");
    }

    [Fact]
    public void GivenEmptyTenantSystemId_WhenConstructing_ThenArgumentExceptionNamingTheTenant()
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[6] = string.Empty;

        Should.Throw<ArgumentException>(() => new ConfiguredSystemIdProvider(options)).Message.ShouldContain("TenantSystemIds[6]");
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

    private static bool Accepts(OpenEhrApplicationOptions options)
    {
        try
        {
            _ = new ConfiguredSystemIdProvider(options);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}