// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>One allowance per operation for reported diagnostics, including a reserved terminal issue.</summary>
internal sealed class DiagnosticBudget(int limit = DiagnosticBudget.DefaultLimit)
{
    internal const int DefaultLimit = 256 * 1024;
    internal const string Truncated = "The diagnostic text limit was exceeded.";
    internal const string Code = "diagnostic-limit";
    // Also covers the position prefix of a parser exception, including two ten-digit coordinates.
    internal const int Reserve = 160;
    private int _remaining = limit - Reserve;

    public DiagnosticBudget Snapshot() => new(_remaining + Reserve);

    // A replacement discards all prior reservations and is terminal: it can also use the reserve.
    public bool FitsAsOnlyFinding(long characters) => characters <= limit;

    public bool TrySpend(long characters)
    {
        if (characters > _remaining)
        {
            _remaining = -1;
            return false;
        }

        _remaining -= (int)characters;
        return true;
    }

    public bool TryRender(DiagnosticPath path, string code, DiagnosticText message, out string renderedPath, out string renderedMessage)
    {
        if (!TrySpend(path.Length + code.Length + message.Length))
        {
            renderedPath = "/";
            renderedMessage = Truncated;
            return false;
        }

        renderedPath = RenderReserved(path);
        renderedMessage = RenderReserved(message);
        return true;
    }

    internal static string RenderReserved(DiagnosticPath path) =>
        string.Create((int)path.Length, path, static (span, value) => value.Write(span));

    internal static string RenderReserved(DiagnosticText text) =>
        string.Create((int)text.Length, text, static (span, value) => value.Write(span));

    public static string Single(DiagnosticText text)
    {
        var budget = new DiagnosticBudget();
        return budget.TrySpend(text.Length) ? RenderReserved(text) : Truncated;
    }
}
