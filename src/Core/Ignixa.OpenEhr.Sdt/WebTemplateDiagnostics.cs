// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Collects the non-fatal warnings of one generation, bounded so a hostile template cannot grow them without limit.</summary>
internal sealed class WebTemplateDiagnostics
{
    public const int MaxWarnings = 1024;

    internal const string LimitCode = "diagnostic-limit";
    private const string Ellipsis = "...";

    private readonly List<WebTemplateIssue> _issues = [];
    private bool _limitReached;

    public IReadOnlyList<WebTemplateIssue> Issues => _issues;

    /// <summary>Clips <paramref name="path"/> to <see cref="WebTemplateIssue.MaxPathLength"/> code units, ending <c>...</c>, without splitting a surrogate pair.</summary>
    public static string ClipPath(string path)
    {
        if (path.Length <= WebTemplateIssue.MaxPathLength)
        {
            return path;
        }

        var keep = WebTemplateIssue.MaxPathLength - Ellipsis.Length;
        if (char.IsHighSurrogate(path[keep - 1]))
        {
            keep--;
        }

        return string.Concat(path.AsSpan(0, keep), Ellipsis);
    }

    /// <summary>
    /// Records a warning. The first warning past <see cref="MaxWarnings"/> becomes one final
    /// <c>diagnostic-limit</c> warning and later ones are dropped.
    /// </summary>
    public void Warn(string path, string code, string message)
    {
        if (_limitReached)
        {
            return;
        }

        if (_issues.Count == MaxWarnings)
        {
            _limitReached = true;
            _issues.Add(new WebTemplateIssue("/", LimitCode, "The diagnostic limit was exceeded."));
            return;
        }

        _issues.Add(new WebTemplateIssue(path, code, message));
    }
}
