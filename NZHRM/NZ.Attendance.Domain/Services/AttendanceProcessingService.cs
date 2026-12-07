using NZ.Attendance.Domain.Entities;
using NZ.HRM.Domain.Entities;

namespace NZ.Attendance.Domain.Services;

public class AttendanceProcessingService
{
    private static readonly TimeOnly AttendanceDayBoundary = new(6, 30);

    public List<AttProcessedAttendance> Process(
        string employeeId,
        IEnumerable<DateOnly> dateRange,
        IEnumerable<(DateOnly Date, TimeOnly Time, string? PunchType)> rawPunches,
        HashSet<DateOnly> holidayDates,
        Dictionary<DateOnly, string> shiftRosterByDate,
        HashSet<DayOfWeek> weeklyOffDays,
        IReadOnlyDictionary<string, MstShift>? shiftsById = null)
    {
        var punchesByAttendanceDate = rawPunches
            .GroupBy(p => p.Time < AttendanceDayBoundary
                ? p.Date.AddDays(-1)
                : p.Date)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(p => p.Date).ThenBy(p => p.Time).ToList());

        var result = new List<AttProcessedAttendance>();

        foreach (var date in dateRange.OrderBy(d => d))
        {
            shiftRosterByDate.TryGetValue(date, out var shiftId);
            MstShift? shift = null;
            if (shiftsById != null && !string.IsNullOrWhiteSpace(shiftId))
                shiftsById.TryGetValue(shiftId, out shift);
            punchesByAttendanceDate.TryGetValue(date, out var dayPunches);
            dayPunches ??= new List<(DateOnly Date, TimeOnly Time, string? PunchType)>();

            if (holidayDates.Contains(date))
            {
                result.Add(BuildRecord(employeeId, date, shiftId, null, null, shift, "Holiday"));
                continue;
            }

            var inPunch = dayPunches.FirstOrDefault(p => IsPunchType(p.PunchType, "In"));
            var hasInPunch = IsPunchType(inPunch.PunchType, "In");

            var outPunch = dayPunches
                .Where(p => IsPunchType(p.PunchType, "Out")
                         && hasInPunch
                         && ToDateTime(p) >= ToDateTime(inPunch)
                         && ToDateTime(p) - ToDateTime(inPunch) <= TimeSpan.FromHours(24))
                .LastOrDefault();
            var hasOutPunch = IsPunchType(outPunch.PunchType, "Out");

            DateTime? actualIn = hasInPunch ? ToDateTime(inPunch) : null;
            DateTime? actualOut = hasOutPunch ? ToDateTime(outPunch) : null;

            if (weeklyOffDays.Contains(date.DayOfWeek))
            {
                result.Add(BuildRecord(employeeId, date, shiftId, actualIn, actualOut, shift, "WeeklyOff"));
                continue;
            }

            var status = dayPunches.Count == 0
                ? "Absent"
                : hasInPunch && hasOutPunch
                    ? "Present"
                    : "Missing Punch";

            result.Add(BuildRecord(employeeId, date, shiftId, actualIn, actualOut, shift, status));
        }

        return result;
    }

    private static AttProcessedAttendance BuildRecord(
        string employeeId,
        DateOnly date,
        string? shiftId,
        DateTime? inTime,
        DateTime? outTime,
        MstShift? shift,
        string status)
    {
        var elapsedHours = inTime.HasValue && outTime.HasValue
            ? (decimal)(outTime.Value - inTime.Value).TotalHours
            : 0m;
        var fullDayHours = shift?.FullDayHours > 0 ? shift.FullDayHours : 8m;
        var workedHours = Math.Min(Math.Max(elapsedHours, 0m), fullDayHours);
        var otWorkedHours = Math.Max(elapsedHours - fullDayHours, 0m);
        var otPayableHours = Math.Floor(otWorkedHours);

        return new AttProcessedAttendance
        {
            EmployeeId = employeeId,
            AttendanceDate = date,
            ShiftId = shiftId,
            ActualInTime = inTime,
            ActualOutTime = outTime,
            PayableInTime = inTime,
            PayableOutTime = outTime,
            WorkedHours = workedHours,
            OtWorkedHours = otWorkedHours,
            OtPayableHours = otPayableHours,
            AttendanceStatus = status,
            ProcessingStatus = "Processed",
            ProcessedDate = DateTime.UtcNow
        };
    }

    private static bool IsPunchType(string? actual, string expected) =>
        string.Equals(actual?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static DateTime ToDateTime((DateOnly Date, TimeOnly Time, string? PunchType) punch) =>
        punch.Date.ToDateTime(punch.Time, DateTimeKind.Utc);
}