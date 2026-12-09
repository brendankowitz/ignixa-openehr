// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Configuration of the openEHR application layer. <see cref="ConfiguredSystemIdProvider"/> validates and snapshots
/// the system ids when it is constructed; the template validation work limits are validated when they are set.
/// </summary>
public sealed class OpenEhrApplicationOptions
{
    /// <summary>
    /// Gets or sets the most work units the template check may spend validating one COMPOSITION against its template
    /// (<see cref="TemplateValidationOptions.MaxWorkUnits"/>). Default: the validator's own default, 100,000. A
    /// COMPOSITION that needs more is <see cref="OpenEhrProblem.Unprocessable"/> (<c>unsupported-constraint</c>).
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
    /// <see cref="TemplateValidationMaxWorkUnitsPerComposition"/>. Default 1,000,000. Once it is spent, the COMPOSITION
    /// being validated and every later one in the command are <see cref="OpenEhrProblem.Unprocessable"/>
    /// (<c>unsupported-constraint</c>), so nothing is committed.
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
    /// Gets or sets the most template findings one command reports, across all its COMPOSITIONs. Default 1,000. The
    /// finding that would exceed it is replaced by one fixed finding at <c>/</c>, and no later COMPOSITION is checked.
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
    /// (256 Ki). The finding that would exceed it is replaced by one fixed finding at <c>/</c>, and no later COMPOSITION
    /// is checked.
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
    /// Gets or sets the most distinct templates the template check looks up for one command. Default 16. A COMPOSITION
    /// naming one more is not checked; one fixed finding at <c>/</c> ends the check instead.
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
}