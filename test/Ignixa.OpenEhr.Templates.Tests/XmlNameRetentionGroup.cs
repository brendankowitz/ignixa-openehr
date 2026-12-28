// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Runs the name retention tests on their own, after every parallel test of the assembly has finished.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class XmlNameRetentionGroup
{
    public const string Name = "XML name retention, run alone";
}
