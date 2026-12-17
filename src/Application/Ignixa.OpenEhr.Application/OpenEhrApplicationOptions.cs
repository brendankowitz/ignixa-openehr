// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Configuration of the openEHR application layer. <see cref="ConfiguredSystemIdProvider"/> validates and snapshots
/// the system ids when it is constructed; the template validation limits, the template catalog's bound and the template id
/// length limit are validated when they are set.
/// </summary>
public sealed class OpenEhrApplicationOptions
{
    /// <summary>
    /// Gets or sets the most work units the template check may spend validating one COMPOSITION against its template
    /// (<see cref="TemplateValidationOptions.MaxWorkUnits"/>). Default: the validator's own default, 100,000. A
    /// COMPOSITION that needs more gets the fixed work-limit finding (<c>unsupported-constraint</c>), so the command is
    /// <see cref="OpenEhrProblem.Unprocessable"/>; the check stops there, and the command's remaining versions are not
    /// checked.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateValidationMaxWorkUnitsPerComposition
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = new TemplateValidationOptions().MaxWorkUnits;

    /// <summary>
    /// Gets or sets the most work units the template check may spend on one command: every COMPOSITION of a direct
    /// <c>POST</c> or <c>PUT</c>, or of a contribution, shares this budget, each also within
    /// <see cref="TemplateValidationMaxWorkUnitsPerComposition"/>. Default 1,000,000. Once it is spent, a COMPOSITION's
    /// work-limit finding (<c>unsupported-constraint</c>) is reported only when a validator work charge is denied for
    /// it: the command is then <see cref="OpenEhrProblem.Unprocessable"/>, nothing is committed, the check stops at that
    /// COMPOSITION, and the remaining versions are not checked. A COMPOSITION whose check fails before any work charge
    /// keeps its own findings instead, and the check goes on: one that names no template or a template the tenant has
    /// not provisioned (no validator call at all), or one whose template's findings reach the validator's diagnostic
    /// limit before its first charge.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateValidationMaxWorkUnitsPerCommand
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 1_000_000;

    /// <summary>
    /// Gets or sets the most template findings one command reports, across all its COMPOSITIONs, so a command of many
    /// COMPOSITIONs cannot retain the validator's per-COMPOSITION diagnostic text once per COMPOSITION. Default 1,000.
    /// The finding that would exceed it, and every later one of its COMPOSITION, is replaced by one fixed finding at
    /// <c>/</c> (not counted), and the remaining versions are not checked: their templates are neither read nor
    /// validated. The command is <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateValidationMaxFindingsPerCommand
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 1_000;

    /// <summary>
    /// Gets or sets the most characters of template findings one command reports, across all its COMPOSITIONs and
    /// counting each finding as reported (with a contribution version's <c>versions[i]: </c> label). Default 262,144
    /// (256 Ki), the validator's own diagnostic text limit for one COMPOSITION. The finding that would exceed it, and
    /// every later one of its COMPOSITION, is replaced by one fixed finding at <c>/</c> (not counted), and the remaining
    /// versions are not checked: their templates are neither read nor validated. The command is
    /// <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateValidationMaxFindingCharactersPerCommand
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 256 * 1024;

    /// <summary>
    /// Gets or sets the most distinct template ids the template check looks up for one command, so one command cannot
    /// make the server read and parse many cold templates. Default 16. Each distinct id is looked up once, however many
    /// versions name it, and counts whether or not the tenant has provisioned it. A COMPOSITION naming one more id is
    /// not checked and its template is not read: one fixed finding at <c>/</c> ends the check, the remaining versions are
    /// not checked, and the command is <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateValidationMaxTemplatesPerCommand
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 16;

    /// <summary>
    /// Gets or sets the most parsed templates, across all tenants, the <see cref="Templates.TemplateCatalog"/> keeps,
    /// so the tenants' templates cannot make the server hold every parse it has made. Default 256. Read once, when the
    /// catalog is constructed. Only templates the catalog holds count: a load still reading the store or parsing does
    /// not, and is never evicted. When one more is held, the least recently used one (by lookup, load or upload) is
    /// evicted; a later lookup of it reads the store and parses again.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateCatalogMaxEntries
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 256;

