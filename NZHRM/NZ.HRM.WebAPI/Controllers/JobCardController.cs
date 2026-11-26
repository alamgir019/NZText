using Microsoft.AspNetCore.Mvc;
using NZ.Attendance.Infrastructure.Contracts;

namespace NZ.HRM.WebAPI.Controllers;

[ApiController]
[Route("api/job-card")]
public class JobCardController : ControllerBase
{
    private readonly IEmployeeJobCardQuery _jobCardQuery;

    public JobCardController(IEmployeeJobCardQuery jobCardQuery)
    {
        _jobCardQuery = jobCardQuery;
    }

    // Returns monthly job card for an employee: header info, daily attendance rows and totals.
    [HttpGet("{employeeId}")]
    [ProducesResponseType(typeof(EmployeeJobCardResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMonthlyJobCard(
        string employeeId,
        [FromQuery] int year,
        [FromQuery] int month)
    {
        if (string.IsNullOrWhiteSpace(employeeId))
            return BadRequest(new { code = "EMPLOYEE_REQUIRED", message = "EmployeeId is required." });

        if (month < 1 || month > 12)
            return BadRequest(new { code = "INVALID_MONTH", message = "Month must be between 1 and 12." });

        var result = await _jobCardQuery.GetMonthlyJobCardAsync(employeeId, year, month, cancellationToken: default);

        if (result == null)
            return NotFound(new { code = "EMPLOYEE_NOT_FOUND", message = "Employee not found." });

        return Ok(result);
    }
}
