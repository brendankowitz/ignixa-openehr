// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// RM builders and store commits for the AQL executor tests. Observations follow the blood pressure shape: HISTORY
/// <c>at0001</c>, POINT_EVENTs <c>at0006</c> with a time, and an ITEM_TREE <c>at0003</c> of ELEMENTs.
/// </summary>
internal static class AqlTestData
{
    public const string BloodPressure = "openEHR-EHR-OBSERVATION.blood_pressure.v2";
    public const string Pulse = "openEHR-EHR-OBSERVATION.pulse.v1";
    public const string Note = "openEHR-EHR-OBSERVATION.note.v1";
    public const string SectionArchetype = "openEHR-EHR-SECTION.adhoc.v1";

    /// <summary>The path, relative to an observation, of event <c>at0006</c>.</summary>
    public const string EventPath = "data[at0001]/events[at0006]";

    /// <summary>The path, relative to an observation, of item <paramref name="nodeId"/> of event <c>at0006</c>.</summary>
    public static string ItemPath(string nodeId) => EventPath + "/data[at0003]/items[" + nodeId + "]";

    public static AqlQuery Parse(string text)
    {
        AqlParseResult result = AqlParser.Parse(text);
        result.Issues.ShouldBeEmpty();
        return result.Query!;
    }

    public static Observation Observation(string archetypeId, params PointEvent<ItemStructure>[] events) =>
        new()
        {
            Name = new DvText { Value = "Observation" },
            ArchetypeNodeId = archetypeId,
            Data = new History<ItemStructure>
            {
                Name = new DvText { Value = "History" },
                ArchetypeNodeId = "at0001",
                Events = [.. events.Select(Event<ItemStructure> (e) => e)],
            },
        };

    public static PointEvent<ItemStructure> Event(string? time, params Item[] items) =>
        new()
        {
            Name = new DvText { Value = "Any event" },
            ArchetypeNodeId = "at0006",
            Time = time is null ? null : new DvDateTime { Value = time },
            Data = new ItemTree { Name = new DvText { Value = "Tree" }, ArchetypeNodeId = "at0003", Items = [.. items] },
        };

    /// <summary>A blood pressure observation with one event per (time, systolic, diastolic); a null value is omitted.</summary>
    public static Observation BloodPressureObservation(params (string Time, double? Systolic, double? Diastolic)[] events) =>
        Observation(
            BloodPressure,
            [
                .. events.Select(e => Event(
                    e.Time,
                    [
                        .. e.Systolic is { } systolic ? [Quantity("at0004", "Systolic", systolic)] : Array.Empty<Item>(),
                        .. e.Diastolic is { } diastolic ? [Quantity("at0005", "Diastolic", diastolic)] : Array.Empty<Item>(),
                    ])),
            ]);

    public static Element Quantity(string nodeId, string name, double magnitude) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = nodeId,
            Value = new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]" },
        };

    public static Element Text(string nodeId, string name, string value) =>
        new() { Name = new DvText { Value = name }, ArchetypeNodeId = nodeId, Value = new DvText { Value = value } };

    public static Element Boolean(string nodeId, string name, bool value) =>
        new() { Name = new DvText { Value = name }, ArchetypeNodeId = nodeId, Value = new DvBoolean { Value = value } };

    public static Section Section(string name, params ContentItem[] items) =>
        new() { Name = new DvText { Value = name }, ArchetypeNodeId = SectionArchetype, Items = [.. items] };

    public static Composition Composition(string name, params ContentItem[] content)
    {
        Composition composition = TestRm.Composition(name);
        composition.Content = [.. content];
        return composition;
    }

    public static async Task<(string Database, SqlServerOpenEhrStore Store)> CreateStoreAsync(SqlServerTestDatabases databases)
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        return (database, new SqlServerOpenEhrStore(_ => database));
    }

    /// <summary>Creates an EHR whose EHR_STATUS has the given <c>is_queryable</c>, at <c>At(0)</c> unless <paramref name="createdAt"/> is given.</summary>
    public static Task NewEhrAsync(
        SqlServerOpenEhrStore store, TenantId tenant, Guid ehrId, bool isQueryable = true, DateTimeOffset? createdAt = null)
    {
        DateTimeOffset created = createdAt ?? TestRm.At(0);
        var statusUid = Guid.NewGuid();
        ObjectVersionId uid = TestRm.VersionId(statusUid, 1);
        EhrStatus status = TestRm.EhrStatus();
        status.IsQueryable = isQueryable;
        status.Uid = uid;
        var version = new VersionWrite(
            VersionedObjectKind.EhrStatus,
            statusUid,
            VersionOperation.Create,
            uid,
            null,
            TestRm.Audit(created),
            OpenEhrTerms.Complete,
            created,
            status);
        return store.CommitAsync(
            tenant,
            TestWrites.Contribution(ehrId, created, [version], new NewEhrWrite(ehrId, TestRm.SystemId, created)),
            null,
            CancellationToken.None);
    }

    /// <summary>Commits <paramref name="composition"/> as version <paramref name="trunk"/> of <paramref name="compositionUid"/>.</summary>
    public static Task CommitAsync(
        SqlServerOpenEhrStore store, TenantId tenant, Guid ehrId, Guid compositionUid, Composition composition, int trunk = 1)
    {
        ObjectVersionId uid = TestRm.VersionId(compositionUid, trunk);
        composition.Uid = uid;
        var version = new VersionWrite(
            VersionedObjectKind.Composition,
            compositionUid,
            trunk == 1 ? VersionOperation.Create : VersionOperation.Update,
            uid,
            trunk == 1 ? null : TestRm.VersionId(compositionUid, trunk - 1),
            trunk == 1 ? TestRm.Audit(TestRm.At(trunk)) : TestRm.Audit(TestRm.At(trunk), OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric),
            OpenEhrTerms.Complete,
            TestRm.At(trunk),
            composition);
        return store.CommitAsync(tenant, TestWrites.Contribution(ehrId, TestRm.At(trunk), [version]), null, CancellationToken.None);
    }

    /// <summary>An ELEMENT holding <paramref name="value"/> of any data type.</summary>
    public static Element ElementOf(string nodeId, string name, DataValue value) =>
        new() { Name = new DvText { Value = name }, ArchetypeNodeId = nodeId, Value = value };

    /// <summary>Runs <paramref name="aql"/> for tenant 1 against <paramref name="database"/> with default options.</summary>
    public static Task<AqlExecutionResult> QueryAsync(string database, string aql, Dictionary<string, object?>? parameters = null) =>
        new SqlServerAqlExecutor(_ => database).ExecuteAsync(new TenantId(1), Parse(aql), parameters ?? [], null, null, CancellationToken.None);

    /// <summary>The rows of a successful result, one list of values per row.</summary>
    public static IReadOnlyList<IReadOnlyList<object?>> RowsOf(AqlExecutionResult result) =>
        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values;

    /// <summary>The exact text of a whole-object cell.</summary>
    public static string TextOf(object? cell)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            cell.ShouldBeOfType<AqlJsonObject>().WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Commits a new EHR holding one composition per entry of <paramref name="compositions"/>.</summary>
    public static async Task<Guid> NewEhrWithAsync(SqlServerOpenEhrStore store, TenantId tenant, params Composition[] compositions)
    {
        var ehrId = Guid.NewGuid();
        await NewEhrAsync(store, tenant, ehrId);
        foreach (Composition composition in compositions)
        {
            await CommitAsync(store, tenant, ehrId, Guid.NewGuid(), composition);
        }

        return ehrId;
    }
}
