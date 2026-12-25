// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Templates;
using Medino;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Handles <see cref="BootstrapFhirConnectCommand"/> (ruling 8): provisions the tenant's OPT files, loads its mappings
/// and installs one <see cref="FhirConnectTenantEngine"/> for it in the <see cref="FhirConnectEngineRegistry"/>.
/// </summary>
/// <remarks>
/// <para>
/// The tenant folder is <c>{BootstrapPath}/{tenantId}</c> (the tenant number, invariant culture). A tenant the
/// integration does not serve is <see cref="OpenEhrProblem.NotSupported"/>. No bootstrap path configured, or no folder
/// for the tenant, is not a failure: the tenant then has no engine (an engine a previous bootstrap installed is removed),
/// so its FHIR operations answer that FHIR Connect is not configured. Only a confirmed absence removes the engine: a
/// tenant folder whose existence cannot be told (access denied, an I/O error) is <see cref="OpenEhrProblem.Invalid"/>
/// like any other read failure, as is a file in its place; and a tenant folder that is not found is absent only when the
/// bootstrap path is then confirmed again to be a folder and not a link and the tenant folder is still not found, so a
/// bootstrap path removed or replaced since it was first checked is <see cref="OpenEhrProblem.Invalid"/> too, as is a
/// tenant folder that appears once the bootstrap path has been confirmed again (the tree changed during the reload; the
/// engine in place is kept and the reload can be retried). A bootstrap path configured that does not exist is
/// <see cref="OpenEhrProblem.Invalid"/>, as is a bootstrap path that is itself a link, a tenant folder without both a
/// <c>templates</c> and a <c>mappings</c> folder, or one of the three that is a link (symbolic link or junction):
/// bootstrap reads only inside the tenant folder and follows no link (see <see cref="BootstrapOptFiles"/> for the OPT
/// files, and <see cref="FhirConnectRepository.LoadDirectory(string, FhirConnectLoadOptions?)"/>, which reports a link
/// below the <c>mappings</c> folder, for the mappings).
/// </para>
/// <para>
/// Trust model: the bootstrap path and everything under it is operator-owned configuration, like the configuration file
/// that names it. The folders above the bootstrap path are not checked for links; securing them, and keeping the tree
/// writable only by the operator, is the operator's responsibility. The link checks keep bootstrap within the tree as
/// laid out; they are not a defence against a writer racing bootstrap inside it (see <see cref="BootstrapOptFiles"/>).
/// Replacing the tree while a reload runs is not supported beyond the repeated probes above: a replacement that lands
/// between a probe and the action taken on it (a residual time-of-check to time-of-use window) is not detected.
/// </para>
/// <para>
/// First everything is read and checked, and nothing is stored: each <c>templates/*.opt</c> file is checked by exactly
/// the rules upload applies before it stores a template (<see cref="TemplateUploadRules"/>: it parses, its template id
/// can be a get-route path segment within the configured length, its concept is not blank); two files with one template
/// id must have identical text; and <c>mappings/**</c> is loaded with the default load options, a fatal load issue
/// rejecting it. So a refusal by these checks (before provisioning) stores nothing. The tenant's templates are never
/// changed or removed: a template the tenant already has must have identical text (ordinal; otherwise the "differs"
/// failure, a refusal by provisioning, which may already have stored the reload's other templates; see below), and
/// provisioning only adds.
/// </para>
/// <para>
/// Provisioning, with a template store that implements <see cref="ITemplateLifecycle"/>: one
/// <see cref="ITemplateLifecycle.ProvisionAsync"/> call, for a pending owner of this reload's own
/// (<see cref="PendingOwnerPrefix"/> and a fresh GUID), stores every template the tenant does not have and reserves it and
/// every one it has with identical text, atomically, so none of them can be replaced or deleted from the moment it is
/// stored until the reload has settled the engine's own protection (below); one it has with other text is the "differs"
/// failure, and the others of the call still apply: templates it added stay stored after the refusal. The pending owner
/// is released whatever happens next (refusal, supersession, an exception, cancellation), after the engine's own
/// protection step; the release removes only this reload's reservation, so a template it added or reserved stays
/// protected if the installed engine's owner, another reload's pending owner or a stored composition still holds it, and
/// the release never touches the installed engine's protection. Without the lifecycle the store cannot change a template
/// once stored, so nothing needs reserving: the stored text is compared, then each template the tenant does not have is
/// added through <see cref="UploadTemplateCommand"/> (<see cref="UploadTemplateCommand.AddOnly"/>, whatever the upload
/// route's re-upload policy), and a template another request stores under an absent template id between the comparison
/// and the provisioning is compared again, the same text counting unchanged and other text a failure; one deleted again
/// before that comparison is added once more, and if that add finds the id taken and the comparison finds it gone again,
/// the OPT is a failure ("its template id was taken and freed again concurrently"). That provisioning is not atomic:
/// when it is canceled, or a concurrent upload takes a template id with other text, the templates provisioned before stay
/// provisioned, and the next bootstrap finds them unchanged. Finally the engine is built over the mappings and every
/// bootstrapped template, with the tenant's carried security labels and the default data-type converter, and installed
/// (see <see cref="FhirConnectEngineRegistry"/> for how overlapping bootstraps are ordered).
/// </para>
/// <para>
/// Template protection: a template the tenant's installed engine was built over (every OPT of the tenant's files, mapped
/// or not), and one a running reload has provisioned or found unchanged, cannot be replaced or deleted by any path while
/// the engine or the reload depends on it: <see cref="ReplaceTemplateCommand"/>,
/// <see cref="DeleteTemplateCommand"/> and an upload of different text (<see cref="UploadTemplateCommand"/>, not add-only)
/// are refused (409) exactly as for a template a stored composition uses, and an upload of the stored text still succeeds
/// unchanged. Bootstrap holds that protection through the template store's <see cref="ITemplateLifecycle.ProtectAsync"/>,
/// as owner <see cref="ProtectionOwner"/>, checking that each template is still stored with the revision of the text it
/// parsed, atomically with the protection. The bootstraps of a tenant publish one at a time; a bootstrap that a later one
/// has overtaken (see <see cref="FhirConnectEngineRegistry"/>) changes neither the engine nor the protection. Otherwise it
/// first protects the installed engine's templates and its own together (a template missing or changed since it was
/// parsed is the "differs" failure, and the installed engine and its protection are kept), then installs its engine, then
/// narrows the protection to its own templates, releasing those it dropped. Waiting for its turn is not canceled, and once
/// the first protection succeeded the installation and the narrowing finish even if the request is canceled, so a
/// canceled request can stop only that first protection (changing nothing), and cancellation does not prevent a
/// confirmed absence from removing the engine (only a newer bootstrap that has already published supersedes it, and its
/// result then stays). A narrowing that fails leaves more protected than needed, never less, and throws, the engine
/// staying installed; the next reload narrows again. A confirmed absence (no engine) is published before the protection
/// is released. Hosted SQL tenant-lock contention is <see cref="OpenEhrProblem.ServiceUnavailable"/>; if publication
/// already happened, the new engine or confirmed absence stays in effect with the wider protection. To change a
/// bootstrapped template, the operator removes its OPT
/// file (and the mappings that use it) and reloads, which releases it, then replaces it, then restores the files with the
/// new text and reloads; a template a stored composition uses stays refused, so a new template id is the way to change it.
/// A template store that does not implement <see cref="ITemplateLifecycle"/> cannot replace or delete templates, so
/// bootstrap then protects nothing.
/// </para>
/// <para>
/// Validation failures are <see cref="OpenEhrProblem.Invalid"/>, listing every failure found by the step that failed (at most
/// <see cref="MaxMappingFailures"/> mapping failures), and installs nothing, so the engine in place is kept. Each failure
/// is a fixed sentence naming a file relative to the tenant folder and, for an OPT that does not parse or a rejected
/// mapping file, the line and position: never a parser's or loader's message, which can quote the file, never an absolute
/// path and never an exception's message. A folder that cannot be listed or a file that cannot be read (an
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>) is such a failure, so the engine in place is
/// kept then too.
/// </para>
/// </remarks>
public sealed partial class BootstrapFhirConnectHandler
    : IRequestHandler<BootstrapFhirConnectCommand, OpenEhrResult<FhirConnectBootstrapView>>
{
    /// <summary>The most rejected mapping files a failure lists.</summary>
    public const int MaxMappingFailures = 100;

    /// <summary>
    /// The owner (<see cref="ITemplateLifecycle.ProtectAsync"/>) of the tenant's templates the installed engine depends on.
    /// </summary>
    public const string ProtectionOwner = "fhir-connect";

    /// <summary>
    /// The prefix of the owner (<see cref="ITemplateLifecycle.ProvisionAsync"/>) each reload reserves the templates it
    /// provisions for, followed by a fresh GUID per reload; the reload releases it once it has published or given up. A
    /// persistent store's host releases every owner with this prefix at start (the leftovers of a reload a crash
    /// interrupted).
    /// </summary>
    public const string PendingOwnerPrefix = "fhir-connect:pending:";

    private const string NotConfigured = "FHIR Connect is not configured for this tenant.";
    private const string NoBootstrapPath = "The FHIR integration bootstrap path does not exist.";
    private const string BootstrapPathIsLink = "The FHIR integration bootstrap path is a link, which bootstrap does not follow.";
    private const string TreeChanged = "The FHIR integration bootstrap folders changed during the reload; retry it.";
    private const string TemplateStoreBusy = "The server cannot reload FHIR Connect now; retry later.";

    // A store answered a template the installed engine depends on, and so protects, as changed: a broken store contract.
    private const string ProtectionBroken =
        "The template store reports a template protected for the installed FHIR Connect engine as missing or changed.";

    // The most add-only uploads of one OPT: the first, and one more when its template id was freed again meanwhile.
    private const int MaxProvisionAttempts = 2;

    // What releases an owner (ITemplateLifecycle.ProtectAsync with no template).
    private static readonly IReadOnlyDictionary<string, TemplateRevision> NoTemplates = new Dictionary<string, TemplateRevision>();

    private readonly FhirIntegrationSettings _settings;
    private readonly ITemplateStore _templates;
    private readonly IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> _upload;
    private readonly FhirConnectEngineRegistry _registry;
    private readonly OpenEhrApplicationOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BootstrapFhirConnectHandler> _logger;
    private readonly Func<string, FileAttributes?> _attributesOrAbsent;
    private readonly Func<TenantId, FhirConnectRepository, IReadOnlyList<OperationalTemplate>, FhirConnectTenantEngine> _buildEngine;

    // Null when the template store cannot replace or delete templates, so there is nothing to protect them from.
    private readonly ITemplateLifecycle? _lifecycle;

    public BootstrapFhirConnectHandler(
        FhirIntegrationSettings settings,
        ITemplateStore templates,
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload,
        FhirConnectEngineRegistry registry,
        OpenEhrApplicationOptions options,
        TimeProvider timeProvider,
        ILogger<BootstrapFhirConnectHandler>? logger = null)
        : this(settings, templates, upload, registry, options, timeProvider, AttributesOrAbsent, logger: logger)
    {
    }

    /// <param name="settings">The FHIR integration settings.</param>
    /// <param name="templates">The template store.</param>
    /// <param name="upload">The upload handler templates are provisioned through.</param>
    /// <param name="registry">The registry the engine is installed in.</param>
    /// <param name="options">The application options.</param>
    /// <param name="timeProvider">The clock a template's created timestamp is taken from when bootstrap stores it.</param>
    /// <param name="attributesOrAbsent">
    /// Reads the attributes of the entry at a path, as <see cref="AttributesOrAbsent"/> does on the real file system:
    /// null only when nothing is there, and an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when whether anything is there cannot be told. Tests replace it to make the file system change or fail at a
    /// chosen probe.
    /// </param>
    /// <param name="buildEngine">
    /// Builds the tenant's engine over its mappings and bootstrapped templates; null for the real build. Tests replace it to
    /// make the build fail after provisioning.
    /// </param>
    /// <param name="logger">Reports a cleanup failure that would otherwise mask the original exception.</param>
    internal BootstrapFhirConnectHandler(
        FhirIntegrationSettings settings,
        ITemplateStore templates,
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload,
        FhirConnectEngineRegistry registry,
        OpenEhrApplicationOptions options,
        TimeProvider timeProvider,
        Func<string, FileAttributes?> attributesOrAbsent,
        Func<TenantId, FhirConnectRepository, IReadOnlyList<OperationalTemplate>, FhirConnectTenantEngine>? buildEngine = null,
        ILogger<BootstrapFhirConnectHandler>? logger = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
        _upload = upload ?? throw new ArgumentNullException(nameof(upload));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? NullLogger<BootstrapFhirConnectHandler>.Instance;
        _attributesOrAbsent = attributesOrAbsent ?? throw new ArgumentNullException(nameof(attributesOrAbsent));
        _buildEngine = buildEngine ?? Build;
        _lifecycle = templates as ITemplateLifecycle;
    }

    public async Task<OpenEhrResult<FhirConnectBootstrapView>> HandleAsync(BootstrapFhirConnectCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return await BootstrapAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (TemplateLifecycleContentionException)
        {
            return new OpenEhrProblem.ServiceUnavailable(TemplateStoreBusy);
        }
    }

    private async Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapAsync(BootstrapFhirConnectCommand request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TenantId tenantId = request.TenantId;
        if (!_settings.TryGetTenant(tenantId, out _))
        {
            return new OpenEhrProblem.NotSupported(NotConfigured);
        }

        long ticket = _registry.NextTicket();
        if (_settings.BootstrapPath is not { } bootstrapPath)
        {
            return await NoEngineAsync(tenantId, ticket, cancellationToken).ConfigureAwait(false);
        }

        if (!Directory.Exists(bootstrapPath))
        {
            return Invalid(NoBootstrapPath);
        }

        (string? folderFailure, (DirectoryInfo Templates, DirectoryInfo Mappings)? folders) = ProbeTenantFolder(bootstrapPath, tenantId);
        if (folderFailure is not null)
        {
            return Invalid(folderFailure);
        }

        if (folders is not { } tenantFolders)
        {
            return await NoEngineAsync(tenantId, ticket, cancellationToken).ConfigureAwait(false);
        }

        (DirectoryInfo templatesFolder, DirectoryInfo mappingsFolder) = tenantFolders;

        (IReadOnlyList<BootstrapOptFile> files, IReadOnlyList<string> readFailures) = await BootstrapOptFiles.ReadAsync(templatesFolder, cancellationToken).ConfigureAwait(false);
        if (readFailures.Count > 0)
        {
            return new OpenEhrProblem.Invalid(readFailures);
        }

        (IReadOnlyList<ParsedOpt> parsed, IReadOnlyList<string> parseFailures) = Parse(files);
        if (parseFailures.Count > 0)
        {
            return new OpenEhrProblem.Invalid(parseFailures);
        }

        cancellationToken.ThrowIfCancellationRequested();
        FhirConnectLoadResult mappings;
        try
        {
            mappings = FhirConnectRepository.LoadDirectory(mappingsFolder.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Invalid("The tenant's mappings folder cannot be read.");
        }

        if (mappings.HasFatal)
        {
            return new OpenEhrProblem.Invalid(MappingFailures(mappings.Issues));
        }

        // A store that can change templates reserves the ones this reload provisions, from the moment it stores them, for
        // an owner of this reload's own; it is released whatever happens next, once the engine's own protection is settled.
        ITemplateLifecycle? lifecycle = _lifecycle;
        string pendingOwner = PendingOwnerPrefix + Guid.NewGuid().ToString();
        bool primaryFailure = false;
        try
        {
            (int provisioned, int unchanged, List<string> provisionFailures) = lifecycle is null
                ? await ProvisionByUploadAsync(tenantId, parsed, cancellationToken).ConfigureAwait(false)
                : await ProvisionReservedAsync(lifecycle, tenantId, pendingOwner, parsed, cancellationToken).ConfigureAwait(false);
            if (provisionFailures.Count > 0)
            {
                return new OpenEhrProblem.Invalid(provisionFailures);
            }

            FhirConnectTenantEngine engine = _buildEngine(tenantId, mappings.Repository, [.. parsed.Select(opt => opt.Template)]);
            (bool installed, IReadOnlyList<string> protectionFailures) = await PublishAsync(tenantId, ticket, engine, parsed, cancellationToken).ConfigureAwait(false);
            if (protectionFailures.Count > 0)
            {
                return new OpenEhrProblem.Invalid(protectionFailures);
            }

            FhirConnectRepository repository = mappings.Repository;
            return new FhirConnectBootstrapView(
                installed,
                provisioned,
                unchanged + (files.Count - parsed.Count),
                repository.Models.Count + repository.Extensions.Count + repository.Contexts.Count,
                engine.TemplateIds.Count,
                mappings.Issues.Count);
        }
        catch
        {
            primaryFailure = true;
            throw;
        }
        finally
        {
            if (lifecycle is not null)
            {
                try
                {
                    await lifecycle.ProtectAsync(tenantId, pendingOwner, NoTemplates, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception) when (primaryFailure)
                {
                    try
                    {
                        PendingReleaseFailed(_logger);
                    }
                    catch (Exception)
                    {
                        // A failing log sink must not replace the original exception either.
                    }
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "FHIR Connect bootstrap could not release its pending template protection.")]
    private static partial void PendingReleaseFailed(ILogger logger);

    private static OpenEhrProblem.Invalid Invalid(string failure) => new([failure]);

    // The tenant's templates and mappings folders, or the fixed failure bootstrap refuses its folder with; neither when the
    // tenant folder is confirmed absent (see the remarks), so the tenant then has no engine.
    private (string? Failure, (DirectoryInfo Templates, DirectoryInfo Mappings)? Folders) ProbeTenantFolder(string bootstrapPath, TenantId tenantId)
    {
        try
        {
            // Without a final separator, so that the path names the link itself rather than the folder it points to.
            if (new DirectoryInfo(Path.TrimEndingDirectorySeparator(bootstrapPath)).LinkTarget is not null)
            {
                return (BootstrapPathIsLink, null);
            }

            var tenantFolder = new DirectoryInfo(Path.Combine(bootstrapPath, tenantId.Value.ToString(CultureInfo.InvariantCulture)));
            if (_attributesOrAbsent(tenantFolder.FullName) is not { } attributes)
            {
                // Not found also when the bootstrap path itself went away since it was checked: only a tenant folder
                // absent from a bootstrap path still in place removes the engine. The tenant folder is probed once more
                // after that re-check, so a tree replaced in between (the root restored or swapped for a folder that
                // holds the tenant) is not mistaken for an absence: bootstrap refuses it and keeps the engine.
                if (BootstrapPathFailure(bootstrapPath) is { } failure)
                {
                    return (failure, null);
                }

                return (_attributesOrAbsent(tenantFolder.FullName) is null ? null : TreeChanged, null);
            }

            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                return ("The tenant's bootstrap folder is not a folder.", null);
            }

            if (tenantFolder.LinkTarget is not null)
            {
                return ("The tenant's bootstrap folder is a link, which bootstrap does not follow.", null);
            }

            if (Subfolder(tenantFolder, "templates", out DirectoryInfo templatesFolder) is { } templatesFailure)
            {
                return (templatesFailure, null);
            }

            if (Subfolder(tenantFolder, "mappings", out DirectoryInfo mappingsFolder) is { } mappingsFailure)
            {
                return (mappingsFailure, null);
            }

            return (null, (templatesFolder, mappingsFolder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ("The FHIR integration bootstrap folders cannot be read.", null);
        }
    }

    // Confirms again that the bootstrap path is a folder and not a link, as its first checks did: null when it still is,
    // else why bootstrap refuses it. Throws IOException or UnauthorizedAccessException when that cannot be told.
    private string? BootstrapPathFailure(string bootstrapPath)
    {
        string path = Path.TrimEndingDirectorySeparator(bootstrapPath);
        return _attributesOrAbsent(path) is not { } attributes || !attributes.HasFlag(FileAttributes.Directory) ? NoBootstrapPath
            : new DirectoryInfo(path).LinkTarget is not null ? BootstrapPathIsLink
            : null;
    }

    // Null only when nothing is at the path. Directory.Exists and FileSystemInfo.Exists also answer false for an entry
    // they cannot inspect (access denied, an I/O error), which must not remove the engine in place; reading the attributes
    // tells absence (FileNotFoundException, DirectoryNotFoundException) from those failures, which propagate as
    // UnauthorizedAccessException or IOException.
    internal static FileAttributes? AttributesOrAbsent(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string? Subfolder(DirectoryInfo tenantFolder, string name, out DirectoryInfo folder)
    {
        folder = new DirectoryInfo(Path.Combine(tenantFolder.FullName, name));
        return !folder.Exists ? $"The tenant's bootstrap folder has no {name} folder."
            : folder.LinkTarget is not null ? $"The tenant's {name} folder is a link, which bootstrap does not follow."
            : null;
    }

    // Checks each file by the upload rules. Files with one template id and identical text are one template (the later
    // ones are counted unchanged); with different text they are refused, naming both.
    private (IReadOnlyList<ParsedOpt> Parsed, IReadOnlyList<string> Failures) Parse(IReadOnlyList<BootstrapOptFile> files)
    {
        Dictionary<string, ParsedOpt> byTemplateId = new(StringComparer.Ordinal);
        List<ParsedOpt> parsed = [];
        List<string> failures = [];
        foreach (BootstrapOptFile file in files)
        {
            OpenEhrResult<CatalogTemplate> checkedTemplate = TemplateUploadRules.Check(file.Text, _options);
            if (!checkedTemplate.IsSuccess)
            {
                failures.AddRange(Refused(file, checkedTemplate.Problem));
                continue;
            }

            OperationalTemplate template = checkedTemplate.Value.Template;
            if (byTemplateId.TryGetValue(template.TemplateId, out ParsedOpt? first))
            {
                if (!string.Equals(first.File.Text, file.Text, StringComparison.Ordinal))
                {
                    failures.Add($"The OPT file {file.Name} has the template id of {first.File.Name} with different text.");
                }
            }
            else
            {
                var opt = new ParsedOpt(file, template, checkedTemplate.Value.Revision);
                byTemplateId.Add(template.TemplateId, opt);
                parsed.Add(opt);
            }
        }

        return (parsed, failures);
    }

    // The upload rules' messages are fixed and never quote the template.
    private static IEnumerable<string> Refused(BootstrapOptFile file, OpenEhrProblem problem) =>
        problem is OpenEhrProblem.Invalid invalid
            ? invalid.Errors.Select(error => $"The OPT file {file.Name} is refused: {error}")
            : throw new InvalidOperationException($"Template upload returned an unexpected problem: {problem.GetType().Name}.");

    // A load issue's message can quote the file, so only its file (relative to the mappings folder, as the loader reports
    // it) and position are named. An issue about the folder itself (too many files or links) names the folder, never its
    // absolute path.
    private static List<string> MappingFailures(IReadOnlyList<FhirConnectIssue> issues)
    {
        List<string> failures = [];
        foreach (FhirConnectIssue issue in issues.Where(issue => issue.Severity == FhirConnectIssueSeverity.Fatal))
        {
            if (failures.Count == MaxMappingFailures)
            {
                failures.Add("More mapping files are rejected than are listed.");
                break;
            }

            failures.Add(issue.File.Length == 0 || Path.IsPathRooted(issue.File)
                ? "The tenant's mappings folder is rejected."
                : issue.Line > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"The mapping file mappings/{issue.File} is rejected (line {issue.Line}, column {issue.Column}).")
                    : $"The mapping file mappings/{issue.File} is rejected.");
        }

        return failures;
    }

    // Stores every template the tenant does not have and reserves it and every one it has with the same text for
    // pendingOwner, in one atomic step; one it has with other text is the "differs" failure, in file order.
    private async Task<(int Provisioned, int Unchanged, List<string> Failures)> ProvisionReservedAsync(
        ITemplateLifecycle lifecycle, TenantId tenantId, string pendingOwner, IReadOnlyList<ParsedOpt> parsed, CancellationToken cancellationToken)
    {
        TemplateRecord[] records = [.. parsed.Select(opt => TemplateRecords.New(opt.Template, opt.File.Text, _timeProvider))];
        TemplateProvisionResult result = await lifecycle.ProvisionAsync(tenantId, pendingOwner, records, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TemplateProvisionOutcome> outcomes = result.Outcomes;
        return (
            outcomes.Count(outcome => outcome == TemplateProvisionOutcome.Added),
            outcomes.Count(outcome => outcome == TemplateProvisionOutcome.Existing),
            [.. parsed.Where((_, i) => outcomes[i] == TemplateProvisionOutcome.Differs).Select(Differs)]);
    }

    // Without the lifecycle the store cannot change a template once stored, so nothing needs reserving: the stored text is
    // compared, then each absent template is added through the upload.
    private async Task<(int Provisioned, int Unchanged, List<string> Failures)> ProvisionByUploadAsync(
        TenantId tenantId, IReadOnlyList<ParsedOpt> parsed, CancellationToken cancellationToken)
    {
        (List<ParsedOpt> absent, int unchanged, List<string> storedFailures) = await CompareWithStoreAsync(tenantId, parsed, cancellationToken).ConfigureAwait(false);
        if (storedFailures.Count > 0)
        {
            return (0, unchanged, storedFailures);
        }

        (int provisioned, int alsoUnchanged, List<string> uploadFailures) = await ProvisionAsync(tenantId, absent, cancellationToken).ConfigureAwait(false);
        return (provisioned, unchanged + alsoUnchanged, uploadFailures);
    }

    private async Task<(List<ParsedOpt> Absent, int Unchanged, List<string> Failures)> CompareWithStoreAsync(
        TenantId tenantId, IReadOnlyList<ParsedOpt> parsed, CancellationToken cancellationToken)
    {
        List<ParsedOpt> absent = [];
        List<string> failures = [];
        int unchanged = 0;
        foreach (ParsedOpt opt in parsed)
        {
            TemplateRecord? stored = await _templates.GetAsync(tenantId, opt.Template.TemplateId, cancellationToken).ConfigureAwait(false);
            if (stored is null)
            {
                absent.Add(opt);
            }
            else if (string.Equals(stored.OptXml, opt.File.Text, StringComparison.Ordinal))
            {
                unchanged++;
            }
            else
            {
                failures.Add(Differs(opt));
            }
        }

        return (absent, unchanged, failures);
    }

    private async Task<(int Provisioned, int Unchanged, List<string> Failures)> ProvisionAsync(
        TenantId tenantId, List<ParsedOpt> absent, CancellationToken cancellationToken)
    {
        int provisioned = 0;
        int unchanged = 0;
        List<string> failures = [];
        foreach (ParsedOpt opt in absent)
        {
            switch (await ProvisionOneAsync(tenantId, opt, failures, cancellationToken).ConfigureAwait(false))
            {
                case ProvisionOutcome.Provisioned:
                    provisioned++;
                    break;
                case ProvisionOutcome.Unchanged:
                    unchanged++;
                    break;
            }
        }

        return (provisioned, unchanged, failures);
    }

    // One OPT the tenant did not have at the comparison, added only (a store without the lifecycle). An add that finds the id taken (another request stored
    // it since the comparison) reads what was stored and compares it. A read that finds it gone again (deleted since the
    // add) adds once more; when that add finds the id taken again and the read finds it gone again too, the contention is
    // reported, a fixed failure, rather than retried without bound.
    private async Task<ProvisionOutcome> ProvisionOneAsync(
        TenantId tenantId, ParsedOpt opt, List<string> failures, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            OpenEhrResult<TemplateView> result = await _upload.HandleAsync(
                new UploadTemplateCommand(tenantId, opt.File.Text) { AddOnly = true }, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return ProvisionOutcome.Provisioned;
            }

            switch (result.Problem)
            {
                case OpenEhrProblem.Invalid invalid:
                    // Checked by the same rules above, so only an upload configured with other options refuses here.
                    failures.AddRange(Refused(opt.File, invalid));
                    return ProvisionOutcome.Failed;
                case OpenEhrProblem.AlreadyExists:
                    TemplateRecord? stored = await _templates.GetAsync(tenantId, opt.Template.TemplateId, cancellationToken).ConfigureAwait(false);
                    if (stored is null)
                    {
                        if (attempt < MaxProvisionAttempts)
                        {
                            continue;
                        }

                        failures.Add($"The OPT file {opt.File.Name} could not be provisioned: its template id was taken and freed again concurrently; retry the reload.");
                        return ProvisionOutcome.Failed;
                    }

                    if (string.Equals(stored.OptXml, opt.File.Text, StringComparison.Ordinal))
                    {
                        return ProvisionOutcome.Unchanged;
                    }

                    failures.Add(Differs(opt));
                    return ProvisionOutcome.Failed;
                default:
                    throw new InvalidOperationException($"Template upload returned an unexpected problem: {result.Problem.GetType().Name}.");
            }
        }
    }

    private static string Differs(ParsedOpt opt) =>
        $"The OPT file {opt.File.Name} differs from the tenant's stored template with its template id.";

    private FhirConnectTenantEngine Build(TenantId tenantId, FhirConnectRepository repository, IReadOnlyList<OperationalTemplate> templatesOfEngine)
    {
        var engine = new FhirConnectEngine(
            repository,
            converter: null,
            templatesOfEngine,
            new ToOpenEhrSettings { CarriedSecurityLabels = _settings.CarriedSecurityLabels(tenantId) });
        return new FhirConnectTenantEngine(
            engine,
            templatesOfEngine.Select(template => template.TemplateId).Where(id => repository.FindRootContextsByTemplateId(id).Count > 0));
    }

    // A confirmed absence: no engine is published, then the protection of the engine it removes is released.
    private async Task<OpenEhrResult<FhirConnectBootstrapView>> NoEngineAsync(TenantId tenantId, long ticket, CancellationToken cancellationToken)
    {
        await PublishAsync(tenantId, ticket, engine: null, parsed: [], cancellationToken).ConfigureAwait(false);
        return FhirConnectBootstrapView.NoEngine;
    }

    // Publishes the candidate (an engine built over parsed, or none) unless a bootstrap of the tenant that started later has
    // published already, one bootstrap of the tenant at a time, keeping protected (ProtectionOwner) every template of the
    // engine installed at each step: first the installed engine's templates and the candidate's together, then the
    // candidate is installed, then the protection is narrowed to the candidate's. A template missing or changed since the
    // comparison (its stored revision is not the parse's) is the "differs" failure, with nothing published or protected.
    // Once the protection is in place the installation and the narrowing finish whatever the token says, so a canceled
    // reload never leaves an engine installed whose templates are unprotected; a narrowing that throws leaves the candidate
    // installed and the old templates still protected too, which is safe, and the next reload narrows again.
    private async Task<(bool Installed, IReadOnlyList<string> Failures)> PublishAsync(
        TenantId tenantId, long ticket, FhirConnectTenantEngine? engine, IReadOnlyList<ParsedOpt> parsed, CancellationToken cancellationToken)
    {
        Dictionary<string, TemplateRevision> templates = parsed.ToDictionary(opt => opt.Template.TemplateId, opt => opt.Revision, StringComparer.Ordinal);

        // The decision to publish is made, so the wait is not canceled: a canceled request must not keep an engine a
        // confirmed absence removes, nor fail where there is nothing to protect. The gate is held only for the store calls
        // below, so the wait is short.
        SemaphoreSlim gate = _registry.PublicationGate(tenantId);
        await gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // Checked before anything is protected, so a superseded reload changes neither the engine nor the protection.
            if (_registry.IsSuperseded(tenantId, ticket))
            {
                return (false, []);
            }

            // With no template of its own the candidate adds nothing to the installed engine's protection.
            if (_lifecycle is not null && templates.Count > 0)
            {
                Dictionary<string, TemplateRevision> both = new(_registry.InstalledTemplates(tenantId), StringComparer.Ordinal);
                foreach ((string templateId, TemplateRevision revision) in templates)
                {
                    both[templateId] = revision;
                }

                TemplateProtectionResult protection = await _lifecycle.ProtectAsync(tenantId, ProtectionOwner, both, cancellationToken).ConfigureAwait(false);
                if (!protection.IsSuccess)
                {
                    return (false, Mismatched(protection, parsed));
                }
            }

            bool installed = _registry.TryInstall(tenantId, ticket, engine, templates);
            if (installed && _lifecycle is not null)
            {
                TemplateProtectionResult narrowed = await _lifecycle.ProtectAsync(tenantId, ProtectionOwner, templates, CancellationToken.None).ConfigureAwait(false);
                if (!narrowed.IsSuccess)
                {
                    throw new InvalidOperationException(ProtectionBroken);
                }
            }

            return (installed, []);
        }
        finally
        {
            gate.Release();
        }
    }

    // The candidate's templates whose stored revision is not the parse's, in file order. The installed engine's templates
    // are protected, so none of them can mismatch unless the store broke its protection.
    private static List<string> Mismatched(TemplateProtectionResult protection, IReadOnlyList<ParsedOpt> parsed)
    {
        HashSet<string> mismatched = protection.MismatchedTemplateIds.ToHashSet(StringComparer.Ordinal);
        List<string> failures = [.. parsed.Where(opt => mismatched.Contains(opt.Template.TemplateId)).Select(Differs)];
        return failures.Count == mismatched.Count ? failures : throw new InvalidOperationException(ProtectionBroken);
    }

    private sealed record ParsedOpt(BootstrapOptFile File, OperationalTemplate Template, TemplateRevision Revision);

    private enum ProvisionOutcome
    {
        Provisioned,
        Unchanged,
        Failed,
    }
}
