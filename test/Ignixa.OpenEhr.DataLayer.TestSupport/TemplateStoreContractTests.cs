// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Contract of <see cref="ITemplateStore"/>.</summary>
public abstract class TemplateStoreContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenNewTemplate_WhenAddedAndRead_ThenItsFieldsRoundTrip()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var template = new TemplateRecord("vitals", "<template>vitals</template>", "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(3));

        bool added = await stores.Templates.AddAsync(Tenant1, template, CancellationToken.None);

        added.ShouldBeTrue();
        (await stores.Templates.GetAsync(Tenant1, "vitals", CancellationToken.None)).ShouldBe(template);
    }

    [Fact]
    public async Task GivenExistingTemplateId_WhenAddedAgain_ThenItIsRejectedAndTheOriginalIsKept()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await stores.Templates.AddAsync(Tenant1, Template("vitals", "<original/>"), CancellationToken.None);

        bool added = await stores.Templates.AddAsync(Tenant1, Template("vitals", "<replacement/>"), CancellationToken.None);

        added.ShouldBeFalse();
        (await stores.Templates.GetAsync(Tenant1, "vitals", CancellationToken.None))!.OptXml.ShouldBe("<original/>");
    }

    [Fact]
    public async Task GivenUnknownTemplateId_WhenRead_ThenNull()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        (await stores.Templates.GetAsync(Tenant1, "unknown", CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplateIdsDifferingByCase_WhenAdded_ThenBothAreStoredBecauseIdsAreOrdinal()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        (await stores.Templates.AddAsync(Tenant1, Template("Vitals", "<upper/>"), CancellationToken.None)).ShouldBeTrue();
        (await stores.Templates.AddAsync(Tenant1, Template("vitals", "<lower/>"), CancellationToken.None)).ShouldBeTrue();

        (await stores.Templates.GetAsync(Tenant1, "Vitals", CancellationToken.None))!.OptXml.ShouldBe("<upper/>");
        (await stores.Templates.GetAsync(Tenant1, "vitals", CancellationToken.None))!.OptXml.ShouldBe("<lower/>");
    }

    [Fact]
    public async Task GivenTemplateIdsDifferingByATrailingSpace_WhenAdded_ThenBothAreStoredAndEachIsReadExactly()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        (await stores.Templates.AddAsync(Tenant1, Template("vitals", "<plain/>"), CancellationToken.None)).ShouldBeTrue();
        (await stores.Templates.GetAsync(Tenant1, "vitals ", CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.AddAsync(Tenant1, Template("vitals ", "<trailing/>"), CancellationToken.None)).ShouldBeTrue();

        (await stores.Templates.GetAsync(Tenant1, "vitals", CancellationToken.None))!.OptXml.ShouldBe("<plain/>");
        (await stores.Templates.GetAsync(Tenant1, "vitals ", CancellationToken.None))!.OptXml.ShouldBe("<trailing/>");
        (await stores.Templates.GetAsync(Tenant1, "vitals  ", CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.ListRecordsAsync(Tenant1, CancellationToken.None)).Select(t => t.TemplateId).ShouldBe(["vitals", "vitals "]);
    }

    [Fact]
    public async Task GivenTemplates_WhenListed_ThenTheyAreOrderedByOrdinalTemplateId()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        foreach (string id in new[] { "b", "B", "a" })
        {
            await stores.Templates.AddAsync(Tenant1, Template(id, "<t/>"), CancellationToken.None);
        }

        IReadOnlyList<TemplateRecord> templates = await stores.Templates.ListRecordsAsync(Tenant1, CancellationToken.None);

        templates.Select(t => t.TemplateId).ShouldBe(["B", "a", "b"]);
    }

    [Fact]
    public async Task GivenRealisticOptText_WhenAddedAndRead_ThenOptXmlIsStoredCharacterForCharacter()
    {
        const string optXml =
            "\uFEFF<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<template>\r\n  <concept>Caf\u00E9 \U0001F600 vitals</concept>\r\n</template>\r\n";
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await stores.Templates.AddAsync(Tenant1, Template("vitals", optXml), CancellationToken.None);

        (await stores.Templates.GetAsync(Tenant1, "vitals", CancellationToken.None))!.OptXml.ShouldBe(optXml);
        (await stores.Templates.ListRecordsAsync(Tenant1, CancellationToken.None)).Single().OptXml.ShouldBe(optXml);
    }

    private static TemplateRecord Template(string templateId, string optXml) =>
        new(templateId, optXml, null, null, TestRm.At(1));
}
