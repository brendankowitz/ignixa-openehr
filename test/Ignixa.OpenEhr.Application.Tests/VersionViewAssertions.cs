// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests;

public static class VersionViewAssertions
{
    public static void ShouldHaveAudit(
        VersionView version, string committer, string? description, string changeTypeCode, string changeTypeRubric)
    {
        version.CommitAudit.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe(committer);
        if (description is null)
        {
            version.CommitAudit.Description.ShouldBeNull();
        }
        else
        {
            version.CommitAudit.Description.ShouldNotBeNull().Value.ShouldBe(description);
        }

        version.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(changeTypeCode);
        version.CommitAudit.ChangeType.DefiningCode.TerminologyId!.Value.ShouldBe("openehr");
        version.CommitAudit.ChangeType.Value.ShouldBe(changeTypeRubric);
    }
}