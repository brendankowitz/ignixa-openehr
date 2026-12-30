// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// F64 end to end: a COMPOSITION commit whose template lookup reads a stored OPT that no longer parses is a server fault,
/// answered with the fixed stored-template 500 and logged at Error, never with the reason (which quotes the OPT).
/// </summary>
public sealed class StoredTemplateFailureTests
{
    private const string Marker = "Zq7Secret";

    public static TheoryData<string> BrokenTemplates => new()
    {
        $"<template><concept>{Marker}",
        $"""<template xmlns="http://schemas.openehr.org/v1"><concept>{Marker}</concept></template>""",
    };

    [Theory]
    [MemberData(nameof(BrokenTemplates))]
    public async Task GivenAStoredTemplateThatNoLongerParses_WhenACompositionIsCommittedAgainstIt_ThenTheFixed500AndAnErrorLog(string optXml)
    {
        using var logs = new RecordingLoggerProvider();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => builder.RegisterInstance(new BrokenTemplateStore(optXml)).As<ITemplateStore>())
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{SingleTenantBase}/ehr/{ehrId}/composition", Compositions.Evaluation);

        string body = await response.Content.ReadAsStringAsync();
        (await response.ShouldBeOpenEhrErrorAsync(500)).ShouldStartWith("A stored template could not be read. Trace id: ");
        body.ShouldNotContain(Marker);
        body.ShouldNotContain(nameof(StoredTemplateUnparseableException));
        body.ShouldNotContain("concept");
        (string _, LogLevel _, string message, Exception? exception) = logs.Entries
            .Where(entry => entry.Category == typeof(OpenEhrExceptionMiddleware).FullName && entry.Level == LogLevel.Error)
            .ShouldHaveSingleItem();
        exception.ShouldBeNull();
        message.ShouldStartWith("A stored template could not be read; trace id ");
        message.ShouldMatch(@"\. Tenant id: \d+\. Template id: \S+\. Exception types: ");
        message.ShouldContain($". Exception types: {typeof(StoredTemplateUnparseableException).FullName}. Stack frames:");
        message.ShouldNotContain(Marker);
    }

    // The template store the composition commit's template lookup reads: every id has the broken OPT.
    private sealed class BrokenTemplateStore(string optXml) : ITemplateStore
    {
        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The test never uploads a template.");

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            Task.FromResult<TemplateRecord?>(new TemplateRecord(templateId, optXml, concept: null, archetypeId: null, DateTimeOffset.UnixEpoch));

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The test never lists templates.");
    }
}
