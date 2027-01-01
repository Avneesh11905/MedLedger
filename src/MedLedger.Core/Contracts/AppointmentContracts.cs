using MedLedger.Core.Entities;
using MedLedger.SharedKernel;

namespace MedLedger.Core.Contracts;

public sealed record BookAppointmentCommand(
    Guid PatientId,
    DateTimeOffset ScheduledStartUtc,
    int DurationMinutes,
    string? ChiefComplaint,
    string? InternalNotes,
    bool IsWalkIn,
    bool AllowOverlapOverride,
    string? VisitType = null,
    Guid? FollowUpOfConsultationId = null);

public sealed record UpdateAppointmentCommand(
    DateTimeOffset ScheduledStartUtc,
    int DurationMinutes,
    string? ChiefComplaint,
    string? InternalNotes,
    bool AllowOverlapOverride = false,
    string? VisitType = null,
    Guid? FollowUpOfConsultationId = null);

public interface IAppointmentService
{
    Task<IReadOnlyList<Appointment>> GetScheduleAsync(DateOnly localDate, CancellationToken ct = default);
    Task<IReadOnlyList<Appointment>> GetByPatientAsync(Guid patientId, CancellationToken ct = default);
    Task<Result<Appointment>> BookAsync(BookAppointmentCommand cmd, CancellationToken ct = default);
    Task<Result<Appointment>> RescheduleAsync(Guid id, DateTimeOffset newStartUtc, DateTimeOffset newEndUtc, bool allowOverlapOverride = false, CancellationToken ct = default);
    Task<Result<Appointment>> UpdateAsync(Guid id, UpdateAppointmentCommand cmd, CancellationToken ct = default);
    Task<Result<Appointment>> UpdateStatusAsync(Guid id, string status, CancellationToken ct = default);
    Task<IReadOnlyList<NotificationOutbox>> GetTodaysRemindersAsync(CancellationToken ct = default);
    Task<Result<string>> OpenPatientWhatsAppLinkAsync(Guid outboxId, CancellationToken ct = default);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);
}
