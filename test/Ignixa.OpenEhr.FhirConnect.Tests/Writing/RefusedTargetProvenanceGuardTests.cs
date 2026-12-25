// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Expressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public sealed class RefusedTargetProvenanceGuardTests
{
    private static readonly TargetProvenance Observation = new(TargetProvenanceKind.Resource, "Observation");

    [Theory]
    [InlineData("code", false)]
    [InlineData("meta", true)]
    public void GivenAFocuslessChild_WhenTracing_ThenTheReceiverDoesNotProveItsProvenance(string name, bool fromCode)
    {
        var receiver = fromCode ? Observation.Step("code") : Observation;

        RefusedTargetVisitor.Trace(new ChildExpression(null, name), receiver).ShouldBe(default);
    }

    [Fact]
    public void GivenUnmatchedClosesBeforeDeepNesting_WhenClassifyingOnASmallStack_ThenThePathIsNotOrdinary()
    {
        var path = new string(')', 100) + new string('(', 108) + "code" + new string(')', 108);
        bool? ordinary = null;
        var thread = new Thread(() => ordinary = RefusedTargetVisitor.IsOrdinary(path, Observation), maxStackSize: 256 * 1024);

        thread.Start();
        thread.Join();

        ordinary.ShouldBe(false);
    }
}
