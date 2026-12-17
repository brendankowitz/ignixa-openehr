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
/// id must have identical text; a template the tenant already has must have identical text (ordinal); and
/// <c>mappings/**</c> is loaded with the default load options, a fatal load issue rejecting it. So a predictable refusal
/// stores nothing. Then each template the tenant does not have is provisioned through <see cref="UploadTemplateCommand"/>.
/// A template the tenant has is never changed or removed. Provisioning itself is not atomic: when it is canceled, the
/// templates provisioned before stay provisioned, and the next bootstrap finds them unchanged. A template another request
/// uploads under an absent template id between the comparison and the provisioning is decided by the upload's re-upload
/// policy (<see cref="OpenEhrApplicationOptions.TemplateReupload"/>): the same text is provisioned (the stored template is
/// kept); other text is a failure with <see cref="TemplateReuploadPolicy.Reject"/>, or when the storage cannot replace
/// templates or a stored composition already uses it, and is otherwise replaced by the tenant's OPT file, the text the
/// engine is built over. Finally the engine is built over the mappings and every bootstrapped template, with
/// the tenant's carried security labels and the default data-type converter, and installed (see
/// <see cref="FhirConnectEngineRegistry"/> for how overlapping bootstraps are ordered).
/// </para>
/// <para>
/// Any failure is <see cref="OpenEhrProblem.Invalid"/>, listing every failure found by the step that failed (at most
/// <see cref="MaxMappingFailures"/> mapping failures), and installs nothing, so the engine in place is kept. Each failure
/// is a fixed sentence naming a file relative to the tenant folder and, for an OPT that does not parse or a rejected
/// mapping file, the line and position: never a parser's or loader's message, which can quote the file, never an absolute
/// path and never an exception's message. A folder that cannot be listed or a file that cannot be read (an
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>) is such a failure, so the engine in place is
/// kept then too.
/// </para>
/// </remarks>
public sealed class BootstrapFhirConnectHandler
    : IRequestHandler<BootstrapFhirConnectCommand, OpenEhrResult<FhirConnectBootstrapView>>
{
    /// <summary>The most rejected mapping files a failure lists.</summary>
    public const int MaxMappingFailures = 100;

    private const string NotConfigured = "FHIR Connect is not configured for this tenant.";
    private const string NoBootstrapPath = "The FHIR integration bootstrap path does not exist.";
    private const string BootstrapPathIsLink = "The FHIR integration bootstrap path is a link, which bootstrap does not follow.";
    private const string TreeChanged = "The FHIR integration bootstrap folders changed during the reload; retry it.";

    private readonly FhirIntegrationSettings _settings;
    private readonly ITemplateStore _templates;
    private readonly IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> _upload;
    private readonly FhirConnectEngineRegistry _registry;
    private readonly OpenEhrApplicationOptions _options;
    private readonly Func<string, FileAttributes?> _attributesOrAbsent;

    public BootstrapFhirConnectHandler(
        FhirIntegrationSettings settings,
        ITemplateStore templates,
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload,
        FhirConnectEngineRegistry registry,
        OpenEhrApplicationOptions options)
        : this(settings, templates, upload, registry, options, AttributesOrAbsent)
    {
    }

    /// <param name="settings">The FHIR integration settings.</param>
    /// <param name="templates">The template store.</param>
    /// <param name="upload">The upload handler templates are provisioned through.</param>
    /// <param name="registry">The registry the engine is installed in.</param>
    /// <param name="options">The application options.</param>
    /// <param name="attributesOrAbsent">
    /// Reads the attributes of the entry at a path, as <see cref="AttributesOrAbsent"/> does on the real file system:
    /// null only when nothing is there, and an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when whether anything is there cannot be told. Tests replace it to make the file system change or fail at a
    /// chosen probe.
    /// </param>
    internal BootstrapFhirConnectHandler(
        FhirIntegrationSettings settings,
        ITemplateStore templates,
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload,
        FhirConnectEngineRegistry registry,
        OpenEhrApplicationOptions options,
        Func<string, FileAttributes?> attributesOrAbsent)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
        _upload = upload ?? throw new ArgumentNullException(nameof(upload));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _attributesOrAbsent = attributesOrAbsent ?? throw new ArgumentNullException(nameof(attributesOrAbsent));
    }

    public async Task<OpenEhrResult<FhirConnectBootstrapView>> HandleAsync(BootstrapFhirConnectCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        TenantId tenantId = request.TenantId;
        if (!_settings.TryGetTenant(tenantId, out _))
        {
            return new OpenEhrProblem.NotSupported(NotConfigured);
        }

        long ticket = _registry.NextTicket();
        if (_settings.BootstrapPath is not { } bootstrapPath)
        {
            return NoEngine(tenantId, ticket);
        }

        if (!Directory.Exists(bootstrapPath))
        {
            return Invalid(NoBootstrapPath);
        }

        DirectoryInfo templatesFolder;
        DirectoryInfo mappingsFolder;
        try
        {
            // Without a final separator, so that the path names the link itself rather than the folder it points to.
            if (new DirectoryInfo(Path.TrimEndingDirectorySeparator(bootstrapPath)).LinkTarget is not null)
            {
                return Invalid(BootstrapPathIsLink);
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
                    return Invalid(failure);
                }

                return _attributesOrAbsent(tenantFolder.FullName) is null ? NoEngine(tenantId, ticket) : Invalid(TreeChanged);
            }

            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                return Invalid("The tenant's bootstrap folder is not a folder.");
            }

            if (tenantFolder.LinkTarget is not null)
            {
                return Invalid("The tenant's bootstrap folder is a link, which bootstrap does not follow.");
            }

            if (Subfolder(tenantFolder, "templates", out templatesFolder) is { } templatesFailure)
            {
                return Invalid(templatesFailure);
            }

            if (Subfolder(tenantFolder, "mappings", out mappingsFolder) is { } mappingsFailure)
            {
                return Invalid(mappingsFailure);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Invalid("The FHIR integration bootstrap folders cannot be read.");
        }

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

        (List<ParsedOpt> absent, int unchanged, List<string> storedFailures) = await CompareWithStoreAsync(tenantId, parsed, cancellationToken).ConfigureAwait(false);
        if (storedFailures.Count > 0)
        {
            return new OpenEhrProblem.Invalid(storedFailures);
        }

        (int provisioned, int alsoUnchanged, List<string> uploadFailures) = await ProvisionAsync(tenantId, absent, cancellationToken).ConfigureAwait(false);
        if (uploadFailures.Count > 0)
        {
            return new OpenEhrProblem.Invalid(uploadFailures);
        }

        FhirConnectTenantEngine engine = Build(tenantId, mappings.Repository, parsed);
        bool installed = _registry.TryInstall(tenantId, ticket, engine);
        FhirConnectRepository repository = mappings.Repository;
        return new FhirConnectBootstrapView(
            installed,
            provisioned,
            unchanged + alsoUnchanged + (files.Count - parsed.Count),
            repository.Models.Count + repository.Extensions.Count + repository.Contexts.Count,
            engine.TemplateIds.Count,
            mappings.Issues.Count);
    }

    private static OpenEhrProblem.Invalid Invalid(string failure) => new([failure]);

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
            OpenEhrResult<OperationalTemplate> checkedTemplate = TemplateUploadRules.Check(file.Text, _options);
            if (!checkedTemplate.IsSuccess)
            {
                failures.AddRange(Refused(file, checkedTemplate.Problem));
                continue;
            }

            OperationalTemplate template = checkedTemplate.Value;
            if (byTemplateId.TryGetValue(template.TemplateId, out ParsedOpt? first))
            {
                if (!string.Equals(first.File.Text, file.Text, StringComparison.Ordinal))
                {
                    failures.Add($"The OPT file {file.Name} has the template id of {first.File.Name} with different text.");
                }
            }
            else
            {
                var opt = new ParsedOpt(file, template);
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
            OpenEhrResult<TemplateView> result = await _upload.HandleAsync(new UploadTemplateCommand(tenantId, opt.File.Text), cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                provisioned++;
                continue;
            }

            switch (result.Problem)
            {
                case OpenEhrProblem.Invalid invalid:
                    // Checked by the same rules above, so only an upload configured with other options refuses here.
                    failures.AddRange(Refused(opt.File, invalid));
                    break;
                case OpenEhrProblem.AlreadyExists:
                    // Provisioned concurrently since the comparison: compare again with what was stored.
                    TemplateRecord stored = await _templates.GetAsync(tenantId, opt.Template.TemplateId, cancellationToken).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("The template store reported a template id as taken and then had no template with it.");
                    if (string.Equals(stored.OptXml, opt.File.Text, StringComparison.Ordinal))
                    {
                        unchanged++;
                    }
                    else
                    {
                        failures.Add(Differs(opt));
                    }

                    break;
                default:
                    throw new InvalidOperationException($"Template upload returned an unexpected problem: {result.Problem.GetType().Name}.");
            }
        }

        return (provisioned, unchanged, failures);
    }

    private static string Differs(ParsedOpt opt) =>
        $"The OPT file {opt.File.Name} differs from the tenant's stored template with its template id.";

    private FhirConnectTenantEngine Build(TenantId tenantId, FhirConnectRepository repository, IReadOnlyList<ParsedOpt> parsed)
    {
        OperationalTemplate[] templatesOfEngine = [.. parsed.Select(opt => opt.Template)];
        var engine = new FhirConnectEngine(
            repository,
            converter: null,
            templatesOfEngine,
            new ToOpenEhrSettings { CarriedSecurityLabels = _settings.CarriedSecurityLabels(tenantId) });
        return new FhirConnectTenantEngine(
            engine,
            templatesOfEngine.Select(template => template.TemplateId).Where(id => repository.FindRootContextsByTemplateId(id).Count > 0));
    }

    private OpenEhrResult<FhirConnectBootstrapView> NoEngine(TenantId tenantId, long ticket)
    {
        _registry.TryInstall(tenantId, ticket, engine: null);
        return FhirConnectBootstrapView.NoEngine;
    }

    private sealed record ParsedOpt(BootstrapOptFile File, OperationalTemplate Template);
}
