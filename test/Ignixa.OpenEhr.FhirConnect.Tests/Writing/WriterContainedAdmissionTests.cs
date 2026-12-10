// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class WriterContainedAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenANumberedContainedResource_WhenCheckingFinalAdmission_ThenTheOwnerRequiresAValidChildId(bool corruptAssignedId)
    {
        var session = new WriterSession();
        var writer = session.Create("Observation");
        var origin = new FhirWriteOrigin("child mapping", new Model.SourceLocation("child.yml", 11, 5));
        var child = writer.CreateContained("Patient", origin).ShouldNotBeNull();
        session.Write(writer, child.Root, "active", "true");
        foreach (var (path, value) in new[] { ("meta.versionId", "v2"), ("meta.lastUpdated", "2024-01-01T10:00:00Z") })
        {
            writer.SetPrimitive(writer.Resolve(child.Root, path, false, origin).ShouldNotBeNull(), value).ShouldBeTrue();
        }

        writer.SetReference(session.Resolve(writer, writer.Root, "subject"), child).ShouldBeTrue();
        if (corruptAssignedId)
        {
            // Public setters cannot create a malformed generated id. Fault the allocator output,
            // not the validator: numbering, JSON emission, admission and release still run normally.
            AssignedIds(Identities(writer))[child] = "invalid id";
        }

        var result = writer.Build();
        var omissions = session.Issues.Where(i => i.FhirPath is "Patient.meta.versionId" or "Patient.meta.lastUpdated").ToArray();
        omissions.Select(i => i.FhirPath).ShouldBe(["Patient.meta.versionId", "Patient.meta.lastUpdated"]);
        omissions.ShouldAllBe(i => i.File == "child.yml" && i.Line == 11 && i.Column == 5);
        if (corruptAssignedId)
        {
            result.ShouldBeNull();
            var failure = session.Issues.Single(i => i.FhirPath == "Patient.id");
            (failure.File, failure.Line, failure.Column).ShouldBe(("child.yml", 11, 5));
            failure.Message.ShouldNotContain("invalid id");
        }
        else
        {
            result.ShouldBeJson("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"1","active":true}],"subject":{"reference":"#1"}}""");
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_identities")]
    private static extern ref ContainedIdentities Identities(FhirTargetWriter writer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ids")]
    private static extern ref Dictionary<ContainedRef, string> AssignedIds(ContainedIdentities identities);
}
