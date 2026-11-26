using Microsoft.EntityFrameworkCore;
using NZ.Attendance.Domain.Entities;
using NZ.HRM.Domain.Entities;
using NZ.Leave.Domain.Entities;

namespace NZ.Attendance.Infrastructure.Persistence;

public class AttendanceDbContext : DbContext
{
    public AttendanceDbContext(DbContextOptions<AttendanceDbContext> options) : base(options) { }

    public DbSet<AttDeviceMaster> AttDeviceMasters => Set<AttDeviceMaster>();
    public DbSet<AttDeviceSyncLog> AttDeviceSyncLogs => Set<AttDeviceSyncLog>();
    public DbSet<AttRawPunch> AttRawPunches => Set<AttRawPunch>();
    public DbSet<AttProcessedPunch> AttProcessedPunches => Set<AttProcessedPunch>();
    public DbSet<AttShiftRoster> AttShiftRosters => Set<AttShiftRoster>();
    public DbSet<AttOtAuthorization> AttOtAuthorizations => Set<AttOtAuthorization>();
    public DbSet<AttProcessedAttendance> AttProcessedAttendances => Set<AttProcessedAttendance>();
    public DbSet<AttAttendanceException> AttAttendanceExceptions => Set<AttAttendanceException>();
    public DbSet<AttAttendanceExceptionHistory> AttAttendanceExceptionHistories => Set<AttAttendanceExceptionHistory>();
    public DbSet<AttAttendanceAdjustment> AttAttendanceAdjustments => Set<AttAttendanceAdjustment>();
    public DbSet<AttAttendanceLock> AttAttendanceLocks => Set<AttAttendanceLock>();
    public DbSet<AttProcessingLog> AttProcessingLogs => Set<AttProcessingLog>();
    public DbSet<AttInsideFactoryStatus> AttInsideFactoryStatuses => Set<AttInsideFactoryStatus>();
    public DbSet<AttWeeklyOffPattern> AttWeeklyOffPatterns => Set<AttWeeklyOffPattern>();
    public DbSet<AttOtRequestItem> AttOtRequestItems => Set<AttOtRequestItem>();
    public DbSet<AttOtBalance> AttOtBalances => Set<AttOtBalance>();

