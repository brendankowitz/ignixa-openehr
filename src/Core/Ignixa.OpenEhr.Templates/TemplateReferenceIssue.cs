// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// An ARCHETYPE_INTERNAL_REF that could not be followed. <see cref="Reference"/> is the innermost reference
/// that failed, which is not the one at the descent step when the failure is in a reference its target
/// path passes through.
/// </summary>
internal sealed record TemplateReferenceIssue(
    TemplateReferenceIssueKind Kind, ArchetypeInternalRef Reference, CArchetypeRoot Scope, DiagnosticText Detail)
{
    public DiagnosticText Describe()
    {
        DiagnosticText target = Target();
        return $"ARCHETYPE_INTERNAL_REF {Reference.RmTypeName} {Reference.NodeId ?? "without node id"} to {target} in {Scope.ArchetypeId}: {Detail}.";
    }

    private DiagnosticText Target()
    {
        if (Reference.TargetPath.Length > TemplateConstraintResolver.MaxTargetPathLength)
        {
            return "(overlong target path)";
        }

        return $"'{Reference.TargetPath}'";
    }
}
