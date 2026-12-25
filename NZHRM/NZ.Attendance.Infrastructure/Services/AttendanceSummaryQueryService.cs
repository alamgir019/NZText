using Microsoft.EntityFrameworkCore;
using NZ.Attendance.Infrastructure.Persistence;
using NZ.Shared.Contracts.Attendance;
using NZ.Attendance.Infrastructure.Contracts;
using NZ.Attendance.Domain.Entities;
using NZ.HRM.Domain.Entities;

namespace NZ.Attendance.Infrastructure.Services;

public class AttendanceSummaryQueryService : IAttendanceSummaryQuery, IAttendanceDashboardQuery, IEmployeeJobCardQuery
{
    private readonly AttendanceDbContext _context;
    private const int GracePeriodMinutes = 30; // Grace period for late arrivals in minutes

    public AttendanceSummaryQueryService(AttendanceDbContext context)
    {
        _context = context;
    }

    public async Task<AttendanceSummaryResult?> GetMonthlySummaryAsync(
        string employeeId,
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var records = await _context.AttProcessedAttendances
            .Where(a => a.EmployeeId == employeeId
                     && a.AttendanceDate >= from
                     && a.AttendanceDate <= to)
            .Select(a => new { a.AttendanceStatus, a.OtPayableHours })
            .ToListAsync(cancellationToken);

        if (!records.Any()) return null;

        var presentDays = records.Count(r => r.AttendanceStatus == "P" || r.AttendanceStatus == "Present");
        var absentDays = records.Count(r => r.AttendanceStatus == "A" || r.AttendanceStatus == "Absent");
        var lateDays = records.Count(r => r.AttendanceStatus == "L" || r.AttendanceStatus == "Late");
        var totalOt = records.Sum(r => r.OtPayableHours);

        return new AttendanceSummaryResult(
            employeeId,
            presentDays,
            absentDays,
            lateDays,
            totalOt,
            0m);
    }

    public async Task<ShiftAttendanceSummaryResult?> GetShiftSummaryAsync(
        string? shiftId = null,
        DateOnly? attendanceDate = null,
        bool includeDepartments = true,
        string? departmentId = null,
        CancellationToken cancellationToken = default)
    {
        if (departmentId != "DE756d97bb256b8580d4d71ee0")
            return null;
        var date = attendanceDate ?? DateOnly.FromDateTime(DateTime.Now);

        // Resolve shift
        string source = "USER_SELECTED";
        var resolvedShift = (await _context.MstShifts.ToListAsync(cancellationToken))
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(shiftId) && s.Id == shiftId);

        if (resolvedShift == null)
        {
            if (!string.IsNullOrWhiteSpace(shiftId))
            {
                // requested shift not found
                return null;
            }

            // Auto resolve based on current server time
            source = "AUTO";
            var now = TimeOnly.FromDateTime(DateTime.Now);
            var shifts = await _context.MstShifts.Where(s => s.ShiftType == "Roster").ToListAsync(cancellationToken);
            resolvedShift = shifts.FirstOrDefault(s =>
                (s.StartTime <= s.EndTime && now >= s.StartTime && now < s.EndTime)
                || (s.StartTime > s.EndTime && (now >= s.StartTime || now < s.EndTime)));

            if (resolvedShift == null) return null; // unable to determine
        }

        // Query attendances for the resolved shift and date
        var baseQuery = _context.AttProcessedAttendances
            .Where(a => a.AttendanceDate == date && a.ShiftId == resolvedShift.Id);

        // Join with employee employment to resolve department membership
        var deptQuery = from a in baseQuery
                        join emp in _context.HrmEmployeeEmployments
                            on a.EmployeeId equals emp.EmployeeId into empj
                        from emp in empj.DefaultIfEmpty()
                        select new
                        {
                            DepartmentId = emp != null ? emp.DepartmentId ?? string.Empty : string.Empty,
                            a.EmployeeId,
                            a.AttendanceStatus,
                            a.OtPayableHours,
                            a.ActualInTime
                        };

        // Apply optional department filter
        if (!string.IsNullOrWhiteSpace(departmentId))
        {
            deptQuery = deptQuery.Where(d => d.DepartmentId == departmentId);
        }

        var deptRows = await deptQuery.ToListAsync(cancellationToken);

