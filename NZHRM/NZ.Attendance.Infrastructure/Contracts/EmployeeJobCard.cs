using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NZ.Attendance.Infrastructure.Contracts;

public record JobCardFilter(
    IEnumerable<string>? EmployeeIds = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    string? Search = null,
    string? UnitId = null,
    string? SubunitId = null,
    string? DepartmentId = null,
    string? SectionId = null,
    string? DesignationId = null,
    string? GradeId = null,
    string? ShiftId = null,
    string? GroupId = null,
    string? EmployeeType = null,
    string? EmployeeCategory = null,
    string? Status = null,
    DateOnly? JoiningDate = null);

public interface IEmployeeJobCardQuery
{
    Task<IEnumerable<EmployeeJobCardResult>> GetMonthlyJobCardsAsync(
        JobCardFilter filter,
        CancellationToken cancellationToken = default);
}

public record EmployeeJobCardResult(
    EmployeeJobCardHeader Header,
    IEnumerable<EmployeeJobCardDay> Days,
    EmployeeJobCardTotals Totals);

public record EmployeeJobCardHeader(
    string EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string Dimension,
    string Designation,
    DateOnly? JoiningDate,
    string Department,
    string Grade,
    string ShiftName,
    DateOnly StartDate,
    DateOnly EndDate);

public record EmployeeJobCardDay(
    DateOnly AttendanceDate,
    string DayLabel,
    string? Status,
    TimeOnly? ActualInTime,
    TimeOnly? ShiftStartTime,
    TimeOnly? ShiftEndTime,
    string? ShiftName,
    DateTime? ActualOutTime,
    TimeOnly? ActualOutTimeOnly,
    string? Duration,
    decimal OtPayableHours,
    TimeOnly? OtInTime,
    TimeOnly? OtOutTime);

public record EmployeeJobCardTotals(
    int PresentDays,
    int AbsentDays,
    int LeaveDays,
    int GazetteHolidayDays,
    int WeeklyHolidayDays,
    decimal TotalWorkedHours,
    decimal TotalOtHours);
