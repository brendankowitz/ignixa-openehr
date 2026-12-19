// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>A non-negative candidate composition and the OPT it is paired with.</summary>
internal sealed record CnfCandidate(string Source, string TemplateId, string Opt, string OptSha256, IReadOnlyList<CnfVariant>? Variants = null, CnfRefusal? Refusal = null)
{
    /// <summary>The OPT's path under the test output directory.</summary>
    public string OptFile => "cnf/valid_templates/" + Opt;
}
