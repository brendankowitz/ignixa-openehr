// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

internal static class ParserDiagnostics
{
    // The parser owns the tree. All its readers, including the default-value writer, report against
    // nodes of that same tree, without ambient/thread-local state. Every element carries the budget in
    // its ParseScope, so a report reads it from the element, or from the element that owns a text node
    // or attribute; the tree has no parent links to walk.
    private static DiagnosticBudget Budget(TemplateXmlElement at) => ParseScope.Of(at).Budget;

    public static OperationalTemplateParseException Error(TemplateXmlElement at, DiagnosticText reason, Exception? inner = null) =>
        Error(Budget(at), reason, at.Line, at.Position, inner);

    /// <summary>An error at a text node or attribute of <paramref name="owner"/>, at its own line and position.</summary>
    public static OperationalTemplateParseException Error(TemplateXmlElement owner, int line, int position, DiagnosticText reason) =>
        Error(Budget(owner), reason, line, position, inner: null);

    public static OperationalTemplateParseException Error(DiagnosticBudget budget, DiagnosticText reason, int line, int position, Exception? inner)
    {
        if (!budget.TrySpend(2 * reason.Length + (inner?.Message.Length ?? 0)))
        {
            return new OperationalTemplateParseException(DiagnosticBudget.Truncated, line, position);
        }

        return new OperationalTemplateParseException(DiagnosticBudget.RenderReserved(reason), line, position, inner);
    }

    public static void Warn(List<OperationalTemplateIssue> issues, TemplateXmlElement at, string code, string? nodeId, DiagnosticText message)
    {
        if (issues.Count >= 1024)
        {
            throw Error(at, "The template exceeds the parser warning limit.");
        }

        DiagnosticText id = $"{nodeId}";
        if (!Budget(at).TrySpend(code.Length + message.Length + id.Length))
        {
            throw new OperationalTemplateParseException(DiagnosticBudget.Truncated, at.Line, at.Position);
        }

        issues.Add(new OperationalTemplateIssue(OperationalTemplateIssueSeverity.Warning, code,
            DiagnosticBudget.RenderReserved(message), at.Line, at.Position,
            nodeId is null ? null : DiagnosticBudget.RenderReserved(id)));
    }
}
