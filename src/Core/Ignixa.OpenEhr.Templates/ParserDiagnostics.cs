// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

internal static class ParserDiagnostics
{
    // The parser owns the XDocument. All its readers, including the default-value writer,
    // report against nodes of that same document, without ambient/thread-local state. Every element
    // carries the budget in its ParseScope, so a report reads it from the element, or from the parent
    // of a text node or attribute, rather than walking up to the document.
    private static DiagnosticBudget Budget(XObject at) => ParseScope.Of(at as XElement ?? at.Parent!).Budget;

    public static OperationalTemplateParseException Error(XObject at, DiagnosticText reason, Exception? inner = null)
    {
        var info = (IXmlLineInfo)at;
        return Error(Budget(at), reason, info.LineNumber, info.LinePosition, inner);
    }

    public static OperationalTemplateParseException Error(DiagnosticBudget budget, DiagnosticText reason, int line, int position, Exception? inner)
    {
        if (!budget.TrySpend(2 * reason.Length + (inner?.Message.Length ?? 0)))
        {
            return new OperationalTemplateParseException(DiagnosticBudget.Truncated, line, position);
        }

        return new OperationalTemplateParseException(DiagnosticBudget.RenderReserved(reason), line, position, inner);
    }

    public static void Warn(List<OperationalTemplateIssue> issues, XElement at, string code, string? nodeId, DiagnosticText message)
    {
        if (issues.Count >= 1024)
        {
            throw Error(at, "The template exceeds the parser warning limit.");
        }

        var info = (IXmlLineInfo)at;
        DiagnosticText id = $"{nodeId}";
        if (!Budget(at).TrySpend(code.Length + message.Length + id.Length))
        {
            throw new OperationalTemplateParseException(DiagnosticBudget.Truncated, info.LineNumber, info.LinePosition);
        }

        issues.Add(new OperationalTemplateIssue(OperationalTemplateIssueSeverity.Warning, code,
            DiagnosticBudget.RenderReserved(message), info.LineNumber, info.LinePosition,
            nodeId is null ? null : DiagnosticBudget.RenderReserved(id)));
    }
}
