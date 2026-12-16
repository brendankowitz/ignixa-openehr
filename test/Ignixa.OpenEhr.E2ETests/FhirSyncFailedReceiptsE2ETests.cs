// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The failed-receipts listing of the sync job. Receipts accumulate across runs on one stack, so a test finds its own by
/// keyset paging (<c>after</c> just before its key, <c>limit=1</c>) and never asserts how many there are.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FhirSyncFailedReceiptsE2ETests
{
    private const string Route = "tenant/{0}/admin/fhir-sync/failed-receipts";

    [E2EFhirFact]
    public async Task GivenObservationOfPatientTheSourceDoesNotHave_WhenTheJobGivesUpOnIt_ThenTheFailedReceiptsListIt()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string observationId = E2EFhirData.NewId();
        (await E2EFhir.PutObservationAsync(observationId, $"Patient/{E2EFhirData.NewId()}", timeout.Token)).ShouldBe("1");

        // Keys are ordered by resource type, id and version id, each ordinally, so version "0" of the same id is the key
        // just before this receipt's: the page's one receipt is this one once it is listed.
        string page = Path(E2EStack.TenantOne) + $"?limit=1&after={Uri.EscapeDataString($"Observation/{observationId}/_history/0")}";
        await E2EPoll.UntilAsync(
            $"the failed receipt of Observation/{observationId}/_history/1",
            async token =>
            {
                using HttpResponseMessage polled = await E2EStack.GetRawAsync(page, token);
                polled.StatusCode.ShouldBe(HttpStatusCode.OK);
                JsonNode receipts = (await E2EFhir.ReadJsonAsync(polled, token))["receipts"].ShouldNotBeNull();
                return receipts.AsArray().Any(receipt => receipt?["id"]?.GetValue<string>() == observationId) ? receipts : null;
            },
            timeout.Token);

        using HttpResponseMessage response = await E2EStack.GetRawAsync(page, timeout.Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        JsonNode body = await E2EFhir.ReadJsonAsync(response, timeout.Token);
        JsonNode receipt = body["receipts"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem().ShouldNotBeNull();
        receipt["resourceType"].ShouldNotBeNull("the receipt has no resourceType").GetValue<string>().ShouldBe("Observation");
        receipt["id"].ShouldNotBeNull("the receipt has no id").GetValue<string>().ShouldBe(observationId);
        receipt["versionId"].ShouldNotBeNull("the receipt has no versionId").GetValue<string>().ShouldBe("1");

        // The stack sets MaxAttempts to 2: the receipt is failed for good on the second failed attempt.
        receipt["attempts"].ShouldNotBeNull("the receipt has no attempts").GetValue<int>().ShouldBe(2);
        receipt["lastError"].ShouldNotBeNull("the receipt has no lastError").GetValue<string>().ShouldBe("The FHIR source has no Patient the resource names (404 or 410).");

        // The page is full, so it names the key to continue after.
        body["next"].ShouldNotBeNull("the full page has no next key").GetValue<string>().ShouldBe($"Observation/{observationId}/_history/1");
    }

    [E2EFact]
    public async Task GivenTenantWithoutFhirConnect_WhenListFailedReceipts_ThenNotImplemented()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        using HttpResponseMessage response = await E2EStack.GetRawAsync(Path(E2EStack.TenantTwo), timeout.Token);

        await E2EFhir.ReadErrorAsync(response, HttpStatusCode.NotImplemented, "FHIR Connect is not configured for this tenant.", timeout.Token);
    }

    [E2EFact]
    public async Task GivenLimitZero_WhenListFailedReceipts_ThenBadRequest()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        using HttpResponseMessage response = await E2EStack.GetRawAsync(Path(E2EStack.TenantOne) + "?limit=0", timeout.Token);

        IReadOnlyList<string> errors = await E2EFhir.ReadErrorAsync(response, HttpStatusCode.BadRequest, message: null, timeout.Token);
        errors.ShouldBe(["The limit must be from 1 to 1000."]);
    }

    private static string Path(int tenantId) => string.Format(CultureInfo.InvariantCulture, Route, tenantId);
}
