// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The audit's <c>SystemId</c> is written by the JSON writer, which turns an unpaired surrogate into U+FFFD, so the commit would
/// name a different system. It is refused when set, which also means no audit holding one exists to be sent. The bad strings are
/// built at run time because an attribute argument cannot carry an unpaired surrogate.
/// </summary>
public sealed class UpdateAuditUnicodeTests
{
    private const string Pair = "\U0001F600";

    private static readonly string[] BadValues =
    [
        "secret" + '\uD800',
        "secret" + '\uDC00' + "tail",
    ];

    [Fact]
    public void GivenSystemIdWithUnpairedSurrogate_WhenSettingIt_ThenThrowsWithFixedTextThatDoesNotQuoteIt()
    {
        foreach (string bad in BadValues)
        {
            ArgumentException exception = Should.Throw<ArgumentException>(() => Audit(bad));

            exception.ParamName.ShouldBe("value");
            exception.Message.ShouldStartWith("The text is not valid Unicode: it holds an unpaired surrogate.");
            exception.Message.ShouldNotContain("secret");
            exception.InnerException.ShouldBeNull();
        }
    }

    [Fact]
    public async Task GivenSystemIdWithUnpairedSurrogate_WhenCreatingAContributionToSend_ThenTheAuditCannotBeBuiltSoNothingIsSent()
    {
        foreach (string bad in BadValues)
        {
            var handler = new FakeHttpMessageHandler();
            OpenEhrClient client = TestClient.Create(handler);

            await Should.ThrowAsync<ArgumentException>(() =>
            {
                OpenEhrUpdateAudit audit = Audit(bad);
                var contribution = new OpenEhrNewContribution([new OpenEhrUpdateVersion(Fixtures.Composition(), Complete(), audit)], audit);
                return client.CreateContributionAsync(Fixtures.EhrId, contribution);
            });

            handler.Requests.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenValidSurrogatePairAsSystemId_WhenCreateContribution_ThenTheBodyCarriesItIntact()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        OpenEhrUpdateAudit audit = Audit(Pair);

        await TestClient.Create(handler).CreateContributionAsync(
            Fixtures.EhrId,
            new OpenEhrNewContribution([new OpenEhrUpdateVersion(Fixtures.Composition(), Complete(), audit)], audit));

        using JsonDocument body = JsonDocument.Parse(handler.SingleRequest.Body.ShouldNotBeNull());
        body.RootElement.GetProperty("audit").GetProperty("system_id").GetString().ShouldBe(Pair);
        body.RootElement.GetProperty("versions")[0].GetProperty("commit_audit").GetProperty("system_id").GetString().ShouldBe(Pair);
    }

    [Fact]
    public void GivenNoSystemId_WhenSettingNull_ThenItStaysNull()
    {
        Audit(null).SystemId.ShouldBeNull();
    }

    private static OpenEhrUpdateAudit Audit(string? systemId)
        => new(Complete(), new PartySelf()) { SystemId = systemId };

    private static DvCodedText Complete() => new() { Value = "complete", DefiningCode = Fixtures.Code("openehr", "532") };
}
