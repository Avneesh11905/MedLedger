using System.Text;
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
            .Include(c => c.Treatments)
            .Include(c => c.Addendums)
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

    public async Task<IReadOnlyDictionary<Guid, (long AmountMinor, string CurrencyCode)>> GetUnpaidBalancesByPatientAsync(CancellationToken ct = default)
    {
        var rows = await db.Consultations.AsNoTracking()
            .Where(c => c.Status == "FINALIZED" && c.PaymentStatus == "UNPAID")
            .Select(c => new
            {
                c.PatientId,
                c.CurrencyCode,
                NetMinor = (c.ConsultationFeeMinor ?? 0L) + (c.MedicineChargeMinor ?? 0L) - c.DiscountAmountMinor
            })
            .ToListAsync(ct);

        var result = new Dictionary<Guid, (long AmountMinor, string CurrencyCode)>();
        foreach (var r in rows)
        {
            if (r.NetMinor <= 0) continue;
            var cur = string.IsNullOrWhiteSpace(r.CurrencyCode) ? DomainConstants.DefaultCurrency : r.CurrencyCode;
            if (result.TryGetValue(r.PatientId, out var existing))
                result[r.PatientId] = (existing.AmountMinor + r.NetMinor, existing.CurrencyCode);
            else
                result[r.PatientId] = (r.NetMinor, cur);
        }
        return result;
    }

    public async Task<Result<int>> ExportPatientsCsvAsync(string filePath, bool includeInactive = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Result<int>.Failure("VALIDATION", "Destination file path is required.");

        var q = db.Patients.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(p => p.IsActive);
        var rows = await q.OrderBy(p => p.PatientCode).ToListAsync(ct);

        string[] headers = ["patient_code", "full_name", "date_of_birth", "is_dob_estimated", "sex", "blood_group", "phone_e164", "alternate_phone", "email", "address", "allergies", "chronic_conditions", "medical_notes", "preferred_channel", "email_opt_in", "is_active"];
        var dataRows = rows.Select(p => (IReadOnlyList<string?>)
        [
            p.PatientCode, p.FullName, p.DateOfBirth, p.IsDobEstimated ? "true" : "false",
            p.Sex, p.BloodGroup, p.PhoneE164, p.AlternatePhone, p.Email, p.Address,
            p.Allergies, p.ChronicConditions, p.MedicalNotes, p.PreferredChannel,
            p.EmailOptIn ? "true" : "false", p.IsActive ? "true" : "false"
        ]).ToList();

        if (ExcelHelper.IsExcelPath(filePath))
        {
            ExcelHelper.WriteWorkbook(
                filePath,
                "Patients",
                headers,
                dataRows,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "full_name", "sex", "phone_e164" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "patient_code", "date_of_birth", "phone_e164", "alternate_phone" });
            return Result<int>.Success(rows.Count);
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers));
        foreach (var r in dataRows)
            sb.AppendLine(string.Join(",", r.Select(CsvHelper.Escape)));

        await CsvHelper.WriteFileAsync(filePath, sb.ToString(), ct);
        return Result<int>.Success(rows.Count);
    }

    public async Task<Result<CsvImportResult>> ImportPatientsCsvAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return Result<CsvImportResult>.Failure("NOT_FOUND", "File not found.");

        var records = ExcelHelper.ReadTabularFile(filePath);
        if (records.Count <= 1)
            return Result<CsvImportResult>.Failure("EMPTY_CSV", "Spreadsheet has no data rows.");

        var headers = CsvHelper.BuildHeaderMap(records[0]);
        if (!headers.ContainsKey("full_name") || !headers.ContainsKey("phone_e164") || !headers.ContainsKey("sex"))
            return Result<CsvImportResult>.Failure("VALIDATION", "CSV header must include at least: full_name, sex, phone_e164.");

        string? Col(List<string> row, string name) => CsvHelper.Col(row, headers, name);
        static bool ParseBool(string? raw, bool fallback = false) => CsvHelper.ParseBool(raw, fallback);

        var existingKeys = (await db.Patients.AsNoTracking()
            .Select(p => new { p.FullName, p.PhoneE164 })
            .ToListAsync(ct))
            .Select(p => $"{p.FullName.Trim().ToLowerInvariant()}|{p.PhoneE164.Trim()}")
            .ToHashSet(StringComparer.Ordinal);

        int imported = 0, skipped = 0;
        var errors = new List<string>();
        var now = UtcTime.NowUtc();

        await using var tx = await db.BeginImmediateAsync(ct);
        for (var i = 1; i < records.Count; i++)
        {
            var row = records[i];
            if (row.All(string.IsNullOrWhiteSpace)) continue;

            var fullName = Col(row, "full_name");
            var phone = Col(row, "phone_e164");
            var sex = (Col(row, "sex") ?? "").ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(phone))
            {
                skipped++;
                errors.Add($"Row {i + 1}: full_name and phone_e164 are required.");
                continue;
            }
            if (!DomainConstants.ValidSexValues.Contains(sex))
            {
                skipped++;
                errors.Add($"Row {i + 1}: invalid sex '{sex}' (use FEMALE, MALE, or OTHER).");
                continue;
            }

            var dedupKey = $"{fullName.ToLowerInvariant()}|{phone}";
            if (!existingKeys.Add(dedupKey))
            {
                skipped++;
                errors.Add($"Row {i + 1}: duplicate patient '{fullName}' ({phone}).");
                continue;
            }

            string? dobIso = null;
            var isDobEstimated = ParseBool(Col(row, "is_dob_estimated"));
            var rawDob = Col(row, "date_of_birth");
            if (rawDob is not null)
            {
                if (!FlexibleDateParser.TryParseDob(rawDob, out var parsedDob, out var est))
                {
                    skipped++;
                    errors.Add($"Row {i + 1}: invalid date_of_birth '{rawDob}'.");
                    continue;
                }
                dobIso = FlexibleDateParser.FormatIso(parsedDob);
                if (est) isDobEstimated = true;
            }

            var channel = (Col(row, "preferred_channel") ?? "NONE").ToUpperInvariant();
            if (!DomainConstants.ValidPreferredChannels.Contains(channel)) channel = "NONE";

            var email = Col(row, "email");
            var emailOptIn = ParseBool(Col(row, "email_opt_in")) && email is not null;
            var isActive = ParseBool(Col(row, "is_active"), fallback: true);

            var code = await CounterHelper.NextPatientCodeAsync(db, ct);
            db.Patients.Add(new Patient
            {
                Id = Guid.NewGuid(),
                PatientCode = code,
                FullName = fullName,
                DateOfBirth = dobIso,
                IsDobEstimated = isDobEstimated,
                Sex = sex,
                BloodGroup = Col(row, "blood_group"),
                PhoneE164 = phone,
                AlternatePhone = Col(row, "alternate_phone"),
                Email = email,
                Address = Col(row, "address"),
                Allergies = Col(row, "allergies"),
                ChronicConditions = Col(row, "chronic_conditions"),
                MedicalNotes = Col(row, "medical_notes"),
                PreferredChannel = channel,
                WhatsappConsentAt = channel == "WHATSAPP" ? now : null,
                EmailOptIn = emailOptIn,
                EmailConsentAt = emailOptIn ? now : null,
                IsActive = isActive,
                CreatedAt = now,
                UpdatedAt = now
            });
            imported++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result<CsvImportResult>.Success(new CsvImportResult(imported, skipped, errors));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.BeginImmediateAsync(ct);
        var patient = await db.Patients.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (patient is null) return Result.Failure("NOT_FOUND", "Patient not found.");

        var hasFinalized = await db.Consultations.AsNoTracking()
            .AnyAsync(c => c.PatientId == id && c.Status == "FINALIZED", ct);
        if (hasFinalized)
            return Result.Failure("HAS_HISTORY", "This patient has finalized consultation history. Archive them instead.");

        var drafts = await db.Consultations.Where(c => c.PatientId == id && c.Status == "DRAFT").ToListAsync(ct);
        if (drafts.Count > 0)
            db.Consultations.RemoveRange(drafts);

        var appts = await db.Appointments.Where(a => a.PatientId == id).ToListAsync(ct);
        if (appts.Count > 0)
            db.Appointments.RemoveRange(appts);

        db.Patients.Remove(patient);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success();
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
