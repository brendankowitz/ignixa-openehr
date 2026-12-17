// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The stable issue codes and fixed messages of web template generation (refusals and warnings).</summary>
internal static class WebTemplateIssueCodes
{
    public const string NodeLimit = "node-limit";
    public const string WorkLimit = "work-limit";
    public const string TextLimit = "text-limit";
    public const string DepthLimit = "depth-limit";
    public const string PathLimit = "path-limit";
    public const string ReferenceLimit = "reference-limit";
    public const string UnresolvedReference = "unresolved-reference";
    public const string InvalidNodeId = "invalid-node-id";
    public const string NoTemplateLanguage = "no-template-language";
    public const string MissingTerm = "missing-term";
    public const string DuplicateTermBinding = "duplicate-term-binding";
    public const string UnrepresentedConstraint = "unrepresented-constraint";
    public const string UnrecognisedCodeReference = "unrecognised-code-reference";
    public const string UnaddressableChildren = "unaddressable-children";

    public const string NodeLimitMessage = "The web template node limit was exceeded.";
    public const string WorkLimitMessage = "The web template work limit was exceeded.";
    public const string TextLimitMessage = "The web template text limit was exceeded.";
    public const string DepthLimitMessage = "The web template depth limit was exceeded.";
    public const string PathLimitMessage = "A web template path is longer than an archetype path may be.";
    public const string ReferenceLimitMessage = "An internal reference follows more references than the limit allows.";
    public const string UnresolvedReferenceMessage = "An internal reference of the template could not be resolved.";
    public const string InvalidNodeIdMessage = "A node id or archetype id of the template cannot be written as a path predicate.";
    public const string NoTemplateLanguageMessage = "The template declares no language; a default language was assumed.";
    public const string MissingTermMessage = "A code has no term in the default language.";
    public const string DuplicateTermBindingMessage = "A node has a second term binding in one terminology; the first one is kept.";
    public const string UnrepresentedConstraintMessage = "A template constraint is not represented in the web template.";
    public const string UnrecognisedCodeReferenceMessage = "A code reference has no recognised form; its text is used as the terminology.";
    public const string UnaddressableChildrenMessage = "The template parser left out part of the template; it is not in the web template.";
    public const string UnappliedTemplateConstraintMessage = "The template parser did not apply a template constraint; the web template does not reflect it.";
    public const string ParserIssueMessage = "The template parser reported an issue with the template.";
}
