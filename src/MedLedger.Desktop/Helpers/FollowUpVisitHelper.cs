using MedLedger.Core.Contracts;
using MedLedger.Desktop.ViewModels;
using MedLedger.SharedKernel;

namespace MedLedger.Desktop.Helpers;

internal sealed record FollowUpVisitContext(
    IReadOnlyList<EpisodeRootOption> RootOptions,
    string SuggestedVisitType,
    Guid? SuggestedRootId,
    string? HintText);

internal static class FollowUpVisitHelper
{
    public static async Task<FollowUpVisitContext> LoadContextAsync(
        IPatientService patients,
        ISettingsService settings,
        Guid patientId,
        CancellationToken ct = default)
    {
        var histRes = await patients.GetHistoryAsync(patientId, ct);
        var finalized = histRes.IsSuccess
            ? histRes.Value!.Where(c => c.Status == "FINALIZED" && c.FinalizedAt != null).ToList()
            : [];

        if (finalized.Count == 0)
            return new FollowUpVisitContext([], "FIRST_VISIT", null, null);

        var rootCandidates = finalized
            .Where(x => !string.Equals(x.VisitType, "FOLLOW_UP", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.FinalizedAt ?? x.CreatedAt)
            .ToList();
        if (rootCandidates.Count == 0)
            rootCandidates = finalized.OrderByDescending(x => x.FinalizedAt ?? x.CreatedAt).ToList();

        var options = rootCandidates
            .Select(r =>
            {
                var dateStr = r.FinalizedAt is not null
                    ? TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(r.FinalizedAt), TimeZoneInfo.Local).ToString("dd MMM yyyy")
                    : "Visit";
                var diag = string.IsNullOrWhiteSpace(r.DiagnosisSummary) ? "General Visit" : r.DiagnosisSummary;
                return new EpisodeRootOption(r.Id, $"{dateStr} — {diag}");
            })
            .ToList();

        var windowDays = FollowUpRules.ParseWindowDays(await settings.GetAsync(SettingsKeys.FollowUpWindowDays, "7", ct));
        var last = finalized.OrderByDescending(c => c.FinalizedAt).First();
        var isWithin = FollowUpRules.IsWithinFollowUpWindow(last.FinalizedAt, last.FollowUpDate, windowDays);

        if (isWithin)
        {
            var rootId = last.FollowUpOfConsultationId ?? last.Id;
            var lastDateStr = TimeZoneInfo.ConvertTime(UtcTime.ParseUtc(last.FinalizedAt!), TimeZoneInfo.Local).ToString("dd MMM yyyy");
            return new FollowUpVisitContext(
                options,
                "FOLLOW_UP",
                rootId,
                $"Auto-selected: last visit was {lastDateStr} (within {windowDays}-day follow-up window).");
        }

        return new FollowUpVisitContext(options, "FIRST_VISIT", null, null);
    }
}
