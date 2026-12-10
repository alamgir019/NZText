using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NZ.Attendance.Infrastructure.Contracts;

public interface IEmployeeJobCardQuery
{
    Task<IEnumerable<EmployeeJobCardResult>> GetMonthlyJobCardsAsync(
        IEnumerable<string>? employeeIds,
        int year,
        int month,
        string? designationId = null,
        string? sectionId = null,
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
    int Year,
    int Month);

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
    decimal OtPayableHours);

public record EmployeeJobCardTotals(
    int PresentDays,
    int AbsentDays,
    int LeaveDays,
    int GazetteHolidayDays,
    int WeeklyHolidayDays,
    decimal TotalWorkedHours,
    decimal TotalOtHours);
