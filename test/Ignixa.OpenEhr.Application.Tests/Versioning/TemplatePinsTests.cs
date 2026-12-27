// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// One attempt's pinned templates: each id is looked up in the catalog once, at its first use, and the same entry is
/// answered for the rest of the attempt whatever the catalog holds meanwhile; the ids are bounded before a lookup.
/// </summary>
public sealed class TemplatePinsTests
{
    private const string TemplateId = "ignixa_pins.en.v1";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Conforming = Original + "\n<!-- revised -->";

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenAPinnedTemplate_WhenTheCatalogPublishesANewRevision_ThenThePinsKeepAnsweringThePinnedOne()
    {
        await UploadAsync(Original);
        var pins = new TemplatePins(_app.Templates, Tenant, maxTemplates: 16);
        CatalogTemplate pinned = (await pins.GetAsync(TemplateId, CancellationToken.None)).Template.ShouldNotBeNull();

        (await ReplaceHandler().HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Conforming), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        (await _app.Templates.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(Conforming));
        (bool withinLimit, CatalogTemplate? again) = await pins.GetAsync(TemplateId, CancellationToken.None);
        withinLimit.ShouldBeTrue();
        again.ShouldBeSameAs(pinned);
        pins.Revisions.ShouldBe([new KeyValuePair<string, TemplateRevision>(TemplateId, TemplateRevision.Of(Original))]);
    }

    [Fact]
    public async Task GivenPinsAtTheirLimit_WhenAnotherIdIsAsked_ThenItIsRefusedWithoutAReadAndAPinnedIdIsNotReadAgain()
    {
        var store = new CountingTemplateStore(_app.Store);
        var pins = new TemplatePins(new TemplateCatalog(store, _app.Options), Tenant, maxTemplates: 1);

        (await pins.GetAsync("unknown.en.v1", CancellationToken.None)).ShouldBe((true, null));
        (await pins.GetAsync("other.en.v1", CancellationToken.None)).ShouldBe((false, null));
        (await pins.GetAsync("unknown.en.v1", CancellationToken.None)).ShouldBe((true, null));

        store.ReadsOf("unknown.en.v1").ShouldBe(1);
        store.ReadsOf("other.en.v1").ShouldBe(0);
        pins.Revisions.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACanceledToken_WhenAnIdIsPinned_ThenTheLookupIsCanceledAndNothingIsPinned()
    {
        await UploadAsync(Original);
        var pins = new TemplatePins(_app.Templates, Tenant, maxTemplates: 16);

        await Should.ThrowAsync<OperationCanceledException>(() => pins.GetAsync(TemplateId, new CancellationToken(canceled: true)));

        pins.Revisions.ShouldBeEmpty();
        (await pins.GetAsync(TemplateId, CancellationToken.None)).Template.ShouldNotBeNull();
    }

    private async Task UploadAsync(string optXml) =>
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None)).IsSuccess.ShouldBeTrue();

    private ReplaceTemplateHandler ReplaceHandler() => new(_app.Store, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options);
}
