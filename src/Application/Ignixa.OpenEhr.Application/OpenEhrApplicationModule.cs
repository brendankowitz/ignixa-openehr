// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Sdt;
using Medino;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Registers the openEHR application layer: every <see cref="IRequestHandler{TRequest, TResponse}"/> in this assembly,
/// and, unless the host registered its own, <see cref="OpenEhrApplicationOptions"/> (defaults), the
/// <see cref="ConfiguredSystemIdProvider"/> as <see cref="ISystemIdProvider"/>, <see cref="TimeProvider.System"/> and one
/// <see cref="TemplateCatalog"/> (a single instance, like the data layer's template store it caches, bounded by the
/// options' <see cref="OpenEhrApplicationOptions.TemplateCatalogMaxEntries"/>), and an empty
/// <see cref="TenantCodeMembershipRegistry"/> as <see cref="ITenantCodeMembershipRegistry"/> (no tenant has a code
/// membership source, so value-set code references fail closed; a host pins its sources by registering its own), and
/// <see cref="FhirIntegrationOptions"/> (defaults: the FHIR integration serves no tenant) with the
/// <see cref="FhirIntegrationSettings"/> snapshot of them.
/// The storage ports come from a data layer module; a host's own registration made before this module is registered
/// replaces the default (Autofac's <c>IfNotRegistered</c>), and one made after it wins as Autofac's last registration.
/// The <see cref="ISystemIdProvider"/> the container selects, whichever it is, is resolved once when the container is
/// built, so invalid system ids fail <c>Build()</c> (with the provider's <see cref="ArgumentException"/> inside
/// Autofac's exception) rather than the first write, while a configured provider the host replaced is never built.
/// The <see cref="AqlGuardrails"/> snapshot of the <see cref="AqlGuardrailOptions"/> (registered with defaults, all off,
/// unless the host registered its own) is resolved when the container is built
/// too, so a default <c>fetch</c> above the maximum fails <c>Build()</c> (with its <see cref="InvalidOperationException"/>).
/// <see cref="TemplateUploadOptions"/> and <see cref="DirectoryGuardrailOptions"/> are registered with their defaults the same way.
/// Likewise the selected <see cref="FhirIntegrationSettings"/> is resolved when the container is built, so malformed
/// FHIR integration options fail <c>Build()</c> (with its <see cref="InvalidOperationException"/>, listing every
/// failure, inside Autofac's exception). It also registers one empty <see cref="FhirConnectEngineRegistry"/>, which
/// <see cref="BootstrapFhirConnectHandler"/> fills: the host sends <see cref="BootstrapFhirConnectCommand"/> for each
/// tenant of the settings before it serves requests; and the <see cref="FhirConnectToOpenEhrTransformer"/> over it as
/// the single <see cref="IFhirToOpenEhrTransformer"/>. The <c>FhirSourceCommitter</c> that <c>$commit</c> and the FHIR
/// sync job share is registered per dependency, like the handlers, since it holds the unit of work they use.
/// <see cref="FhirSyncOptions"/> (defaults: the sync job polls no tenant) and the <see cref="FhirSyncSettings"/> snapshot
/// of them over the FHIR integration settings are registered like the integration's, and the selected settings are
/// resolved when the container is built, so malformed sync options fail <c>Build()</c> (with its
/// <see cref="InvalidOperationException"/>, listing every failure, inside Autofac's exception). The
/// <see cref="HttpFhirSourceClient"/> is the single <see cref="IFhirSourceClient"/>; it owns its two HTTP handlers (both
/// without redirects, cookies or trace propagation: one for <c>https</c> requests, which may use the system's proxy, and
/// one for plaintext loopback requests, which never use a proxy) and is disposed with the container. One
/// <see cref="FhirSyncMetrics"/> (the sync job's meter)
/// is registered unless the host registered its own, and is disposed with the container.
/// For the simplified formats, it registers the stateless <see cref="FlatFormat"/> and <see cref="StructuredFormat"/> as
/// <see cref="IFlatFormat"/> and <see cref="IStructuredFormat"/>, <see cref="SdtOptions"/> (defaults: no terminology rows, a 30-second elapsed-time limit)
/// with the <see cref="SdtSettings"/> snapshot of them and the <see cref="SdtFormatOptionsFactory"/> over it, each as a
/// single instance unless the host registered its own. The selected <see cref="SdtSettings"/> is resolved when the
/// container is built, so malformed Sdt options fail <c>Build()</c> (with its <see cref="InvalidOperationException"/>,
/// listing every failure and no configured value, inside Autofac's exception).
/// For the physical delete, it registers <see cref="PhysicalDeleteOptions"/> (defaults), <see cref="NoPurgeKeys"/> as the
/// <see cref="IPurgeKeyProvider"/> (no tenant has a purge key, so every purge is 501 until the host registers its own
/// provider, such as <see cref="EphemeralPurgeKeyProvider"/> for a development host) and one
/// <see cref="HmacSourceKeyDigester"/> over the selected provider as the <see cref="ISourceKeyDigester"/>, each unless the
/// host registered its own; the in-memory data layer builds its store with that digester, so the handlers and the store
/// digest alike.
/// </summary>
public sealed class OpenEhrApplicationModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterAssemblyTypes(ThisAssembly)
            .AsClosedTypesOf(typeof(IRequestHandler<,>))
            .InstancePerDependency();
        builder.RegisterType<OpenEhrApplicationOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(OpenEhrApplicationOptions));
        builder.RegisterType<ConfiguredSystemIdProvider>()
            .As<ISystemIdProvider>()
            .SingleInstance()
            .IfNotRegistered(typeof(ISystemIdProvider));
        builder.RegisterBuildCallback(scope => scope.Resolve<ISystemIdProvider>());
        builder.RegisterType<AqlGuardrailOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(AqlGuardrailOptions));
        builder.RegisterType<AqlGuardrails>()
            .SingleInstance()
            .IfNotRegistered(typeof(AqlGuardrails));
        builder.RegisterBuildCallback(scope => scope.Resolve<AqlGuardrails>());
        builder.RegisterType<TemplateUploadOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(TemplateUploadOptions));
        builder.RegisterType<DirectoryGuardrailOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(DirectoryGuardrailOptions));
        builder.RegisterInstance(TimeProvider.System)
            .As<TimeProvider>()
            .IfNotRegistered(typeof(TimeProvider));
        builder.RegisterType<TemplateCatalog>()
            .SingleInstance()
            .IfNotRegistered(typeof(TemplateCatalog));
        builder.Register(_ => new TenantCodeMembershipRegistry())
            .As<ITenantCodeMembershipRegistry>()
            .SingleInstance()
            .IfNotRegistered(typeof(ITenantCodeMembershipRegistry));
        builder.RegisterType<FhirIntegrationOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirIntegrationOptions));
        builder.RegisterType<FhirIntegrationSettings>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirIntegrationSettings));
        builder.RegisterBuildCallback(scope => scope.Resolve<FhirIntegrationSettings>());
        builder.RegisterType<FhirConnectEngineRegistry>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirConnectEngineRegistry));
        builder.RegisterType<FhirConnectToOpenEhrTransformer>()
            .As<IFhirToOpenEhrTransformer>()
            .SingleInstance()
            .IfNotRegistered(typeof(IFhirToOpenEhrTransformer));
        builder.RegisterType<FhirSourceCommitter>()
            .InstancePerDependency();
        builder.RegisterType<FhirSyncOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirSyncOptions));
        builder.RegisterType<FhirSyncSettings>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirSyncSettings));
        builder.RegisterBuildCallback(scope => scope.Resolve<FhirSyncSettings>());
        builder.RegisterType<HttpFhirSourceClient>()
            .As<IFhirSourceClient>()
            .SingleInstance()
            .IfNotRegistered(typeof(IFhirSourceClient));
        builder.RegisterType<FhirSyncMetrics>()
            .SingleInstance()
            .IfNotRegistered(typeof(FhirSyncMetrics));
        builder.RegisterType<PhysicalDeleteOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(PhysicalDeleteOptions));
        builder.RegisterInstance(NoPurgeKeys.Instance)
            .As<IPurgeKeyProvider>()
            .IfNotRegistered(typeof(IPurgeKeyProvider));
        builder.RegisterType<HmacSourceKeyDigester>()
            .As<ISourceKeyDigester>()
            .SingleInstance()
            .IfNotRegistered(typeof(ISourceKeyDigester));
        builder.RegisterType<FlatFormat>()
            .As<IFlatFormat>()
            .SingleInstance()
            .IfNotRegistered(typeof(IFlatFormat));
        builder.RegisterType<StructuredFormat>()
            .As<IStructuredFormat>()
            .SingleInstance()
            .IfNotRegistered(typeof(IStructuredFormat));
        builder.RegisterType<SdtOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(SdtOptions));
        builder.RegisterType<SdtSettings>()
            .SingleInstance()
            .IfNotRegistered(typeof(SdtSettings));
        builder.RegisterBuildCallback(scope => scope.Resolve<SdtSettings>());
        builder.RegisterType<SdtFormatOptionsFactory>()
            .SingleInstance()
            .IfNotRegistered(typeof(SdtFormatOptionsFactory));
    }
}