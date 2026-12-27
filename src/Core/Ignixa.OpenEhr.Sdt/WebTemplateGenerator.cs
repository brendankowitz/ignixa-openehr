// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Generates the web template (<c>application/openehr.wt+json</c>) of an operational template.</summary>
public static class WebTemplateGenerator
{
    /// <summary>
    /// Generates the web template of <paramref name="template"/>. Generation is bounded by the limits in
    /// <paramref name="options"/>; it either returns a complete web template or throws, never a partial one.
    /// The template's parser warnings are copied to <see cref="WebTemplate.Issues"/> at <c>/</c>.
    /// </summary>
    /// <param name="template">The parsed operational template.</param>
    /// <param name="options">Limits and language settings, or <see langword="null"/> for the defaults.</param>
    /// <returns>The web template; non-fatal findings are in <see cref="WebTemplate.Issues"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="template"/> is <see langword="null"/>.</exception>
    /// <exception cref="WebTemplateGenerationException">
    /// A limit was exceeded (<c>depth-limit</c>, <c>node-limit</c>, <c>work-limit</c>, <c>text-limit</c>, <c>path-limit</c>,
    /// <c>reference-limit</c>), an internal reference could not be resolved (<c>unresolved-reference</c>), or a node id
    /// or archetype id cannot be written as a path predicate (<c>invalid-node-id</c>). Reaching
    /// <see cref="WebTemplateOptions.MaxElapsedTime"/> is <c>work-limit</c> at <c>/</c>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <see cref="WebTemplateOptions.CancellationToken"/> was canceled, even while a refusal was being raised; it carries that token.
    /// </exception>
    public static WebTemplate Generate(OperationalTemplate template, WebTemplateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        options ??= new WebTemplateOptions();
        try
        {
            var context = new WebTemplateGenerationContext(template, options);
            CopyParserIssues(template, context);
            var defaults = new WebTemplateDefaultPresets(context);
            var tree = new WebTemplateWalker(context, defaults).Root();
            defaults.ReportUnapplied();
            var templateId = context.ChargeText(template.TemplateId, string.Empty);
            context.Poll();
            return new WebTemplate(templateId, context.DefaultLanguage, context.Languages, tree)
            {
                Issues = context.Diagnostics.Issues,
                Source = template,
                Usage = context.Usage,
            };
        }
        catch (WebTemplateGenerationException)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    /// <summary>Copies each parser warning with its code and a fixed message; the parser's own message names template content.</summary>
    private static void CopyParserIssues(OperationalTemplate template, WebTemplateGenerationContext context)
    {
        foreach (var issue in template.Issues)
        {
            var message = issue.Code switch
            {
                WebTemplateIssueCodes.UnaddressableChildren => WebTemplateIssueCodes.UnaddressableChildrenMessage,
                OperationalTemplateIssue.UnappliedTemplateConstraintCode => WebTemplateIssueCodes.UnappliedTemplateConstraintMessage,
                _ => WebTemplateIssueCodes.ParserIssueMessage,
            };
            context.Warn("/", issue.Code, message);
        }
    }
}
