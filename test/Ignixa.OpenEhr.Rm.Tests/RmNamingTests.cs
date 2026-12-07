// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator;

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmNamingTests
{
    [Theory]
    [InlineData("DV_QUANTITY", "DvQuantity")]
    [InlineData("ITEM_TREE", "ItemTree")]
    [InlineData("OBJECT_VERSION_ID", "ObjectVersionId")]
    [InlineData("EHR", "Ehr")]
    [InlineData("ISO_OID", "IsoOid")]
    [InlineData("X_VERSIONED_OBJECT", "XVersionedObject")]
    public void GivenRmClassName_WhenConverted_ThenPascalCase(string rmName, string expected)
    {
        RmNaming.ClassName(rmName).ShouldBe(expected);
    }

    [Theory]
    [InlineData("archetype_node_id", "Language", "ArchetypeNodeId")]
    [InlineData("uid", "Locatable", "Uid")]
    public void GivenRmPropertyName_WhenConverted_ThenPascalCase(string rmName, string declaringClass, string expected)
    {
        RmNaming.PropertyName(rmName, declaringClass).ShouldBe(expected);
    }

    [Fact]
    public void GivenPropertyNamedLikeItsDeclaringClass_WhenConverted_ThenValueSuffixAvoidsTheCollision()
    {
        RmNaming.PropertyName("message", "Message").ShouldBe("MessageValue");
    }
}