    /// <summary>
    /// Gets or sets the most UTF-8 bytes a template id may have. Default 256. Counted as
    /// <see cref="System.Text.Encoding.GetByteCount(string)"/> of <see cref="System.Text.Encoding.UTF8"/> over the
    /// parsed template id (the id as the parser read it, which is the id stored), so a multibyte character counts as
    /// its bytes, not as one. An upload whose template id is longer is <see cref="OpenEhrProblem.Invalid"/>, with a
    /// fixed message that does not quote the id, before anything is stored. The same option bounds the
    /// <c>template_id</c> route segment of the API (task 18), so an upload never stores an id the read route refuses.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int TemplateIdMaxUtf8Bytes
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 256;

    /// <summary>
    /// Gets or sets what an upload (<c>POST /definition/template/adl1.4</c>) of a template id the tenant already has does.
    /// Default <see cref="TemplateReuploadPolicy.ReplaceUnreferenced"/>: the stored text uploaded again succeeds and changes
    /// nothing, and different text replaces the template while no stored composition uses it, when the storage can replace
    /// templates (the template store implements <see cref="Domain.ITemplateLifecycle"/> and the unit of work declares
    /// <see cref="Domain.IEnforcesTemplateRevisions"/>); otherwise the upload is <see cref="OpenEhrProblem.AlreadyExists"/>.
    /// <see cref="TemplateReuploadPolicy.Reject"/> refuses every upload of a taken id.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is not a named policy.</exception>
    public TemplateReuploadPolicy TemplateReupload
    {
        get;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The template re-upload policy is not a named policy.");
            }

            field = value;
        }
    } = TemplateReuploadPolicy.ReplaceUnreferenced;

    /// <summary>
    /// Gets or sets the system id of tenants without an entry in <see cref="TenantSystemIds"/>. It becomes the
    /// <c>creating_system_id</c> of every version uid the server mints, so it must be what Rm accepts there: a
    /// <see cref="Rm.HierObjectId"/> root with no <c>::</c> extension, that is a UID (a UUID, an ISO OID or an
    /// INTERNET_ID: dot-separated, non-empty labels of ASCII letters and digits, with hyphens or underscores inside a
    /// label, such as <c>EMR_APP</c>). Anything else is rejected when <see cref="ConfiguredSystemIdProvider"/> is
    /// constructed.
    /// </summary>
    public string DefaultSystemId { get; set; } = "ignixa-openehr";

    /// <summary>
    /// Gets the system id of each tenant (by tenant number) that does not use <see cref="DefaultSystemId"/>. Each id
    /// follows the same UID rule as <see cref="DefaultSystemId"/>.
    /// </summary>
    public IDictionary<int, string> TenantSystemIds { get; } = new Dictionary<int, string>();

    /// <summary>Gets or sets the name of the committer recorded when a commit supplies none.</summary>
    public string DefaultCommitterName { get; set; } = "Ignixa openEHR";

    /// <summary>
    /// Gets or sets the <c>fetch</c> an AQL query runs with when the request gives none and the query has no
    /// <c>LIMIT</c>, so a bare <c>SELECT</c> cannot return every row; the RESULT_SET then reports it as the applied
    /// <c>fetch</c>. Default null: off, so such a query is unbounded (but still bound by the store's own limits). Must not
    /// exceed <see cref="AqlMaxFetch"/> when both are set; the pair is checked when the container is built.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? AqlDefaultFetch
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    /// <summary>
    /// Gets or sets the largest <c>fetch</c> an AQL request may ask for: a request above it is
    /// <see cref="OpenEhrProblem.Invalid"/> and nothing runs. Default null: off.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? AqlMaxFetch
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    /// <summary>
    /// Gets or sets the largest <c>LIMIT</c> an AQL query may state: a query with a larger one is
    /// <see cref="OpenEhrProblem.Invalid"/> and nothing runs. A query with no <c>LIMIT</c> is not affected (see
    /// <see cref="AqlDefaultFetch"/>). Default null: off.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int? AqlMaxLimit
    {
        get;
        set
        {
            field = RequirePositive(value);
        }
    }

    private static int? RequirePositive(int? value)
    {
        if (value is { } number)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number, nameof(value));
        }

        return value;
    }
}