// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The result of one descent step: the matching child nodes in document order, or the reference issue that
/// made the step unanswerable. A failed step has no nodes, because an anonymous reference that cannot be
/// resolved might or might not have matched.
/// </summary>
internal sealed class TemplateDescent
{
    private TemplateDescent(IReadOnlyList<TemplateNode> nodes, TemplateReferenceIssue? issue)
    {
        Nodes = nodes;
        Issue = issue;
    }

    /// <summary>The matching nodes; empty when no child matches or when <see cref="Issue"/> is set.</summary>
    public IReadOnlyList<TemplateNode> Nodes { get; }

    public TemplateReferenceIssue? Issue { get; }

    public static TemplateDescent Success(IReadOnlyList<TemplateNode> nodes) => new(nodes, issue: null);

    public static TemplateDescent Failure(TemplateReferenceIssue issue) => new([], issue);
}
