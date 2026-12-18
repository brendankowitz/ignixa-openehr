// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Handles <see cref="ListStoredQueriesQuery"/>. A store without the stored query port answers
/// <see cref="OpenEhrProblem.NotSupported"/> before the pattern is read. A pattern of anything but ASCII letters, digits
/// and <c>_ . : -</c>, or longer than <see cref="QualifiedQueryName.MaxLength"/>, is <see cref="OpenEhrProblem.Invalid"/>
/// with a fixed sentence; any other pattern, a name or not, lists what it matches (possibly nothing).
/// </summary>
public sealed class ListStoredQueriesHandler(ITemplateStore templates)
    : IRequestHandler<ListStoredQueriesQuery, OpenEhrResult<IReadOnlyList<StoredQueryView>>>
{
    private const string PatternNotValid = "The query name pattern is not valid.";

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<IReadOnlyList<StoredQueryView>>> HandleAsync(
        ListStoredQueriesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (StoredQueryRules.PortOf(_templates) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(StoredQueryRules.StoreNotSupported);
        }

        if (request.NamePattern is { } pattern && !IsPattern(pattern))
        {
            return new OpenEhrProblem.Invalid([PatternNotValid]);
        }

        IReadOnlyList<StoredQueryRecord> records = await store.ListAsync(request.TenantId, request.NamePattern, cancellationToken);
        return new OpenEhrResult<IReadOnlyList<StoredQueryView>>([.. records.Select(StoredQueryView.From)]);
    }

    private static bool IsPattern(string pattern) =>
        pattern.Length <= QualifiedQueryName.MaxLength
        && pattern.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-');
}
