using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NZ.Attendance.Application.RawPunches.Handlers;
using NZ.Attendance.Domain.Services;
using NZ.Attendance.Infrastructure.Persistence;
using NZ.Attendance.Infrastructure.PunchPolling;
using NZ.Attendance.Infrastructure.Repositories;
using NZ.Attendance.Infrastructure.Services;
using NZ.HRM.Application.Interfaces.Repositories;
using NZ.Shared.Contracts.Attendance;

namespace NZ.Attendance.Infrastructure.DependencyInjection;

public static class AttendanceModuleRegistration
{
    public static IServiceCollection AddAttendanceModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AttendanceDbContext>(options =>
            options.UseNpgsql(
                configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<IRawPunchRepository, AttRawPunchRepository>();
        services.AddScoped<IProcessedPunchRepository, AttProcessedPunchRepository>();
        services.AddScoped<IAttendanceSummaryQuery, AttendanceSummaryQueryService>();
        // Dashboard query for API
        services.AddScoped< Contracts.IAttendanceDashboardQuery, AttendanceSummaryQueryService>();
        services.AddScoped<Contracts.IEmployeeJobCardQuery, AttendanceSummaryQueryService>();
        // Overtime request handlers and repository
        services.AddScoped<Application.Interfaces.Repositories.IOvertimeRequestRepository, OvertimeRequestRepository>();
        services.AddScoped<Application.OvertimeRequests.Handlers.OvertimeRequestCommandHandler>();
        services.AddScoped<Application.OvertimeRequests.Queries.GetOvertimeRequestById.GetOvertimeRequestByIdQueryHandler>();
        services.AddScoped<Application.OvertimeRequests.Queries.GetAllOvertimeRequests.GetAllOvertimeRequestsQueryHandler>();
        services.AddScoped<Application.OvertimeRequests.Queries.GetEmployeesByShift.GetEmployeesByShiftQueryHandler>();

        // Attendance exception workflow, repository and handlers
        services.AddScoped<AttendanceExceptionWorkflow>();
        services.AddScoped<Application.Interfaces.Repositories.IAttendanceExceptionRepository, AttendanceExceptionRepository>();
        services.AddScoped<Application.AttendanceExceptions.Handlers.AttendanceExceptionCommandHandler>();
        services.AddScoped<Application.AttendanceExceptions.Commands.ProcessAttendanceExceptionAction.ProcessAttendanceExceptionActionCommandHandler>();
        services.AddScoped<Application.AttendanceExceptions.Queries.GetAllAttendanceExceptions.GetAllAttendanceExceptionsQueryHandler>();
        services.AddScoped<Application.AttendanceExceptions.Queries.GetAttendanceExceptionById.GetAttendanceExceptionByIdQueryHandler>();

        services.Configure<PunchPollingOptions>(configuration.GetSection("PunchPolling"));
        services.AddHttpClient<IDevicePunchSource, VirdiApiDevicePunchSource>();
        //services.AddHostedService<PunchPollingBackgroundService>();


        // Register RawPunch Handlers
        services.AddScoped<RawPunchCommandHandler>();
        services.AddScoped<PunchProcessingService>();
        // Note: PunchProcessingService and AttendanceProcessingService are registered by AddAttendanceModule()
        services.AddScoped<QueryHandler>();

        return services;
    }
}
