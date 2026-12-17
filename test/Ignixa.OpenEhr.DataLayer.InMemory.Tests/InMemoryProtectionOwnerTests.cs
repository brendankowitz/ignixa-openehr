// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// The in-memory store keeps an entry only for an owner that protects something: a release removes the owner's entry, and
/// a provision that reserves nothing creates none, so per-reload owners never accumulate.
/// </summary>
public sealed class InMemoryProtectionOwnerTests
{
    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);
    private static readonly Dictionary<string, TemplateRevision> None = [];

    private readonly InMemoryOpenEhrStore _store = new();

    [Fact]
    public async Task GivenAProtectingOwner_WhenReleased_ThenItsEntryIsRemoved()
    {
        TemplateRecord vitals = await AddAsync("vitals", "<vitals/>");
        (await _store.ProtectAsync(Tenant, "owner", Revisions(vitals), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        _store.ProtectionOwners(Tenant).ShouldBe(["owner"]);

        (await _store.ProtectAsync(Tenant, "owner", None, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _store.ProtectionOwners(Tenant).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnOwnerThatProvisioned_WhenReleased_ThenItsEntryIsRemoved()
    {
        (await _store.ProvisionAsync(Tenant, "pending", [Template("vitals", "<vitals/>")], CancellationToken.None)).Outcomes
            .ShouldBe([TemplateProvisionOutcome.Added]);
        _store.ProtectionOwners(Tenant).ShouldBe(["pending"]);

        (await _store.ProtectAsync(Tenant, "pending", None, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _store.ProtectionOwners(Tenant).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAProvisionThatReservesNothing_WhenItReturns_ThenNoEntryIsCreated()
    {
        await AddAsync("vitals", "<vitals/>");

        (await _store.ProvisionAsync(Tenant, "pending", [Template("vitals", "<vitals version=\"2\"/>")], CancellationToken.None)).Outcomes
            .ShouldBe([TemplateProvisionOutcome.Differs]);
        (await _store.ProvisionAsync(Tenant, "empty", [], CancellationToken.None)).Outcomes.ShouldBeEmpty();

        _store.ProtectionOwners(Tenant).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnOwnerThatNeverProtected_WhenReleased_ThenNoEntryIsCreatedInAnyTenant()
    {
        (await _store.ProtectAsync(Tenant, "never", None, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _store.ProtectionOwners(Tenant).ShouldBeEmpty();
        _store.ProtectionOwners(OtherTenant).ShouldBeEmpty();
    }

    private static TemplateRecord Template(string templateId, string optXml) => new(templateId, optXml, "Concept", null, TestRm.At(0));

    private static Dictionary<string, TemplateRevision> Revisions(params TemplateRecord[] templates) =>
        templates.ToDictionary(template => template.TemplateId, template => TemplateRevision.Of(template.OptXml), StringComparer.Ordinal);

    private async Task<TemplateRecord> AddAsync(string templateId, string optXml)
    {
        TemplateRecord template = Template(templateId, optXml);
        (await _store.AddAsync(Tenant, template, CancellationToken.None)).ShouldBeTrue();
        return template;
    }
}
