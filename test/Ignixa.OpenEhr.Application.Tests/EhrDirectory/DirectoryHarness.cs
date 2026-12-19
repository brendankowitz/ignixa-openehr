// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The four directory handlers over the <see cref="ApplicationHarness"/>'s in-memory store. Their unit of work is a
/// <see cref="RecordingFolderUnitOfWork"/> over that store (the harness's recording unit of work is not an
/// <c>IFolderStore</c>, so it cannot carry a directory write), so a test sees which writes reached the store.
/// </summary>
public sealed class DirectoryHarness
{
    public static readonly TenantId Tenant = ApplicationHarness.TenantA;

    public DirectoryHarness()
    {
        UnitOfWork = new RecordingFolderUnitOfWork(App.Store);
        Create = new CreateDirectoryHandler(App.Store, App.Store, UnitOfWork, App.SystemIds, App.Options, App.Time, Guardrails);
        Update = new UpdateDirectoryHandler(App.Store, App.Store, UnitOfWork, App.SystemIds, App.Options, App.Time, Guardrails);
        Delete = new DeleteDirectoryHandler(App.Store, App.Store, UnitOfWork, App.SystemIds, App.Options, App.Time);
        Get = new GetDirectoryHandler(App.Store, App.Store);
        CommitContribution = new CommitContributionHandler(
            App.Store, App.Store, App.Store, UnitOfWork, App.SystemIds, App.Options, App.Time, App.Templates, App.CodeMemberships, Guardrails);
    }

    public ApplicationHarness App { get; } = new();

    /// <summary>Gets the unit of work of the writing handlers, which records what reached the store.</summary>
    public RecordingFolderUnitOfWork UnitOfWork { get; }

    /// <summary>Gets the bounds of the writing handlers: the defaults unless a test changes them.</summary>
    public DirectoryGuardrailOptions Guardrails { get; } = new();

    public CreateDirectoryHandler Create { get; }

    public UpdateDirectoryHandler Update { get; }

    public DeleteDirectoryHandler Delete { get; }

    public GetDirectoryHandler Get { get; }

    /// <summary>
    /// Gets the contribution handler over the same directory-capable unit of work and bounds as the directory writes (the
    /// harness's own contribution handler commits through a unit of work without the directory capability).
    /// </summary>
    public CommitContributionHandler CommitContribution { get; }

    /// <summary>Creates a FOLDER named <paramref name="name"/> with the given sub-folders.</summary>
    public static Folder Folder(string name, params Folder[] folders) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = OpenEhrTestRm.FolderArchetypeId,
            Folders = folders.Length == 0 ? null : [.. folders],
        };

    /// <summary>Creates an OBJECT_REF item to a versioned composition.</summary>
    public static ObjectRef Item(string id = "8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5") =>
        new() { Namespace = "local", Type = "VERSIONED_COMPOSITION", Id = new HierObjectId { Value = id } };

    public Task<EhrView> CreateEhrAsync(EhrStatus? status = null) => App.CreateEhrAsync(Tenant, status);

    public Task<OpenEhrResult<VersionView>> CreateAsync(Guid ehrId, Folder folder, AuditInput? audit = null) =>
        Create.HandleAsync(new CreateDirectoryCommand(Tenant, ehrId, folder, audit ?? AuditInput.Empty), CancellationToken.None);

    public Task<OpenEhrResult<VersionView>> UpdateAsync(Guid ehrId, string ifMatch, Folder folder, AuditInput? audit = null) =>
        Update.HandleAsync(new UpdateDirectoryCommand(Tenant, ehrId, ifMatch, folder, audit ?? AuditInput.Empty), CancellationToken.None);

    public Task<OpenEhrResult<VersionView>> DeleteAsync(Guid ehrId, string ifMatch, AuditInput? audit = null) =>
        Delete.HandleAsync(new DeleteDirectoryCommand(Tenant, ehrId, ifMatch, audit ?? AuditInput.Empty), CancellationToken.None);

    public Task<OpenEhrResult<DirectoryView>> GetAsync(
        Guid ehrId, string? versionUid = null, DateTimeOffset? atTime = null, string? path = null) =>
        Get.HandleAsync(new GetDirectoryQuery(Tenant, ehrId, versionUid, atTime, path), CancellationToken.None);

    /// <summary>Commits a contribution of <paramref name="versions"/> through <see cref="CommitContribution"/>.</summary>
    public Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);

    /// <summary>Creates an EHR with a directory (version 1, one minute later) and returns both.</summary>
    public async Task<(EhrView Ehr, VersionView Directory)> CreateEhrWithDirectoryAsync(Folder? folder = null)
    {
        EhrView ehr = await CreateEhrAsync();
        App.Time.Advance(TimeSpan.FromMinutes(1));
        VersionView directory = (await CreateAsync(ehr.EhrId, folder ?? OpenEhrTestRm.Folder())).Value;
        return (ehr, directory);
    }
}