        // Determine shift In/Out time windows using grace period (GraceMinutes on shift, falling back to default)
        var graceMinutes = resolvedShift.GraceMinutes > 0 ? resolvedShift.GraceMinutes : GracePeriodMinutes;
        var inWindowStart = resolvedShift.StartTime.AddMinutes(-graceMinutes);
        var inWindowEnd = resolvedShift.StartTime.AddMinutes(graceMinutes);
        var outWindowStart = resolvedShift.EndTime.AddMinutes(-graceMinutes);
        var outWindowEnd = resolvedShift.EndTime.AddMinutes(graceMinutes);

        bool IsWithinWindow(TimeOnly time, TimeOnly windowStart, TimeOnly windowEnd)
        {
            return windowStart <= windowEnd
                ? time >= windowStart && time <= windowEnd
                : time >= windowStart || time <= windowEnd; // window wraps past midnight
        }

        bool IsPresent(TimeOnly? inTime) => inTime.HasValue && IsWithinWindow(inTime.Value, inWindowStart, inWindowEnd);

        var deptGroups = deptRows
            .GroupBy(d => d.DepartmentId)
            .Select(g => new
            {
                DepartmentId = g.Key,
                TotalEmployees = g.Select(x => x.EmployeeId).Distinct().Count(),
                PresentCount = g.Count(x => IsPresent(x.ActualInTime.HasValue ? TimeOnly.FromDateTime(x.ActualInTime.Value) : null)),
                AbsentCount = g.Count(x => !IsPresent(x.ActualInTime.HasValue ? TimeOnly.FromDateTime(x.ActualInTime.Value) : null)),
                OnOtCount = g.Count(x => x.OtPayableHours > 0)
            }).ToList();

        // Resolve department names from master, if available
        var deptIds = deptGroups.Select(d => d.DepartmentId).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
        var deptNames = new Dictionary<string, string>();
        if (deptIds.Any())
        {
            var deptMasters = await _context.MstDepartments
                .Where(d => deptIds.Contains(d.Id))
                .ToListAsync(cancellationToken);

            deptNames = deptMasters.ToDictionary(d => d.Id, d => string.IsNullOrWhiteSpace(d.DepartmentName) ? d.Id : d.DepartmentName);
        }

        var departments = deptGroups.Select(g =>
        {
            var total = g.TotalEmployees;
            var present = g.PresentCount;
            var onot = g.OnOtCount;
            var totalOnDutyDept = present + onot;
            var presentPct = total > 0 ? Math.Round((decimal)present * 100m / total, 2) : 0m;

            var deptName = string.Empty;
            if (!string.IsNullOrEmpty(g.DepartmentId) && deptNames.TryGetValue(g.DepartmentId, out var name)) deptName = name;
            if (string.IsNullOrEmpty(deptName)) deptName = string.IsNullOrEmpty(g.DepartmentId) ? "Unknown" : g.DepartmentId;

            return new DepartmentAttendance(
                g.DepartmentId,
                deptName,
                total,
                present,
                g.AbsentCount,
                onot,
                totalOnDutyDept,
                presentPct);
        }).ToList();

        // Aggregate totals from departments to ensure consistency
        var totalEmployees = departments.Sum(d => d.TotalEmployees);
        var presentCount = departments.Sum(d => d.PresentCount);
        var absentCount = departments.Sum(d => d.AbsentCount);
        var onOtCount = departments.Sum(d => d.OnOtCount);
        var totalOnDuty = departments.Sum(d => d.TotalOnDuty);

        decimal presentPercentage = totalEmployees > 0 ? Math.Round((decimal)presentCount * 100m / totalEmployees, 2) : 0m;
        decimal absentPercentage = totalEmployees > 0 ? Math.Round((decimal)absentCount * 100m / totalEmployees, 2) : 0m;
        decimal onOtPercentage = totalEmployees > 0 ? Math.Round((decimal)onOtCount * 100m / totalEmployees, 2) : 0m;
        decimal totalOnDutyPercentage = totalEmployees > 0 ? Math.Round((decimal)totalOnDuty * 100m / totalEmployees, 2) : 0m;

        var summary = new ShiftSummary(
            totalEmployees,
            presentCount,
            presentPercentage,
            absentCount,
            absentPercentage,
            onOtCount,
            onOtPercentage,
            totalOnDuty,
            totalOnDutyPercentage);