    // Cross-module read-only references (owned by HRM module)
    public DbSet<HrmEmployeeMaster> HrmEmployeeMasters => Set<HrmEmployeeMaster>();
    public DbSet<MstShift> MstShifts => Set<MstShift>();
    public DbSet<LevHolidayCalendar> LevHolidayCalendars => Set<LevHolidayCalendar>();
    public DbSet<HrmEmployeeEmployment> HrmEmployeeEmployments => Set<HrmEmployeeEmployment>();
    public DbSet<HrmEmployeeReporting> HrmEmployeeReportings => Set<HrmEmployeeReporting>();
    public DbSet<MstDepartment> MstDepartments => Set<MstDepartment>();
    public DbSet<MstSection> MstSections => Set<MstSection>();
    public DbSet<MstDesignation> MstDesignations => Set<MstDesignation>();
    public DbSet<MstGrade> MstGrades => Set<MstGrade>();
    public DbSet<MstUnit> MstUnits => Set<MstUnit>();
    public DbSet<MstSubunit> MstSubunits => Set<MstSubunit>();
    public DbSet<HrmEmployeeDocument> HrmEmployeeDocuments => Set<HrmEmployeeDocument>();
    public DbSet<WfWorkflowTransaction> WfWorkflowTransactions => Set<WfWorkflowTransaction>();
    public DbSet<WfWorkflowAttachment> WfWorkflowAttachments => Set<WfWorkflowAttachment>();
    // C#
    protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);

    // HrmEmployeeMaster is only a read-only cross-module reference here.
    // Ignore navigations that would otherwise pull in unrelated HRM entity graphs
    // and cause ambiguous relationship errors (e.g., HrmEmployeeReporting has
    // two FKs to HrmEmployeeMaster: Employee/EmployeeId and ReportingEmployee/ReportingEmployeeId).
    modelBuilder.Entity<HrmEmployeeMaster>(entity =>
    {
        entity.Ignore(e => e.Personal);
        entity.Ignore(e => e.Employment);
        entity.Ignore(e => e.Payroll);
        entity.Ignore(e => e.Verification);
        entity.Ignore(e => e.MedicalFitnessCheck);
        entity.Ignore(e => e.Nominees);
        entity.Ignore(e => e.Educations);
        entity.Ignore(e => e.Experiences);
        entity.Ignore(e => e.Trainings);
        entity.Ignore(e => e.FamilyMembers);
        entity.Ignore(e => e.BankAccounts);
        entity.Ignore(e => e.Reportings);
    });

    // HrmEmployeeEmployment is also only a read-only cross-module reference here.
    // Ignore navigations to unrelated master entities not mapped in this DbContext.
    modelBuilder.Entity<HrmEmployeeEmployment>(entity =>
    {
        entity.Ignore(e => e.Employee);
        entity.Ignore(e => e.Group);
        entity.Ignore(e => e.Unit);
        entity.Ignore(e => e.Subunit);
        entity.Ignore(e => e.Section);
        entity.Ignore(e => e.Cell);
        entity.Ignore(e => e.Grade);
        entity.Ignore(e => e.Shift);
        entity.Ignore(e => e.ProcessingGroup);
    });
    modelBuilder.Entity<HrmEmployeeDocument>(entity =>
    {
        entity.Ignore(e => e.Employee);
    });
    modelBuilder.Entity<HrmEmployeeReporting>(entity =>
    {
        entity.Ignore(e => e.Employee);
        entity.Ignore(e => e.ReportingEmployee);
    });
    modelBuilder.Entity<MstDepartment>(entity =>
    {
        entity.Ignore(e => e.DepartmentUnitComplexes);
        entity.Ignore(e => e.Sections);
    });
    modelBuilder.Entity<MstSection>(entity =>
    {
        entity.Ignore(e => e.Department);
        entity.Ignore(e => e.Cells);
    });
    modelBuilder.Entity<MstDesignation>(entity =>
    {
        entity.Ignore(e => e.Grade);
    });
    modelBuilder.Entity<MstGrade>(entity =>
    {
        entity.Ignore(e => e.Designations);
    });
    modelBuilder.Entity<WfWorkflowTransaction>(entity =>
    {
        entity.Ignore(e => e.WorkflowMaster);
        entity.Ignore(e => e.ApprovalHistory);
        entity.Ignore(e => e.PendingApprovals);
        entity.Ignore(e => e.Notifications);
        entity.Ignore(e => e.Attachments);
        entity.Ignore(e => e.Audits);
    });
    modelBuilder.Entity<WfWorkflowAttachment>(entity =>
    {
        entity.Ignore(e => e.WorkflowTransaction);
    });
    // Attendance exception workflow: status stored as integer, audit trail cascades.
    modelBuilder.Entity<AttAttendanceException>(entity =>
    {
        entity.Property(e => e.Status)
              .HasConversion<int>()
              .IsRequired();

        entity.Property(e => e.ExceptionType).HasMaxLength(50);
        entity.Property(e => e.Severity).HasMaxLength(20);
        entity.Property(e => e.Remarks).HasMaxLength(500);

        entity.HasIndex(e => new { e.Status, e.AttendanceDate });
        entity.HasIndex(e => new { e.EmployeeId, e.AttendanceDate });

        entity.HasOne(e => e.Employee)
              .WithMany()
              .HasForeignKey(e => e.EmployeeId)
              .OnDelete(DeleteBehavior.Restrict);

        entity.HasMany(e => e.History)
              .WithOne(h => h.AttendanceException!)
              .HasForeignKey(h => h.AttendanceExceptionId)
              .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<AttAttendanceExceptionHistory>(entity =>
    {
        entity.Property(h => h.FromStatus).HasConversion<int>();
        entity.Property(h => h.ToStatus).HasConversion<int>();
        entity.Property(h => h.ActionBy).HasMaxLength(50).IsRequired();
        entity.Property(h => h.Comments).HasMaxLength(500);

        entity.HasIndex(h => new { h.AttendanceExceptionId, h.ActionOn });
    });

}
}
