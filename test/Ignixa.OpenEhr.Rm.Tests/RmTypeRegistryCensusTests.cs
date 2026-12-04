// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>
/// Census: reads the vendored RM BMM independently of the generator and checks the registry covers
/// exactly the non-demographic RM classes.
/// </summary>
public class RmTypeRegistryCensusTests
{
    private const string DemographicPackage = "org.openehr.rm.demographic";

    public static TheoryData<string> NonDemographicClasses => ToTheoryData(RmClassesByPackage().Where(c => !IsDemographic(c.Package)));

    public static TheoryData<string> DemographicClasses => ToTheoryData(RmClassesByPackage().Where(c => IsDemographic(c.Package)));

    [Theory]
    [MemberData(nameof(NonDemographicClasses))]
    public void GivenNonDemographicRmClass_WhenLookedUp_ThenItIsRegistered(string rmClassName)
    {
        RmTypeRegistry.TryGet(rmClassName, out var info).ShouldBeTrue($"{rmClassName} is not registered");
        info!.RmGenericName.ShouldBe(rmClassName);
    }

    [Theory]
    [MemberData(nameof(DemographicClasses))]
    public void GivenDemographicRmClass_WhenLookedUp_ThenItIsNotRegistered(string rmClassName)
    {
        RmTypeRegistry.TryGet(rmClassName, out _).ShouldBeFalse($"{rmClassName} is demographic and must not be generated");
    }

    [Fact]
    public void GivenRmBmm_WhenCensusTaken_ThenBothPartitionsAreNonTrivial()
    {
        var classes = RmClassesByPackage().ToList();

        classes.Count(c => !IsDemographic(c.Package)).ShouldBe(142);
        classes.Select(c => c.Name).ShouldContain("PERSON");
        classes.Select(c => c.Name).ShouldContain("PARTY");
        classes.Select(c => c.Name).ShouldContain("ROLE");
        classes.Count(c => IsDemographic(c.Package)).ShouldBe(13);
    }

    private static bool IsDemographic(string package) => package.StartsWith(DemographicPackage, StringComparison.Ordinal);

    private static TheoryData<string> ToTheoryData(IEnumerable<(string Name, string Package)> classes)
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in classes.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            data.Add(name);
        }

        return data;
    }

    private static IEnumerable<(string Name, string Package)> RmClassesByPackage()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(RepoPaths.RmBmmFile));
        var result = new List<(string, string)>();
        Walk(document.RootElement.GetProperty("packages"), parent: null, result);
        return result;
    }

    private static void Walk(JsonElement packages, string? parent, List<(string, string)> result)
    {
        foreach (var package in packages.EnumerateObject())
        {
            var name = package.Value.GetProperty("name").GetString()!;
            var qualified = parent is null ? name : $"{parent}.{name}";
            if (package.Value.TryGetProperty("classes", out var classes))
            {
                result.AddRange(classes.EnumerateArray().Select(c => (c.GetString()!, qualified)));
            }

            if (package.Value.TryGetProperty("packages", out var children))
            {
                Walk(children, qualified, result);
            }
        }
    }
}
