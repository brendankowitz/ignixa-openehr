// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Every SQL Server subclass of a portable contract suite needs SQL Server, so CI (which excludes
/// <c>Category=Integration</c>) must never run it. The categories are enforced here, because the inherited tests carry no
/// category of their own.
/// </summary>
public sealed class SqlServerContractSuiteCategoryTests
{
    [Fact]
    public void GivenEveryContractSuiteOfTheSqlServerAssembly_WhenReadingItsTraits_ThenItIsInTheIntegrationCategory()
    {
        string[] withoutCategory =
        [
            .. typeof(SqlServerContractSuiteCategoryTests).Assembly.GetTypes()
                .Where(t => t is { IsPublic: true, IsAbstract: false } && typeof(OpenEhrStoreContractTestBase).IsAssignableFrom(t))
                .Where(t => !IsInIntegrationCategory(t))
                .Select(t => t.FullName!),
        ];

        withoutCategory.ShouldBeEmpty("Add [Trait(\"Category\", \"Integration\")] to these contract suites.");
    }

    private static bool IsInIntegrationCategory(Type suite)
    {
        for (Type? type = suite; type is not null; type = type.BaseType)
        {
            if (type.GetCustomAttributesData().Any(IsIntegrationTrait))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIntegrationTrait(CustomAttributeData attribute) =>
        attribute.AttributeType == typeof(TraitAttribute)
        && attribute.ConstructorArguments is [{ Value: "Category" }, { Value: "Integration" }];
}
