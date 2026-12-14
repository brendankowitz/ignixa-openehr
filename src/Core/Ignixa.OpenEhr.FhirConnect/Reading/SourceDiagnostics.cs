// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The issues of one source read, and of the openEHR write plan of the same conversion, in the order they were found,
/// and the worst fidelity they imply. Every message is a fixed text, every FHIR path is built from R4 schema names and
/// numeric indices, and every openEHR path is mapping-authored or built from template node ids, so no supplied text
/// reaches them. At most <see cref="SourceLimits.MaxIssues"/> are listed: two slots are reserved, one for the summary
/// saying that more were found and one for the first limit failure (a <see cref="FhirConnectIssueCategory.Limit"/>
/// issue, whatever its code and severity: <c>input-limit</c>, <c>mapping-limit</c>, a mapping frame past MaxDepth,
/// template validation's diagnostic limit) found once the others are full, so a flood of earlier issues never hides why
/// a read was refused. The fidelity still counts every issue, listed or not. The first fatal issue is always listed
/// without exceeding the cap: once the list is full it takes the place of the last ordinary issue, which the summary
/// then counts, and later fatal issues are counted by the summary only, unless one is that first limit failure. The
/// refusal of the whole source (<see cref="AddRefusal"/>, at most one per conversion) and a few priority
/// notices (<see cref="AddPriority"/>, at most <see cref="MaxPriority"/> per conversion) are listed the same way: once
/// the list is full each takes the place of the last ordinary issue, so a flood of earlier issues never hides why the
/// source was refused (F-11.7a). Neither a fatal, a refusal nor a priority issue, nor the summary or the limit slot, is
/// ever displaced. Every issue carries the category its site decides (F130); the summary is a
/// <see cref="FhirConnectIssueCategory.Limit"/> issue.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class SourceDiagnostics
{
    /// <summary>The most priority notices one conversion lists ahead of ordinary issues (the two party fallbacks).</summary>
    public const int MaxPriority = 2;

    private const string TruncatedMessage = "more issues were found than are listed; the fidelity still counts them";

    private readonly List<FhirConnectIssue> _issues = [];

    // Parallel to _issues: whether the issue may never be displaced (fatal, refusal, priority, the summary, the limit slot).
    private readonly List<bool> _pinned = [];
    private bool _truncated;
    private bool _limitReserveUsed;
    private bool _fatalListed;
    private bool _refusalListed;
    private int _priorityListed;

    public IReadOnlyList<FhirConnectIssue> Issues => _issues;

    /// <summary>Gets the worst fidelity reported: <see cref="Fidelity.Lossless"/> exactly when there is no issue.</summary>
    public Fidelity Fidelity { get; private set; } = Fidelity.Lossless;

    public bool HasFatal { get; private set; }

    /// <summary>Gets whether an ordinary issue added now would be listed (rather than only counted by the summary).</summary>
    public bool CanList => !_truncated && _issues.Count < SourceLimits.MaxIssues - 2;

    /// <summary>
    /// Counts an ordinary issue without listing it, so that its text never has to be built: the fidelity counts it, and
    /// the summary says that more issues were found than are listed. For issues reported last, when <see cref="CanList"/>
    /// is false or their details were not kept.
    /// </summary>
    public void CountUnlisted(Fidelity fidelity)
    {
        Fidelity = (Fidelity)Math.Max((int)Fidelity, (int)(fidelity == Fidelity.Lossless ? Fidelity.Lossy : fidelity));
        Summarize();
    }

    /// <summary>Records an issue. A fatal issue implies <see cref="Fidelity.Unmapped"/>.</summary>
    /// <param name="category">What the issue is about (F130), decided where it is reported: a code alone does not say it.</param>
    /// <param name="openEhrPath">The openEHR path the issue is about; defaults to the origin's.</param>
    /// <param name="dataTypeIssue">For a <c>data-type</c> issue, the converter's issue, already redacted by the caller.</param>
    public void Add(FhirConnectIssueSeverity severity, FhirConnectIssueCategory category, string code, string message, string? fhirPath, Fidelity fidelity,
        SourceReadOrigin? origin = null, string? openEhrPath = null, ConversionIssue? dataTypeIssue = null)
    {
        var issue = Record(severity, category, code, message, fhirPath, fidelity, origin, openEhrPath, dataTypeIssue);
        var fatal = severity == FhirConnectIssueSeverity.Fatal;
        if (!_truncated && _issues.Count < SourceLimits.MaxIssues - 2)
        {
            Append(issue, pinned: fatal);
            _fatalListed |= fatal;
        }
        else if (fatal && !_fatalListed)
        {
            // Every slot is taken: the first fatal issue replaces the last ordinary one (never a fatal or priority one),
            // and the summary counts the issue it replaced.
            _fatalListed = true;
            Displace(issue);
        }
        else if (!_limitReserveUsed && category == FhirConnectIssueCategory.Limit)
        {
            _limitReserveUsed = true;
            Append(issue, pinned: true);
        }
        else
        {
            Summarize();
        }
    }

    /// <summary>
    /// Records why the whole source is refused, so that nothing of it is read (<see cref="Fidelity.Unmapped"/>): mixed
    /// subjects, a subject check past the work budget, an admission limit, a root (or a resource it contains) whose
    /// identity, metadata or contained resources have no R4 JSON form. The first is always listed within the cap: when
    /// the list is full, a limit refusal takes the reserved limit slot if it is free, and any other takes the place of the
    /// last ordinary issue, which the summary then counts. The reader empties the source as soon as it is refused, so a
    /// conversion has one refusal; should a second follow, it is an ordinary issue.
    /// </summary>
    public void AddRefusal(FhirConnectIssueSeverity severity, FhirConnectIssueCategory category, string code, string message, string? fhirPath)
    {
        if (_refusalListed)
        {
            Add(severity, category, code, message, fhirPath, Fidelity.Unmapped);
            return;
        }

        _refusalListed = true;
        var issue = Record(severity, category, code, message, fhirPath, Fidelity.Unmapped, null, null, null);
        if (!_truncated && _issues.Count < SourceLimits.MaxIssues - 2)
        {
            Append(issue, pinned: true);
        }
        else if (!_limitReserveUsed && category == FhirConnectIssueCategory.Limit)
        {
            _limitReserveUsed = true;
            Append(issue, pinned: true);
        }
        else
        {
            Displace(issue);
        }
    }

    /// <summary>
    /// Records a warning that must stay visible however many issues came first (a caller value the composition kept in
    /// place of a mapped one). The first <see cref="MaxPriority"/> are always listed within the cap: when the list is full,
    /// each takes the place of the last ordinary issue, which the summary then counts. Later ones are ordinary issues.
    /// </summary>
    public void AddPriority(FhirConnectIssueCategory category, string code, string message, string? fhirPath, Fidelity fidelity, SourceReadOrigin? origin = null,
        string? openEhrPath = null)
    {
        if (_priorityListed >= MaxPriority)
        {
            Add(FhirConnectIssueSeverity.Warning, category, code, message, fhirPath, fidelity, origin, openEhrPath);
            return;
        }

        _priorityListed++;
        var issue = Record(FhirConnectIssueSeverity.Warning, category, code, message, fhirPath, fidelity, origin, openEhrPath, null);
        if (!_truncated && _issues.Count < SourceLimits.MaxIssues - 2)
        {
            Append(issue, pinned: true);
        }
        else
        {
            Displace(issue);
        }
    }

    // Counts the issue in the fidelity and builds it.
    private FhirConnectIssue Record(FhirConnectIssueSeverity severity, FhirConnectIssueCategory category, string code, string message, string? fhirPath, Fidelity fidelity,
        SourceReadOrigin? origin, string? openEhrPath, ConversionIssue? dataTypeIssue)
    {
        HasFatal |= severity == FhirConnectIssueSeverity.Fatal;
        fidelity = severity == FhirConnectIssueSeverity.Fatal ? Fidelity.Unmapped : fidelity;
        Fidelity = (Fidelity)Math.Max((int)Fidelity, (int)(fidelity == Fidelity.Lossless ? Fidelity.Lossy : fidelity));
        return new FhirConnectIssue(
            severity,
            code,
            message,
            origin?.Location.File ?? string.Empty,
            origin?.Location.Line ?? 0,
            origin?.Location.Column ?? 0,
            string.Empty,
            FhirPath: fhirPath,
            OpenEhrPath: openEhrPath ?? origin?.OpenEhrPath,
            MappingName: origin?.MappingName,
            DataTypeIssue: dataTypeIssue)
        {
            Category = category,
        };
    }

    private void Append(FhirConnectIssue issue, bool pinned)
    {
        _issues.Add(issue);
        _pinned.Add(pinned);
    }

    // Lists a pinned issue in the place of the last ordinary one, which the summary counts from now on. The list keeps its
    // length, so the cap holds. With no ordinary issue left (not reachable with the bounded fatal, refusal and priority
    // issues), the issue is only counted.
    private void Displace(FhirConnectIssue issue)
    {
        var index = _pinned.LastIndexOf(false);
        if (index >= 0)
        {
            _issues[index] = issue;
            _pinned[index] = true;
        }

        Summarize();
    }

    private void Summarize()
    {
        if (!_truncated)
        {
            _truncated = true;
            var summary = new FhirConnectIssue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InputLimit, TruncatedMessage, string.Empty, 0, 0, string.Empty)
            {
                Category = FhirConnectIssueCategory.Limit,
            };
            Append(summary, pinned: true);
        }
    }
}
