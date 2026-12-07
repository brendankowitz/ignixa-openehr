// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class CommitMetadataTests
{
    [Fact]
    public async Task GivenEveryCommitField_WhenCreateComposition_ThenSendsHeadersInSpecOrderWithEscaping()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var commit = new OpenEhrCommitMetadata
        {
            LifecycleStateCode = "532",
            ChangeTypeCode = "249",
            Description = "Says \"hi\" \\ ok",
            CommitterName = "Dr Example",
            Committer = new OpenEhrCommitterReference("1234", "hospital", "PERSON"),
            SystemId = "client.example",
        };

        await TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition(), commit);

        RecordedRequest request = handler.SingleRequest;
        request.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"532\"");
        request.Header("openehr-audit-details").ShouldBe(
            "change_type.code_string=\"249\",description.value=\"Says \\\"hi\\\" \\\\ ok\",committer.name=\"Dr Example\","
            + "committer.external_ref.id=\"1234\",committer.external_ref.namespace=\"hospital\",committer.external_ref.type=\"PERSON\","
            + "system_id=\"client.example\"");
    }

    [Fact]
    public async Task GivenOnlyLifecycleState_WhenUpdateComposition_ThenSendsVersionHeaderOnly()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition(), new OpenEhrCommitMetadata { LifecycleStateCode = "553" });

        handler.SingleRequest.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"553\"");
        handler.SingleRequest.Header("openehr-audit-details").ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("line\nbreak")]
    [InlineData("caf\u00e9")]
    public void GivenTextOutsidePrintableAscii_WhenSettingCommitField_ThenThrows(string value)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrCommitMetadata { Description = value });

        exception.ParamName.ShouldBe("value");
    }

    [Theory]
    [InlineData("", "hospital", "PERSON", "id")]
    [InlineData("1234", "bad\rns", "PERSON", "idNamespace")]
    [InlineData("1234", "hospital", "", "type")]
    public void GivenInvalidCommitterReferencePart_WhenCreating_ThenThrows(string id, string idNamespace, string type, string expectedParam)
    {
        ArgumentException exception = Should.Throw<ArgumentException>(() => new OpenEhrCommitterReference(id, idNamespace, type));

        exception.ParamName.ShouldBe(expectedParam);
    }
}
