// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// Optional version and audit details for a write, sent as the <c>openehr-version</c> and <c>openehr-audit-details</c>
/// headers. Unset fields are omitted and the server applies its defaults. Every value must be non-empty printable
/// ASCII, because it travels in an HTTP header; quotes and backslashes are escaped on the wire.
/// </summary>
public sealed class OpenEhrCommitMetadata
{
    private readonly string? _lifecycleStateCode;
    private readonly string? _changeTypeCode;
    private readonly string? _description;
    private readonly string? _committerName;
    private readonly string? _systemId;

    /// <summary>The openehr terminology code of the version lifecycle state, e.g. <c>532</c> (complete).</summary>
    /// <exception cref="ArgumentException">The value is empty or not printable ASCII.</exception>
    public string? LifecycleStateCode { get => _lifecycleStateCode; init => _lifecycleStateCode = Checked(value); }

    /// <summary>The openehr terminology code of the audit change type, e.g. <c>249</c> (creation).</summary>
    /// <exception cref="ArgumentException">The value is empty or not printable ASCII.</exception>
    public string? ChangeTypeCode { get => _changeTypeCode; init => _changeTypeCode = Checked(value); }

    /// <exception cref="ArgumentException">The value is empty or not printable ASCII.</exception>
    public string? Description { get => _description; init => _description = Checked(value); }

    /// <exception cref="ArgumentException">The value is empty or not printable ASCII.</exception>
    public string? CommitterName { get => _committerName; init => _committerName = Checked(value); }

    public OpenEhrCommitterReference? Committer { get; init; }

    /// <exception cref="ArgumentException">The value is empty or not printable ASCII.</exception>
    public string? SystemId { get => _systemId; init => _systemId = Checked(value); }

    internal string? VersionHeader => LifecycleStateCode is null ? null : "lifecycle_state.code_string=" + HeaderText.Quote(LifecycleStateCode);

    /// <summary>The audit header with its parameters in the order the REST specification lists them, or null when none is set.</summary>
    internal string? AuditHeader
    {
        get
        {
            var parts = new List<string>(7);
            Add(parts, "change_type.code_string", ChangeTypeCode);
            Add(parts, "description.value", Description);
            Add(parts, "committer.name", CommitterName);
            Add(parts, "committer.external_ref.id", Committer?.Id);
            Add(parts, "committer.external_ref.namespace", Committer?.Namespace);
            Add(parts, "committer.external_ref.type", Committer?.Type);
            Add(parts, "system_id", SystemId);
            return parts.Count == 0 ? null : string.Join(',', parts);
        }
    }

    private static void Add(List<string> parts, string name, string? value)
    {
        if (value is not null)
        {
            parts.Add(name + "=" + HeaderText.Quote(value));
        }
    }

    private static string? Checked(string? value) => value is null || HeaderText.IsPrintable(value)
        ? value
        : throw new ArgumentException("The value must be non-empty printable ASCII.", nameof(value));
}
