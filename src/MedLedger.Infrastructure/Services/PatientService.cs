using System.Text.Json;
using MedLedger.Core.Contracts;
using MedLedger.Core.Entities;
using MedLedger.Infrastructure.Persistence;
using MedLedger.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MedLedger.Infrastructure.Services;

public sealed class PatientService(MedLedgerDbContext db) : IPatientService
{
    public async Task<PagedResult<Patient>> SearchAsync(string? query, int page = 1, int pageSize = 25, bool includeInactive = false, CancellationToken ct = default)
    {
        var q = db.Patients.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(p => p.FullName.ToLower().Contains(term)
                          || p.PhoneE164.Contains(term)
                          || p.PatientCode.ToLower().Contains(term));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(p => p.FullName)
            .Skip((Math.Max(page, 1) - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return new PagedResult<Patient>(items, Math.Max(page, 1), pageSize, total);
    }

    public async Task<Result<Patient>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Patients.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return p is null ? Result<Patient>.Failure("NOT_FOUND", "Patient not found.") : Result<Patient>.Success(p);
    }

    public async Task<Result<PatientCreateResult>> CreateAsync(PatientUpsertCommand cmd, CancellationToken ct = default)
    {
        var validation = Validate(cmd);
        if (validation.IsFailure) return Result<PatientCreateResult>.Failure(validation.Error!.Code, validation.Error.Message);

        var trimmedName = cmd.FullName.Trim();
        var phone = cmd.PhoneE164.Trim();
        var dup = await db.Patients.AsNoTracking().AnyAsync(p =>
            p.PhoneE164 == phone &&
            (p.FullName.ToLower() == trimmedName.ToLower() || (cmd.DateOfBirth != null && p.DateOfBirth == cmd.DateOfBirth)), ct);

        await using var tx = await db.BeginImmediateAsync(ct);
        var now = UtcTime.NowUtc();
        var code = await CounterHelper.NextPatientCodeAsync(db, ct);

        var patient = new Patient
        {
            Id = Guid.NewGuid(),
            PatientCode = code,
            FullName = trimmedName,
            DateOfBirth = cmd.DateOfBirth,
            IsDobEstimated = cmd.IsDobEstimated,
            Sex = cmd.Sex,
            BloodGroup = cmd.BloodGroup?.Trim(),
            PhoneE164 = phone,
            AlternatePhone = cmd.AlternatePhone?.Trim(),
            Email = string.IsNullOrWhiteSpace(cmd.Email) ? null : cmd.Email.Trim(),
            Address = cmd.Address?.Trim(),
            EmergencyContactName = cmd.EmergencyContactName?.Trim(),
            EmergencyContactPhone = cmd.EmergencyContactPhone?.Trim(),
            Allergies = cmd.Allergies?.Trim(),
            ChronicConditions = cmd.ChronicConditions?.Trim(),
            MedicalNotes = cmd.MedicalNotes?.Trim(),
            PreferredChannel = cmd.PreferredChannel,
            WhatsappConsentAt = cmd.PreferredChannel == "WHATSAPP" ? now : null,
            EmailOptIn = cmd.EmailOptIn,
            EmailConsentAt = cmd.EmailOptIn ? now : null,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Patients.Add(patient);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Result<PatientCreateResult>.Success(new PatientCreateResult(
            patient,
            dup,
            dup ? "A patient with matching phone and name/DOB already exists." : null));
    }

    public async Task<Result<Patient>> UpdateAsync(Guid id, PatientUpsertCommand cmd, CancellationToken ct = default)
    {
        var validation = Validate(cmd);
        if (validation.IsFailure) return Result<Patient>.Failure(validation.Error!.Code, validation.Error.Message);

        var p = await db.Patients.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Result<Patient>.Failure("NOT_FOUND", "Patient not found.");

        var now = UtcTime.NowUtc();
        p.FullName = cmd.FullName.Trim();
        p.DateOfBirth = cmd.DateOfBirth;
        p.IsDobEstimated = cmd.IsDobEstimated;
        p.Sex = cmd.Sex;
        p.BloodGroup = cmd.BloodGroup?.Trim();
        p.PhoneE164 = cmd.PhoneE164.Trim();
        p.AlternatePhone = cmd.AlternatePhone?.Trim();
        p.Email = string.IsNullOrWhiteSpace(cmd.Email) ? null : cmd.Email.Trim();
        p.Address = cmd.Address?.Trim();
        p.EmergencyContactName = cmd.EmergencyContactName?.Trim();
        p.EmergencyContactPhone = cmd.EmergencyContactPhone?.Trim();
        p.Allergies = cmd.Allergies?.Trim();
        p.ChronicConditions = cmd.ChronicConditions?.Trim();
        p.MedicalNotes = cmd.MedicalNotes?.Trim();
        p.PreferredChannel = cmd.PreferredChannel;
        if (cmd.PreferredChannel == "WHATSAPP" && p.WhatsappConsentAt is null)
            p.WhatsappConsentAt = now;
        else if (cmd.PreferredChannel == "NONE")
            p.WhatsappConsentAt = null;

        p.EmailOptIn = cmd.EmailOptIn;
        if (cmd.EmailOptIn && p.EmailConsentAt is null)
            p.EmailConsentAt = now;
        else if (!cmd.EmailOptIn)
            p.EmailConsentAt = null;

        p.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return Result<Patient>.Success(p);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var p = await db.Patients.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Result.Failure("NOT_FOUND", "Patient not found.");
        var now = UtcTime.NowUtc();
        p.IsActive = isActive;
        p.UpdatedAt = now;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            AuthorName = await CounterHelper.GetAuthorFallbackAsync(db, null, ct),
            Action = isActive ? "PATIENT_RESTORED" : "PATIENT_ARCHIVED",
            EntityType = "patient",
            EntityId = p.Id,
            DiffJson = JsonSerializer.Serialize(new { isActive }),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<Consultation>>> GetHistoryAsync(Guid patientId, CancellationToken ct = default)
    {
        var items = await db.Consultations.AsNoTracking()
            .Include(c => c.PrescriptionItems)
            .Include(c => c.Addendums)
            .Include(c => c.Reports)
            .Where(c => c.PatientId == patientId && c.Status == "FINALIZED")
            .OrderByDescending(c => c.FinalizedAt)
            .ToListAsync(ct);
        return Result<IReadOnlyList<Consultation>>.Success(items);
    }

    public async Task<IReadOnlySet<Guid>> GetPatientsWithUnpaidConsultationsAsync(CancellationToken ct = default)
    {
        var ids = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.PaymentStatus == "UNPAID")
            .Select(c => c.PatientId)
            .Distinct()
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    private static Result Validate(PatientUpsertCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.FullName)) return Result.Failure("VALIDATION", "Full name is required.");
        if (string.IsNullOrWhiteSpace(cmd.PhoneE164)) return Result.Failure("VALIDATION", "Primary phone is required.");
        if (!DomainConstants.ValidSexValues.Contains(cmd.Sex)) return Result.Failure("VALIDATION", "Invalid sex value.");
        if (!DomainConstants.ValidPreferredChannels.Contains(cmd.PreferredChannel)) return Result.Failure("VALIDATION", "Invalid preferred channel.");
        if (cmd.EmailOptIn && string.IsNullOrWhiteSpace(cmd.Email)) return Result.Failure("VALIDATION", "Email is required when email opt-in is enabled.");
        return Result.Success();
    }
}
