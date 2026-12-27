// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlResultBudgetTests
{
    [Fact]
    public void GivenChargesUpToTheCap_WhenOneMoreByteIsCharged_ThenItIsAResultLimitRefusalAndNothingIsCharged()
    {
        var budget = new AqlResultBudget(10);
        budget.Charge(4);
        budget.Charge(5);

        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => budget.Charge(2));

        error.IsResultLimit.ShouldBeTrue();
        error.Message.ShouldContain("10 bytes");
        budget.Remaining.ShouldBe(1);
        budget.Charge(1);
        budget.Remaining.ShouldBe(0);
    }
}
