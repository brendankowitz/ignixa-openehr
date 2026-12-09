// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>An occurrence inside a resource (top-level or contained) written by <paramref name="Writer"/>.</summary>
internal sealed record WriterPosition(FhirTargetWriter Writer, FhirWriteTarget Target) : FhirPosition
{
    public override string PathText => Target.ToString();

    public override SecuritySite SecuritySite => SecurityTarget.SiteOf(Target.Node);

    public override void Withhold(FhirWriteOrigin origin, string path) => Writer.Withhold(Target.Node, origin, path);
}
