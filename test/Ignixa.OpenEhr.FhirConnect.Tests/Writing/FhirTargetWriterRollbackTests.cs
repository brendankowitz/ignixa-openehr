// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>An exception the writer does not translate still propagates, and the journal rolls the half-done change back.</summary>
public class FhirTargetWriterRollbackTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenFaultDuringAttachment_WhenResolvingAChoice_ThenARetryCanSelectAnotherType()
    {
        var writer = _session.Create("Observation");
        writer.Journal.BeforeRecord = () => throw new InvalidOperationException("injected");
        Should.Throw<InvalidOperationException>(() => _session.Resolve(writer, writer.Root, "value.ofType(boolean)"));
        writer.Journal.BeforeRecord = null;

        var choice = _session.Resolve(writer, writer.Root, "value");
        writer.SetValue(choice, "string", JsonValue.Create("retry"), null).ShouldBeTrue();
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueString":"retry"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFaultAtAnyMergeRecord_WhenReusingTheOriginalHandle_ThenTheRetryRemainsAttached()
    {
        var incoming = JsonNode.Parse("""{"code":{"coding":[{"code":"imported"}]}}""")!;
        var baseline = _session.Create("Observation");
        _session.Resolve(baseline, baseline.Root, "code.coding.display");
        var records = 0;
        baseline.Journal.BeforeRecord = () => records++;
        baseline.SetValue(baseline.Root, "Observation", incoming, null).ShouldBeTrue();

        for (var faultAt = 1; faultAt <= records; faultAt++)
        {
            var writer = _session.Create("Observation");
            var original = _session.Resolve(writer, writer.Root, "code.coding.display");
            var record = 0;
            writer.Journal.BeforeRecord = () =>
            {
                if (++record == faultAt)
                {
                    throw new InvalidOperationException("injected");
                }
            };

            Should.Throw<InvalidOperationException>(() => writer.SetValue(writer.Root, "Observation", incoming, null));
            writer.Journal.BeforeRecord = null;
            writer.SetPrimitive(original, "retry").ShouldBeTrue();
            writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"display":"retry"}]}}""");
        }

        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFaultInjectedMidWrite_WhenTheWriteThrows_ThenTheTreeIsUnchangedAndARetrySucceeds()
    {
        var writer = _session.Create("Observation");
        var code = _session.Resolve(writer, writer.Root, "code.coding.code");
        var recorded = 0;
        writer.Journal.BeforeRecord = () =>
        {
            if (++recorded == 2)
            {
                throw new InvalidOperationException("injected");
            }
        };

        Should.Throw<InvalidOperationException>(() => writer.SetPrimitive(code, "first"));
        writer.Journal.BeforeRecord = null;

        writer.SetPrimitive(code, "second").ShouldBeTrue();
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"code":"second"}]}}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFaultInjectedMidResolve_WhenTheResolveThrows_ThenNoPendingOccurrenceIsLeftAndARetrySucceeds()
    {
        var writer = _session.Create("Observation");
        var recorded = 0;
        writer.Journal.BeforeRecord = () =>
        {
            if (++recorded == 2)
            {
                throw new InvalidOperationException("injected");
            }
        };

        Should.Throw<InvalidOperationException>(() => writer.Resolve(writer.Root, "identifier.where(system='urn:a').value", false, WriterSession.Origin));
        writer.Journal.BeforeRecord = null;

        _session.Write(writer, writer.Root, "identifier.use", "official");
        _session.Write(writer, writer.Root, "identifier.where(system='urn:a').value", "A");
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"use":"official"},{"system":"urn:a","value":"A"}]}""");
    }
}