// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The warning codes the server counts in the <c>OpenEhr-Sdt-Warnings</c> header, in the order it lists them. The first
/// five come from reading or writing a simplified format, the next eight from generating the template's Web Template;
/// <see cref="DiagnosticLimit"/> means the generator stopped recording warnings, so the other counts are of those it
/// recorded. A warning the server does not know is counted as <see cref="Other"/>. Other codes may appear in future and
/// are kept verbatim.
/// </summary>
public static class OpenEhrSdtWarningCodes
{
    public const string ContextOverridden = "context-overridden";

    public const string ContextUnused = "context-unused";

    public const string AssumedReference = "assumed-reference";

    public const string AssumedTerminology = "assumed-terminology";

    public const string DefaultedTime = "defaulted-time";

    public const string UnaddressableChildren = "unaddressable-children";

    public const string UnappliedTemplateConstraint = "unapplied-template-constraint";

    public const string NoTemplateLanguage = "no-template-language";

    public const string MissingTerm = "missing-term";

    public const string DuplicateTermBinding = "duplicate-term-binding";

    public const string UnrecognisedCodeReference = "unrecognised-code-reference";

    public const string UnrepresentedConstraint = "unrepresented-constraint";

    public const string DiagnosticLimit = "diagnostic-limit";

    public const string Other = "other";
}
