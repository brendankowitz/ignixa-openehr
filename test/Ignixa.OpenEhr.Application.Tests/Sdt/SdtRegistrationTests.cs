// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// <see cref="OpenEhrApplicationModule"/> registers the simplified formats and the validated <see cref="SdtSettings"/>,
/// resolves the settings when the container is built so malformed configuration fails startup, and lets the host's own
/// registration win.
/// </summary>
public sealed class SdtRegistrationTests
{
    private const string Marker = "Zq7Secret";

    [Fact]
    public void GivenModules_WhenResolvingTheFormats_ThenOneInstanceOfEachIsSharedBehindItsInterface()
    {
        using IContainer container = Build(new ContainerBuilder());

        IFlatFormat flat = container.Resolve<IFlatFormat>();
        IStructuredFormat structured = container.Resolve<IStructuredFormat>();

        flat.ShouldBeOfType<FlatFormat>().ShouldBeSameAs(container.Resolve<IFlatFormat>());
        structured.ShouldBeOfType<StructuredFormat>().ShouldBeSameAs(container.Resolve<IStructuredFormat>());
    }

    [Fact]
    public void GivenNoSdtOptions_WhenResolvingTheSettings_ThenOneSnapshotWithoutRowsIsShared()
    {
        using IContainer container = Build(new ContainerBuilder());

        SdtSettings settings = container.Resolve<SdtSettings>();

        settings.ShouldBeSameAs(container.Resolve<SdtSettings>());
        settings.TerminologyRows.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheHostsSdtOptions_WhenResolvingTheSettings_ThenTheyHoldItsRowsAndTheFactoryUsesThem()
    {
        var options = new SdtOptions();
        options.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = "participation mode", Language = "en", Code = "193", Display = "not specified" });
        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);

        using IContainer container = Build(builder);

        container.Resolve<SdtSettings>().TerminologyRows.ShouldBe([new SdtTerminologyRow("participation mode", "en", "193", "not specified")]);
        SdtFormatOptionsFactory factory = container.Resolve<SdtFormatOptionsFactory>();
        factory.ShouldBeSameAs(container.Resolve<SdtFormatOptionsFactory>());
        factory.Create(DateTimeOffset.UnixEpoch).TerminologyRows.ShouldBe(container.Resolve<SdtSettings>().TerminologyRows);
    }

    [Fact]
    public void GivenInvalidSdtOptions_WhenBuildingTheContainer_ThenBuildThrowsListingTheFailureWithoutTheValue()
    {
        var options = new SdtOptions();
        options.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = "setting", Language = "en", Code = "238", Display = Marker + " " });
        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        Exception thrown = Should.Throw<Exception>(() => builder.Build());

        InvalidOperationException invalid = Innermost(thrown);
        invalid.Message.ShouldBe(
            "The Sdt options are invalid:" + Environment.NewLine
            + "TerminologyRows[0].Display: the display has leading or trailing whitespace.");
        thrown.ToString().ShouldNotContain(Marker);
    }

    [Fact]
    public void GivenTheHostsOwnSettingsRegisteredBeforeTheModule_WhenResolving_ThenTheyAreKeptAndInvalidOptionsAreNotBuilt()
    {
        var hostSettings = new SdtSettings(new SdtOptions());
        var invalid = new SdtOptions();
        invalid.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = "bad", Language = "en", Code = "1", Display = "x" });
        var builder = new ContainerBuilder();
        builder.RegisterInstance(invalid);
        builder.RegisterInstance(hostSettings);

        using IContainer container = Build(builder);

        container.Resolve<SdtSettings>().ShouldBeSameAs(hostSettings);
    }

    [Fact]
    public void GivenTheHostsOwnSettingsRegisteredAfterTheModule_WhenResolving_ThenTheyWin()
    {
        var hostOptions = new SdtOptions();
        hostOptions.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = "setting", Language = "en", Code = "238", Display = "other care" });
        var hostSettings = new SdtSettings(hostOptions);
        var builder = new ContainerBuilder();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        builder.RegisterInstance(hostSettings);

        using IContainer container = builder.Build();

        container.Resolve<SdtSettings>().ShouldBeSameAs(hostSettings);
        container.Resolve<SdtFormatOptionsFactory>().Create(DateTimeOffset.UnixEpoch).TerminologyRows.ShouldBe(hostSettings.TerminologyRows);
    }

    [Fact]
    public void GivenTheHostsOwnFormat_WhenResolving_ThenItIsKept()
    {
        var hostFlat = new FlatFormat();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(hostFlat).As<IFlatFormat>();

        using IContainer container = Build(builder);

        container.Resolve<IFlatFormat>().ShouldBeSameAs(hostFlat);
    }

    private static IContainer Build(ContainerBuilder builder)
    {
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder.Build();
    }

    private static InvalidOperationException Innermost(Exception exception)
    {
        InvalidOperationException? found = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            found = current as InvalidOperationException ?? found;
        }

        return found.ShouldNotBeNull();
    }
}
