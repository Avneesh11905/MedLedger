using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

internal static class CounterHelper
{
    public static async Task<string> NextPatientCodeAsync(MedLedgerDbContext db, CancellationToken ct)
    {
        var num = await NextAsync(db, "patient_code", ct);
        return $"PAT-{num:D6}";
    }

    public static async Task<string> NextReportCodeAsync(MedLedgerDbContext db, CancellationToken ct)
    {
        var year = DateTime.Now.Year; // local clinic TZ rollover
        var num = await NextAsync(db, $"report_code_{year}", ct);
        return $"RPT-{year}-{num:D6}";
    }

    public static async Task<string> NextInvoiceCodeAsync(MedLedgerDbContext db, CancellationToken ct)
    {
        var year = DateTime.Now.Year;
        var num = await NextAsync(db, $"invoice_code_{year}", ct);
        return $"INV-{year}-{num:D6}";
    }

    private static async Task<int> NextAsync(MedLedgerDbContext db, string key, CancellationToken ct)
    {
        var counter = await db.Counters.FirstOrDefaultAsync(c => c.Key == key, ct);
        if (counter is null)
        {
            counter = new Counter { Key = key, NextValue = 2 };
            db.Counters.Add(counter);
            await db.SaveChangesAsync(ct);
            return 1;
        }
        var current = counter.NextValue;
        counter.NextValue = current + 1;
        await db.SaveChangesAsync(ct);
        return current;
    }

    public static async Task<string> GetAuthorFallbackAsync(MedLedgerDbContext db, string? explicitAuthor, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(explicitAuthor)) return explicitAuthor.Trim();
        var doc = await db.ClinicSettings.AsNoTracking()
            .Where(s => s.Key == SettingsKeys.DoctorName)
            .Select(s => s.ValueText)
            .FirstOrDefaultAsync(ct);
        return string.IsNullOrWhiteSpace(doc) ? DomainConstants.DefaultAuthorFallback : doc.Trim();
    }
}
