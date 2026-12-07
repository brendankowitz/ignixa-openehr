// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class ObjectVersionIdTests
{
    private const string Uuid = "8849182c-82ad-4088-a07f-48ead4180515";

    [Fact]
    public void GivenTrunkVersionId_WhenParsedAndFormatted_ThenRoundTripsIdentically()
    {
        string text = Uuid + "::ignixa.local::1";

        ObjectVersionId id = ObjectVersionId.Parse(text);

        id.Value.ShouldBe(text);
        id.ToString().ShouldBe(text);
        id.ObjectIdPart.ShouldBe(Uuid);
        id.CreatingSystemId.ShouldBe("ignixa.local");
        id.VersionTreeId.ShouldBe("1");
        id.TrunkVersion.ShouldBe(1);
        id.IsBranch.ShouldBeFalse();
    }

    [Fact]
    public void GivenBranchVersionId_WhenParsed_ThenIsBranchAndTrunkAreExposed()
    {
        string text = Uuid + "::ignixa.local::3.1.2";

        ObjectVersionId id = ObjectVersionId.Parse(text);

        id.Value.ShouldBe(text);
        id.VersionTreeId.ShouldBe("3.1.2");
        id.TrunkVersion.ShouldBe(3);
        id.IsBranch.ShouldBeTrue();
    }

    [Theory]
    [InlineData("1.2.840.113556.1.4::sys::12", "1.2.840.113556.1.4", "sys", 12)]
    [InlineData("ehr.example.org::EHR-1::1", "ehr.example.org", "EHR-1", 1)]
    [InlineData("8849182C-82AD-4088-A07F-48EAD4180515::s::7", "8849182C-82AD-4088-A07F-48EAD4180515", "s", 7)]
    [InlineData("a::EMR_APP::2", "a", "EMR_APP", 2)]
    [InlineData("a::org.example-health::2", "a", "org.example-health", 2)]
    public void GivenValidIds_WhenParsed_ThenPartsAreExposed(string text, string objectId, string system, int trunk)
    {
        ObjectVersionId id = ObjectVersionId.Parse(text);

        id.ObjectIdPart.ShouldBe(objectId);
        id.CreatingSystemId.ShouldBe(system);
        id.TrunkVersion.ShouldBe(trunk);
        id.Value.ShouldBe(text);
    }

    [Fact]
    public void GivenParts_WhenCreated_ThenFormatsWithTwoSeparators()
    {
        ObjectVersionId id = ObjectVersionId.Create(Uuid, "ignixa.local", 4);

        id.Value.ShouldBe("8849182c-82ad-4088-a07f-48ead4180515::ignixa.local::4");
        id.TrunkVersion.ShouldBe(4);
    }

    [Fact]
    public void GivenTrunkBelowOne_WhenCreated_ThenArgumentOutOfRange()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ObjectVersionId.Create(Uuid, "sys", 0));
    }

    [Fact]
    public void GivenInvalidSystemId_WhenCreated_ThenFormatException()
    {
        Should.Throw<FormatException>(() => ObjectVersionId.Create(Uuid, "has space", 1));
    }

    [Theory]
    [InlineData("sys:")]
    [InlineData(":sys")]
    [InlineData(":")]
    [InlineData("a::b")]
    [InlineData("")]
    public void GivenSystemIdWithEdgeColonOrSeparator_WhenCreated_ThenFormatExceptionNamesCreatingSystemId(string system)
    {
        FormatException exception = Should.Throw<FormatException>(() => ObjectVersionId.Create(Uuid, system, 1));

        exception.Message.ShouldContain("creating_system_id");
    }

    [Theory]
    [InlineData("sys/evil")]
    [InlineData("/")]
    [InlineData("sys?x=1")]
    [InlineData("sys#fragment")]
    [InlineData("sys\u0000")]
    [InlineData("sys\u001bx")]
    [InlineData("sys\u007f")]
    public void GivenSystemIdWithControlOrUriDelimiterCharacter_WhenCreatedOrParsed_ThenRejectedNamingCreatingSystemId(string system)
    {
        FormatException created = Should.Throw<FormatException>(() => ObjectVersionId.Create(Uuid, system, 1));
        FormatException parsed = Should.Throw<FormatException>(() => ObjectVersionId.Parse($"{Uuid}::{system}::1"));

        created.Message.ShouldContain("creating_system_id");
        parsed.Message.ShouldContain("creating_system_id");
        ObjectVersionId.TryParse($"{Uuid}::{system}::1", out var id).ShouldBeFalse();
        id.ShouldBeNull();
    }

    [Theory]
    [InlineData("a::b")]
    [InlineData("a::b::c")]
    [InlineData("")]
    [InlineData("bad id")]
    public void GivenBadObjectId_WhenCreated_ThenFormatExceptionNamesObjectIdWithoutReinterpretingComponents(string objectId)
    {
        FormatException exception = Should.Throw<FormatException>(() => ObjectVersionId.Create(objectId, "sys", 1));

        exception.Message.ShouldContain("object_id");
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("not@uid")]
    [InlineData("-sys")]
    [InlineData("sys-")]
    [InlineData("org.-bad")]
    [InlineData("a..b")]
    public void GivenSystemIdThatIsNotAUid_WhenCreatedOrParsed_ThenRejectedNamingCreatingSystemId(string system)
    {
        FormatException created = Should.Throw<FormatException>(() => ObjectVersionId.Create(Uuid, system, 1));
        FormatException parsed = Should.Throw<FormatException>(() => ObjectVersionId.Parse($"{Uuid}::{system}::1"));

        created.Message.ShouldContain("creating_system_id");
        parsed.Message.ShouldContain("creating_system_id");
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa.local")]
    [InlineData("::::")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::::1")]
    [InlineData("::sys::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::0")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::01")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::-1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::+1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::a")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1.2")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1.0.1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1.1.0")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1.1.1.1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::99999999999")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::2.01.1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::2.2147483648.1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1::2")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys:::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys:::::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515:::sys::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys:::2")]
    [InlineData("not a uid::sys::1")]
    [InlineData("bad!uid::sys::1")]
    [InlineData("a..b::sys::1")]
    [InlineData(".a::sys::1")]
    [InlineData("a.::sys::1")]
    [InlineData("-a::sys::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa local::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa\tlocal::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1\n")]
    public void GivenMalformedId_WhenTryParsed_ThenRejected(string? text)
    {
        ObjectVersionId.TryParse(text, out ObjectVersionId? id).ShouldBeFalse();

        id.ShouldBeNull();
    }

    [Fact]
    public void GivenMalformedId_WhenParsed_ThenFormatExceptionNamesInputAndFailingPart()
    {
        FormatException exception = Should.Throw<FormatException>(
            () => ObjectVersionId.Parse(Uuid + "::sys::01"));

        exception.Message.ShouldContain(Uuid + "::sys::01");
        exception.Message.ShouldContain("version_tree_id");
    }

    [Fact]
    public void GivenBadObjectId_WhenParsed_ThenFormatExceptionNamesObjectId()
    {
        FormatException exception = Should.Throw<FormatException>(() => ObjectVersionId.Parse("bad id::sys::1"));

        exception.Message.ShouldContain("object_id");
    }

    [Fact]
    public void GivenNull_WhenParsed_ThenArgumentNull()
    {
        Should.Throw<ArgumentNullException>(() => ObjectVersionId.Parse(null!));
    }

    [Fact]
    public void GivenValueNotSet_WhenPartsRead_ThenInvalidOperation()
    {
        var id = new ObjectVersionId();

        Should.Throw<InvalidOperationException>(() => id.TrunkVersion);
    }
}