        var totals = new ShiftTotals(
            totalEmployees,
            presentCount,
            absentCount,
            onOtCount,
            totalOnDuty,
            presentPercentage);

        var result = new ShiftAttendanceSummaryResult(
            new ShiftInfo(resolvedShift.Id, resolvedShift.ShiftName, source),
            date,
            DateTime.UtcNow,
            summary,
            departments,
            totals);

        return result;
    }

    public async Task<PunchSummaryResult?> GetPunchSummaryAsync(
        string unitId,
        bool isPrevious = false,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;

        // load roster shifts
        var shifts = await _context.MstShifts.Where(s => s.ShiftType == "Roster").ToListAsync(cancellationToken);
        if (!shifts.Any()) return null;

        // Build candidate ranges for today and yesterday to support overnight shifts
        var candidates = new List<(MstShift shift, DateTime start, DateTime end)>();
        foreach (var s in shifts)
        {
            var startToday = DateTime.Today.Add(s.StartTime.ToTimeSpan());
            DateTime endToday;
            if (s.StartTime <= s.EndTime)
                endToday = DateTime.Today.Add(s.EndTime.ToTimeSpan());
            else
                endToday = DateTime.Today.AddDays(1).Add(s.EndTime.ToTimeSpan());

            candidates.Add((s, startToday, endToday));

            var startYesterday = DateTime.Today.AddDays(-1).Add(s.StartTime.ToTimeSpan());
            DateTime endYesterday;
            if (s.StartTime <= s.EndTime)
                endYesterday = DateTime.Today.AddDays(-1).Add(s.EndTime.ToTimeSpan());
            else
                endYesterday = DateTime.Today.Add(s.EndTime.ToTimeSpan());

            candidates.Add((s, startYesterday, endYesterday));
        }

        (MstShift shift, DateTime start, DateTime end)? selected = null;
        if (!isPrevious)
        {
            selected = candidates.FirstOrDefault(c => now >= c.start && now < c.end);
        }
        else
        {
            selected = candidates.Where(c => c.end < now).OrderByDescending(c => c.end).FirstOrDefault();
        }

        if (selected == null || selected?.shift == null) return null;

        var resolvedShift = selected.Value.shift;
        var attendanceDate = DateOnly.FromDateTime(selected.Value.start.Date);

        var query = from a in _context.AttProcessedAttendances
                    join emp in _context.HrmEmployeeEmployments on a.EmployeeId equals emp.EmployeeId into empj
                    from emp in empj.DefaultIfEmpty()
                    where a.AttendanceDate == attendanceDate && a.ShiftId == resolvedShift.Id && emp.UnitId == unitId
                    select new { a.EmployeeId, a.ActualInTime, a.ActualOutTime };

        var list = await query.ToListAsync(cancellationToken);

        var inPunch = list.Count(x => x.ActualInTime.HasValue);
        var outPunch = list.Count(x => x.ActualOutTime.HasValue);
        var missingIn = list.Count(x => !x.ActualInTime.HasValue);
        var missingOut = list.Count(x => !x.ActualOutTime.HasValue);
        var headCount = list.Select(x => x.EmployeeId).Distinct().Count();

        return new PunchSummaryResult(
            resolvedShift.Id,
            resolvedShift.ShiftName,
            attendanceDate,
            DateTime.UtcNow,
            inPunch,
            outPunch,
            missingIn,
            missingOut,
            headCount);
    }

    public async Task<IEnumerable<EmployeeJobCardResult>> GetMonthlyJobCardsAsync(
        JobCardFilter filter,
        CancellationToken cancellationToken = default)
    {
        var ids = filter.EmployeeIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct()
            .ToList() ?? new List<string>();

        if (!ids.Any())
        {
            var query = from m in _context.HrmEmployeeMasters
                        join emp in _context.HrmEmployeeEmployments
                            on m.Id equals emp.EmployeeId into empJoin
                        from emp in empJoin.DefaultIfEmpty()
                        select new { m, emp };

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var term = filter.Search.Trim().ToLower();
                query = query.Where(x =>
                    x.m.EmployeeCode.ToLower().Contains(term) ||
                    x.m.EmployeeName.ToLower().Contains(term));
            }

            if (!string.IsNullOrWhiteSpace(filter.EmployeeType))
                query = query.Where(x => x.m.EmployeeNature == filter.EmployeeType);

            if (!string.IsNullOrWhiteSpace(filter.Status))
                query = query.Where(x => x.m.Status == filter.Status);

            if (!string.IsNullOrWhiteSpace(filter.UnitId))
                query = query.Where(x => x.emp != null && x.emp.UnitId == filter.UnitId);

            if (!string.IsNullOrWhiteSpace(filter.SubunitId))
                query = query.Where(x => x.emp != null && x.emp.SubunitId == filter.SubunitId);

            if (!string.IsNullOrWhiteSpace(filter.DepartmentId))
                query = query.Where(x => x.emp != null && x.emp.DepartmentId == filter.DepartmentId);

            if (!string.IsNullOrWhiteSpace(filter.SectionId))
                query = query.Where(x => x.emp != null && x.emp.SectionId == filter.SectionId);

            if (!string.IsNullOrWhiteSpace(filter.DesignationId))
                query = query.Where(x => x.emp != null && x.emp.DesignationId == filter.DesignationId);

            if (!string.IsNullOrWhiteSpace(filter.GradeId))
                query = query.Where(x => x.emp != null && x.emp.GradeId == filter.GradeId);

            if (!string.IsNullOrWhiteSpace(filter.ShiftId))
                query = query.Where(x => x.emp != null && x.emp.ShiftId == filter.ShiftId);

            if (!string.IsNullOrWhiteSpace(filter.GroupId))
                query = query.Where(x => x.emp != null && x.emp.GroupId == filter.GroupId);

            if (!string.IsNullOrWhiteSpace(filter.EmployeeCategory))
                query = query.Where(x => x.emp != null && x.emp.EmployeeCategory == filter.EmployeeCategory);

            if (filter.JoiningDate.HasValue)
                query = query.Where(x => x.emp != null && x.emp.JoiningDate == filter.JoiningDate.Value);

            ids = await query
                .Select(x => x.m.Id)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        if (!ids.Any()) return Enumerable.Empty<EmployeeJobCardResult>();

        var employees = await _context.HrmEmployeeMasters
            .Where(e => ids.Contains(e.Id))
            .ToListAsync(cancellationToken);

        if (!employees.Any()) return Enumerable.Empty<EmployeeJobCardResult>();

        var employments = await _context.HrmEmployeeEmployments
            .Where(e => ids.Contains(e.EmployeeId))
            .ToListAsync(cancellationToken);
        var employmentsByEmployee = employments
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());

        var today = DateOnly.FromDateTime(DateTime.Today);
        var endDate = filter.EndDate ?? (filter.StartDate.HasValue
            ? filter.StartDate.Value.AddMonths(1).AddDays(-1)
            : new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1));
        var startDate = filter.StartDate ?? new DateOnly(endDate.Year, endDate.Month, 1);

        var allRecords = await _context.AttProcessedAttendances
            .Where(a => ids.Contains(a.EmployeeId)
                     && a.AttendanceDate >= startDate
                     && a.AttendanceDate <= endDate)
            .OrderBy(a => a.AttendanceDate)
            .ToListAsync(cancellationToken);
        var recordsByEmployee = allRecords.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var subsequentAttendances = await _context.AttProcessedAttendances
            .AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId)
                     && a.AttendanceDate > endDate
                     && a.AttendanceDate <= endDate.AddDays(2))
            .Select(a => new { a.EmployeeId, a.ActualInTime })
            .ToListAsync(cancellationToken);
        var attendanceStartsByEmployee = allRecords
            .Select(a => new { a.EmployeeId, a.ActualInTime })
            .Concat(subsequentAttendances)
            .Where(a => a.ActualInTime.HasValue)
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.ActualInTime!.Value).OrderBy(t => t).ToList());

        var processedPunches = await _context.AttProcessedPunches
            .AsNoTracking()
            .Where(p => ids.Contains(p.EmployeeId)
                     && p.PunchDate >= startDate
                     && p.PunchDate <= endDate.AddDays(2))
            .Select(p => new JobCardPunch(p.EmployeeId, p.Id, p.PunchDate, p.RawPunchTime, p.AdjustedPunchTime, p.PunchType))
            .ToListAsync(cancellationToken);
        var punchesByEmployeeAndDate = processedPunches
            .GroupBy(p => (p.EmployeeId, p.PunchDate))
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.RawPunchTime).ThenBy(p => p.Id).ToList());

        // Resolve lookups once for all employees to avoid repeated queries
        var departmentIds = employments.Select(e => e.DepartmentId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var designationIds = employments.Select(e => e.DesignationId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var gradeIds = employments.Select(e => e.GradeId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var subunitIds = employments.Select(e => e.SubunitId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var unitIds = employments.Select(e => e.UnitId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();

        var departments = departmentIds.Any()
            ? await _context.MstDepartments.Where(d => departmentIds.Contains(d.Id)).ToListAsync(cancellationToken)
            : new List<MstDepartment>();
        var designations = designationIds.Any()
            ? await _context.MstDesignations.Where(d => designationIds.Contains(d.Id)).ToListAsync(cancellationToken)
            : new List<MstDesignation>();
        var grades = gradeIds.Any()
            ? await _context.MstGrades.Where(g => gradeIds.Contains(g.Id)).ToListAsync(cancellationToken)
            : new List<MstGrade>();
        var subunits = subunitIds.Any()
            ? await _context.MstSubunits.Where(s => subunitIds.Contains(s.Id)).ToListAsync(cancellationToken)
            : new List<MstSubunit>();
        var units = unitIds.Any()
            ? await _context.MstUnits.Where(u => unitIds.Contains(u.Id)).ToListAsync(cancellationToken)
            : new List<MstUnit>();

        var departmentsById = departments.ToDictionary(d => d.Id, d => d);
        var designationsById = designations.ToDictionary(d => d.Id, d => d);
        var gradesById = grades.ToDictionary(g => g.Id, g => g);
        var subunitsById = subunits.ToDictionary(s => s.Id, s => s);
        var unitsById = units.ToDictionary(u => u.Id, u => u);

        var shiftIds = allRecords.Select(r => r.ShiftId)
            .Concat(employments.Select(e => e.ShiftId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct()
            .ToList();
        var shifts = shiftIds.Any()
            ? await _context.MstShifts.Where(s => shiftIds.Contains(s.Id)).ToListAsync(cancellationToken)
            : new List<MstShift>();
        var shiftsById = shifts.ToDictionary(s => s.Id, s => s);

        var holidays = await _context.LevHolidayCalendars
            .Where(h => h.IsActive && h.HolidayDate >= startDate && h.HolidayDate <= endDate)
            .Select(h => new { h.HolidayDate, h.UnitId })
            .ToListAsync(cancellationToken);

        var results = new List<EmployeeJobCardResult>();

        foreach (var employee in employees)
        {
            employmentsByEmployee.TryGetValue(employee.Id, out var employment);
            recordsByEmployee.TryGetValue(employee.Id, out var records);
            records ??= new List<AttProcessedAttendance>();

            // Resolve department/designation/grade/unit/subunit names
            string department = string.Empty;
            string designation = string.Empty;
            string grade = string.Empty;
            string dimension = string.Empty;

            if (employment != null)
            {
                if (!string.IsNullOrWhiteSpace(employment.DepartmentId) && departmentsById.TryGetValue(employment.DepartmentId, out var dept))
                    department = dept.DepartmentName ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(employment.DesignationId) && designationsById.TryGetValue(employment.DesignationId, out var desig))
                    designation = desig.DesignationName ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(employment.GradeId) && gradesById.TryGetValue(employment.GradeId, out var g))
                    grade = g.GradeName ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(employment.SubunitId) && subunitsById.TryGetValue(employment.SubunitId, out var subunit))
                    dimension = subunit.SubunitName ?? string.Empty;
                else if (!string.IsNullOrWhiteSpace(employment.UnitId) && unitsById.TryGetValue(employment.UnitId, out var unit))
                    dimension = unit.UnitName ?? string.Empty;
            }

            // Pick the primary shift for the header (most frequently used shift in the month, falling back to employment's shift)
            var primaryShiftId = records
                .Where(r => !string.IsNullOrWhiteSpace(r.ShiftId))
                .GroupBy(r => r.ShiftId)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault() ?? employment?.ShiftId;

            MstShift? primaryShift = null;
            var primaryShiftName = string.Empty;
            if (!string.IsNullOrWhiteSpace(primaryShiftId) && shiftsById.TryGetValue(primaryShiftId!, out primaryShift))
            {
                primaryShiftName = $"{primaryShift.ShiftCode} {primaryShift.StartTime:HH:mm}-{primaryShift.EndTime:HH:mm}";
            }

            var recordsByDate = records
                .GroupBy(r => r.AttendanceDate)
                .ToDictionary(g => g.Key, g => g.First());
            attendanceStartsByEmployee.TryGetValue(employee.Id, out var attendanceStarts);

            var days = new List<EmployeeJobCardDay>();
            for (var date = startDate; date <= endDate; date = date.AddDays(1))
            {
                recordsByDate.TryGetValue(date, out var r);

                MstShift? shift = null;
                if (r != null && !string.IsNullOrWhiteSpace(r.ShiftId))
                    shiftsById.TryGetValue(r.ShiftId, out shift);
                shift ??= primaryShift;

                var isWeeklyOff = !string.IsNullOrWhiteSpace(employment?.WeeklyOffDay)
                    && date.DayOfWeek.ToString()
                        .Equals(employment.WeeklyOffDay.Trim(), StringComparison.OrdinalIgnoreCase);

                var isGazettedHoliday = holidays.Any(h =>
                    h.HolidayDate == date &&
                    (string.IsNullOrWhiteSpace(h.UnitId) || h.UnitId == employment?.UnitId));

                var hasAnyPunch = r != null && (
                    r.ActualInTime.HasValue
                    || r.ActualOutTime.HasValue
                    || r.AttendanceStatus == "P"
                    || r.AttendanceStatus == "Present");

                var hasCompletePunch = r != null && r.ActualInTime.HasValue && r.ActualOutTime.HasValue;

                var status = isGazettedHoliday
                    ? (hasAnyPunch ? "Holiday Attendance" : (isWeeklyOff ? "Weekly Off" : "Holiday"))
                    : (isWeeklyOff
                        ? (hasAnyPunch ? "Weekly Off Attendance" : "Weekly Off")
                        : (r?.AttendanceStatus ?? "Absent"));

                var dutyTime = TimeSpan.FromHours((double)(r?.WorkedHours ?? 0m));
                var duration = hasCompletePunch
                    ? $"{(int)dutyTime.TotalHours:D2}:{dutyTime.Minutes:D2}"
                    : null;

                var otPayableHours = (status == "Weekly Off Attendance" || status == "Holiday Attendance") && !hasCompletePunch
                    ? 0m
                    : (r?.OtPayableHours ?? 0m);

                var dayPunches = Enumerable.Range(0, 3)
                    .SelectMany(offset => punchesByEmployeeAndDate.TryGetValue((employee.Id, date.AddDays(offset)), out var punches)
                        ? punches : Enumerable.Empty<JobCardPunch>())
                    .ToList();
                var (otInTime, otOutTime) = GetOtTimes(date, shift, r?.ActualInTime, r?.ActualOutTime, dayPunches, attendanceStarts);

                days.Add(new EmployeeJobCardDay(
                    date,
                    date.ToString("dd/MM/yyyy") + " " + date.DayOfWeek.ToString().Substring(0, 2),
                    status,
                    r?.ActualInTime.HasValue == true ? TimeOnly.FromDateTime(r.ActualInTime.Value) : null,
                    shift?.StartTime,
                    shift?.EndTime,
                    shift?.ShiftName,
                    r?.ActualOutTime,
                    r?.ActualOutTime.HasValue == true ? TimeOnly.FromDateTime(r.ActualOutTime.Value) : null,
                    duration,
                    otPayableHours,
                    otInTime,
                    otOutTime));
            }

            var presentDays = days.Count(d => d.Status == "P" || d.Status == "Present");
            var absentDays = days.Count(d => d.Status == "A" || d.Status == "Absent");
            var leaveDays = days.Count(d => d.Status == "L" || d.Status == "Leave");
            var gazetteHolidayDays = days.Count(d => d.Status == "GH" || d.Status == "Holiday" || d.Status == "Holiday Attendance");
            var weeklyHolidayDays = days.Count(d => d.Status == "WH" || d.Status == "WeeklyOff" || d.Status == "Weekly Off" || d.Status == "Weekly Off Attendance");
            var totalWorkedHours = records.Sum(r => r.WorkedHours);
            var totalOtHours = days.Sum(d => d.OtPayableHours);

            var header = new EmployeeJobCardHeader(
                employee.Id,
                employee.EmployeeCode,
                employee.EmployeeName,
                dimension,
                designation,
                employment?.JoiningDate,
                department,
                grade,
                primaryShiftName,
                startDate,
                endDate);

            var totals = new EmployeeJobCardTotals(
                presentDays,
                absentDays,
                leaveDays,
                gazetteHolidayDays,
                weeklyHolidayDays,
                totalWorkedHours,
                totalOtHours);

            results.Add(new EmployeeJobCardResult(header, days, totals));
        }

        return results;
    }

    private sealed record JobCardPunch(
        string EmployeeId,
        string Id,
        DateOnly PunchDate,
        TimeOnly RawPunchTime,
        TimeOnly AdjustedPunchTime,
        string PunchType)
    {
        public DateTime RawDateTime => PunchDate.ToDateTime(RawPunchTime);
    }

    private static (TimeOnly? InTime, TimeOnly? OutTime) GetOtTimes(
        DateOnly attendanceDate,
        MstShift? shift,
        DateTime? actualIn,
        DateTime? actualOut,
        IReadOnlyList<JobCardPunch> punches,
        IReadOnlyList<DateTime>? attendanceStarts)
    {
        if (shift == null || !actualIn.HasValue || !actualOut.HasValue)
            return (null, null);

        var shiftStart = attendanceDate.ToDateTime(shift.StartTime);
        var shiftEndDate = shift.EndTime < shift.StartTime ? attendanceDate.AddDays(1) : attendanceDate;
        var shiftEnd = shiftEndDate.ToDateTime(shift.EndTime);
        var dayStart = attendanceDate.ToDateTime(new TimeOnly(6, 0));
        var dayEnd = dayStart.AddDays(1);
        var outLimit = dayEnd.AddDays(1);
        var nextAttendanceStart = attendanceStarts?.FirstOrDefault(t => t > actualOut.Value);
        if (nextAttendanceStart.HasValue && nextAttendanceStart.Value != default && nextAttendanceStart.Value < outLimit)
            outLimit = nextAttendanceStart.Value;

        JobCardPunch? firstOtIn = null;
        JobCardPunch? lastOtOut = null;
        foreach (var punch in punches)
        {
            var time = punch.RawDateTime;
            if (time < dayStart || time >= outLimit)
                continue;

            if (time < dayEnd && IsPunchType(punch, "In"))
            {
                var beforeShift = time < shiftStart && time < actualIn.Value;
                var afterShift = time >= shiftEnd && time > actualOut.Value;
                if (!beforeShift && !afterShift)
                    continue;

                var sessionEnd = beforeShift
                    ? (actualIn.Value < shiftStart ? actualIn.Value : shiftStart)
                    : outLimit;
                var matchingOut = punches.LastOrDefault(p => IsPunchType(p, "Out")
                    && p.RawDateTime > time && p.RawDateTime < sessionEnd);
                if (matchingOut != null)
                {
                    firstOtIn ??= punch;
                    if (lastOtOut == null || matchingOut.RawDateTime > lastOtOut.RawDateTime)
                        lastOtOut = matchingOut;
                }
            }
        }

        if (firstOtIn != null && lastOtOut != null)
            return (firstOtIn.AdjustedPunchTime, lastOtOut.AdjustedPunchTime);

        var attendanceOut = punches.FirstOrDefault(p => IsPunchType(p, "Out") && p.RawDateTime == actualOut.Value);
        if (attendanceOut == null)
            return (null, null);

        var adjustedOut = attendanceOut.PunchDate.ToDateTime(attendanceOut.AdjustedPunchTime);
        var adjustment = adjustedOut - actualOut.Value;
        if (adjustment > TimeSpan.FromHours(12))
            adjustedOut = adjustedOut.AddDays(-1);
        else if (adjustment < -TimeSpan.FromHours(12))
            adjustedOut = adjustedOut.AddDays(1);

        if (actualIn.Value < shiftStart)
            return (TimeOnly.FromDateTime(actualIn.Value), shift.StartTime);

        var otStart = actualIn.Value > shiftEnd ? actualIn.Value : shiftEnd;
        return adjustedOut > otStart
            ? (TimeOnly.FromDateTime(otStart), TimeOnly.FromDateTime(adjustedOut))
            : (null, null);
    }

    private static bool IsPunchType(JobCardPunch punch, string type) =>
        string.Equals(punch.PunchType?.Trim(), type, StringComparison.OrdinalIgnoreCase);
}
