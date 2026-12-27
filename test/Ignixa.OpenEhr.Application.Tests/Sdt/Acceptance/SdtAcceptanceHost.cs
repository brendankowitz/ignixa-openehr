// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// The server's Application as a host wires it: <see cref="OpenEhrApplicationModule"/> over
/// <see cref="InMemoryDataLayerModule"/> in one Autofac container, with Medino's <see cref="Mediator"/> resolving the
/// registered handlers, so every request goes through the real handler graph and the real store. The operator's
/// terminology rows are <see cref="TerminologyRows"/> unless a test passes others, and the clock is frozen at
/// <see cref="Now"/>. Each test takes fresh tenants from <see cref="NewTenant"/>, so tests sharing a host never see each
/// other's templates or records.
/// </summary>
public sealed class SdtAcceptanceHost : IDisposable
{
    /// <summary>The instant the host's clock is frozen at.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 26, 6, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The rows the operator configures: participation mode 193 "not specified" (the only mode the EHRbase captures use,
    /// which they carry as text only; see <c>CompositionOracleComparer.ModeNotSpecified</c> in the Sdt tests), and the
    /// openEHR groups an example needs, in each corpus language, as the Sdt example corpus tests configure them
    /// (<c>ExampleHarness.Rows</c>).
    /// </summary>
    public static readonly IReadOnlyList<(string Group, string Language, string Code, string Display)> TerminologyRows =
    [
        ("participation mode", "en", "193", "not specified"),
        ("composition category", "en", "433", "event"),
        ("composition category", "en", "431", "persistent"),
        ("composition category", "es", "433", "evento"),
        ("composition category", "es", "431", "persistente"),
        ("composition category", "ru", "433", "событие"),
        ("composition category", "ru", "431", "постоянный"),
        ("composition category", "de", "433", "Ereignis"),
        ("composition category", "de", "431", "persistent"),
        ("setting", "en", "238", "other care"),
        ("instruction states", "en", "524", "initial"),
        ("instruction states", "en", "526", "planned"),
        ("instruction states", "en", "245", "active"),
        ("instruction states", "en", "532", "completed"),
        ("instruction states", "es", "524", "inicial"),
        ("instruction states", "es", "526", "planificado"),
        ("instruction states", "es", "245", "activo"),
        ("instruction states", "es", "532", "completado"),
    ];

    private readonly IContainer _container;
    private int _lastTenant;

    public SdtAcceptanceHost()
        : this(TerminologyRows)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SdtAcceptanceHost"/> class with the operator rows
    /// <paramref name="rows"/>, and with every write's unit of work <paramref name="unitOfWork"/> makes of the store's,
    /// when given (a stand-in for a concurrent writer at the commit boundary).
    /// </summary>
    internal SdtAcceptanceHost(
        IReadOnlyList<(string Group, string Language, string Code, string Display)> rows,
        Func<IOpenEhrUnitOfWork, IOpenEhrUnitOfWork>? unitOfWork = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var options = new SdtOptions();
        foreach ((string group, string language, string code, string display) in rows)
        {
            options.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = group, Language = language, Code = code, Display = display });
        }

        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);
        builder.RegisterInstance(new ManualTimeProvider(Now)).As<TimeProvider>();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        if (unitOfWork is not null)
        {
            // Registered last, so it is the unit of work every handler gets; the store answers every other port.
            builder.Register(c => unitOfWork((IOpenEhrUnitOfWork)c.Resolve<IEhrStore>())).As<IOpenEhrUnitOfWork>().SingleInstance();
        }

        _container = builder.Build();
        Mediator = new Mediator(new ContainerServiceProvider(_container));
    }

    public IMediator Mediator { get; }

    /// <summary>Sends <paramref name="request"/> through the mediator.</summary>
    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request) => Mediator.SendAsync(request, CancellationToken.None);

    /// <summary>Returns a tenant no other caller of this host has been given.</summary>
    public TenantId NewTenant() => new(Interlocked.Increment(ref _lastTenant));

    /// <summary>Uploads <paramref name="optXml"/> to <paramref name="tenant"/>, failing unless it is provisioned.</summary>
    public async Task<TemplateView> UploadAsync(TenantId tenant, string optXml)
    {
        OpenEhrResult<TemplateView> uploaded = await SendAsync(new UploadTemplateCommand(tenant, optXml));
        uploaded.IsSuccess.ShouldBeTrue(uploaded.ToString());
        return uploaded.Value;
    }

    /// <summary>Creates an EHR in <paramref name="tenant"/> and returns its id.</summary>
    public async Task<Guid> CreateEhrAsync(TenantId tenant) =>
        (await SendAsync(new CreateEhrCommand(tenant, null, AuditInput.Empty))).Value.EhrId;

    public void Dispose() => _container.Dispose();
}
