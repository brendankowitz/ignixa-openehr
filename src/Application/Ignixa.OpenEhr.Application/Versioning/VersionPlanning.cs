// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The outcome of planning one version: the <see cref="Plan"/> when the version is valid, otherwise its request errors
/// and content errors kept apart, so a contribution can list the request errors of all its versions before any content
/// error. <see cref="TargetUid"/> is the versioned object the request names, known from its uids even when the content
/// or the audit is invalid, so a contribution detects two versions of one object whatever else is wrong with them.
/// </summary>
internal sealed class VersionPlanning
{
    private VersionPlanning(VersionPlan? plan, Guid? targetUid, IReadOnlyList<string> requestErrors, IReadOnlyList<string> contentErrors)
    {
        Plan = plan;
        TargetUid = targetUid;
        RequestErrors = requestErrors;
        ContentErrors = contentErrors;
    }

    /// <summary>Gets the plan; null exactly when there are errors.</summary>
    public VersionPlan? Plan { get; }

    /// <summary>Gets the versioned object the version targets; null for a create, or when the request names none.</summary>
    public Guid? TargetUid { get; }

    /// <summary>Gets the errors in the request itself (uids, audit input, the operation's shape).</summary>
    public IReadOnlyList<string> RequestErrors { get; }

    /// <summary>Gets the errors in content that decodes but breaks an RM rule.</summary>
    public IReadOnlyList<string> ContentErrors { get; }

    public static VersionPlanning Planned(VersionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new VersionPlanning(plan, plan.TargetUid, [], []);
    }

    /// <exception cref="ArgumentException">There is no error.</exception>
    public static VersionPlanning Failed(Guid? targetUid, IReadOnlyList<string> requestErrors, IReadOnlyList<string> contentErrors)
    {
        ArgumentNullException.ThrowIfNull(requestErrors);
        ArgumentNullException.ThrowIfNull(contentErrors);
        return requestErrors.Count + contentErrors.Count == 0
            ? throw new ArgumentException("A failed planning needs at least one error.", nameof(requestErrors))
            : new VersionPlanning(null, targetUid, [.. requestErrors], [.. contentErrors]);
    }

    /// <summary>
    /// Gets the plan, or the problem of a single version: <see cref="OpenEhrProblem.Invalid"/> listing the request errors
    /// and then the content errors when there is any request error, otherwise <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    public OpenEhrResult<VersionPlan> ToResult()
    {
        if (Plan is not null)
        {
            return Plan;
        }

        return RequestErrors.Count > 0
            ? new OpenEhrProblem.Invalid([.. RequestErrors, .. ContentErrors])
            : new OpenEhrProblem.Unprocessable(ContentErrors);
    }
}
