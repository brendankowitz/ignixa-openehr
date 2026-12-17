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
    public const string NoTemplateLanguage = "no-template-language";
    public const string MissingTerm = "missing-term";
    public const string UnrepresentedConstraint = "unrepresented-constraint";
    public const string UnrecognisedCodeReference = "unrecognised-code-reference";

    public const string NodeLimitMessage = "The web template node limit was exceeded.";
    public const string WorkLimitMessage = "The web template work limit was exceeded.";
    public const string TextLimitMessage = "The web template text limit was exceeded.";
    public const string NoTemplateLanguageMessage = "The template declares no language; a default language was assumed.";
    public const string MissingTermMessage = "A code has no term in the default language.";
    public const string UnrepresentedConstraintMessage = "A template constraint is not represented in the web template.";
    public const string UnrecognisedCodeReferenceMessage = "A code reference has no recognised form; its text is used as the terminology.";
}
