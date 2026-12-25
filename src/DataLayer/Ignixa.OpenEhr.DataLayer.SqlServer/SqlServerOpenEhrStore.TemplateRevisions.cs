// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The commit's template-revision enforcement: <see cref="ContributionWrite.ExpectedTemplates"/> is covered by the
/// captured compositions, compared with the stored revisions last among the preconditions, and every stored composition
/// version is recorded in <c>dbo.CompositionTemplateReference</c> in the same transaction, whether or not a map was stated.
/// </summary>
/// <remarks>
/// Commits and every template change (replace, delete, add, provision, protect) take the tenant's exclusive write lock
/// (<see cref="RunInWriteTransactionAsync{T}"/>), so no change can apply between the comparison and the reference rows.
/// </remarks>
public sealed partial class SqlServerOpenEhrStore : IEnforcesTemplateRevisions
{
    // Match the canonical RM writer's nesting limit (RmJson.MaxDepth).
    private static readonly JsonDocumentOptions TemplateReferenceDocumentOptions = new() { MaxDepth = 256 };

    private const string InsertTemplateReferenceSql =
        """
        INSERT INTO dbo.CompositionTemplateReference (TenantId, EhrId, ObjectUid, TrunkVersion, TemplateId)
        VALUES (@tenantId, @ehrId, @objectUid, @trunkVersion, @templateId);
        """;

    /// <summary>
    /// A programmer error, checked on the captured versions before connecting and before any typed result: when a map is
    /// stated, every composition names a template the writer validated it against.
    /// </summary>
    /// <exception cref="ArgumentException">A captured composition names a template that is not a key of the map.</exception>
    private static void ThrowIfTemplatesNotCovered(ContributionWrite contribution, CapturedVersion[] versions)
    {
        if (contribution.ExpectedTemplates is not { } expected)
        {
            return;
        }

        if (versions.Any(version => CompositionTemplateId(version) is { } templateId && !expected.ContainsKey(templateId)))
        {
            throw new ArgumentException(
                "A composition of the contribution names a template that is not among its expected templates.", nameof(contribution));
        }
    }

    /// <summary>
    /// Compares every stated template with its stored revision, in ordinal order of template id so the one reported does
    /// not depend on how the map enumerates. A template that is not stored differs.
    /// </summary>
    /// <returns>The first differing template, or <see langword="null"/> when none differs or no map was stated.</returns>
    private static async Task<CommitResult?> CheckTemplateRevisionsAsync(
        SqlTransaction transaction, TenantId tenantId, ContributionWrite contribution, CancellationToken cancellationToken)
    {
        if (contribution.ExpectedTemplates is not { } expected)
        {
            return null;
        }

        foreach ((string templateId, var revision) in expected.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var stored = await ReadTemplateRevisionAsync(transaction, tenantId, templateId, cancellationToken);
            if (stored is not { } current || !current.Revision.AsSpan().SequenceEqual(Convert.FromHexString(revision.Value)))
            {
                return new CommitResult.TemplateChanged(templateId);
            }
        }

        return null;
    }

    /// <summary>Records the template of every composition version the commit stored, once its version row exists.</summary>
    private static async Task WriteTemplateReferencesAsync(
        SqlTransaction transaction,
        TenantId tenantId,
        ContributionWrite contribution,
        CapturedVersion[] versions,
        CancellationToken cancellationToken)
    {
        foreach (CapturedVersion version in versions)
        {
            if (CompositionTemplateId(version) is { } templateId)
            {
                await ExecuteAsync(
                    transaction,
                    tenantId,
                    InsertTemplateReferenceSql,
                    cancellationToken,
                    SqlParameters.UniqueIdentifier("@ehrId", contribution.EhrId),
                    SqlParameters.UniqueIdentifier("@objectUid", version.ObjectUid),
                    SqlParameters.Int("@trunkVersion", version.TrunkVersion),
                    SqlParameters.NVarCharMax("@templateId", templateId));
            }
        }
    }

    /// <summary>
    /// A composition's <c>archetype_details.template_id.value</c> read from its captured JSON; <see langword="null"/> for
    /// any other version or when the value is not a JSON string (the rule of the migration that backfilled the references).
    /// </summary>
    private static string? CompositionTemplateId(CapturedVersion version)
    {
        if (version.Kind != VersionedObjectKind.Composition || version.DataJson is null)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(version.DataJson, TemplateReferenceDocumentOptions);
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("archetype_details", out JsonElement details)
            && details.ValueKind == JsonValueKind.Object
            && details.TryGetProperty("template_id", out JsonElement id)
            && id.ValueKind == JsonValueKind.Object
            && id.TryGetProperty("value", out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
