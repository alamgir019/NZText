using Microsoft.AspNetCore.Mvc;
using NZ.Attendance.Infrastructure.Contracts;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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

    // Returns monthly job cards for one or more employees: header info, daily attendance rows and totals.
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<EmployeeJobCardResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMonthlyJobCards(
        [FromQuery] List<string>? employeeIds,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] string? search = null,
        [FromQuery] string? unitId = null,
        [FromQuery] string? subunitId = null,
        [FromQuery] string? departmentId = null,
        [FromQuery] string? sectionId = null,
        [FromQuery] string? designationId = null,
        [FromQuery] string? gradeId = null,
        [FromQuery] string? shiftId = null,
        [FromQuery] string? groupId = null,
        [FromQuery] string? employeeType = null,
        [FromQuery] string? employeeCategory = null,
        [FromQuery] string? status = null,
        [FromQuery] DateOnly? joiningDate = null)
    {
        if (month.HasValue && (month < 1 || month > 12))
            return BadRequest(new { code = "INVALID_MONTH", message = "Month must be between 1 and 12." });

        if (fromDate.HasValue && toDate.HasValue && fromDate > toDate)
            return BadRequest(new { code = "INVALID_DATE_RANGE", message = "fromDate cannot be after toDate." });

        var filter = new JobCardFilter(
            employeeIds, year, month, fromDate, toDate,
            search, unitId, subunitId, departmentId, sectionId,
            designationId, gradeId, shiftId, groupId,
            employeeType, employeeCategory, status, joiningDate);

        var results = await _jobCardQuery.GetMonthlyJobCardsAsync(filter, cancellationToken: default);

        var resultList = results.ToList();
        if (resultList.Count == 0)
            return NotFound(new { code = "EMPLOYEES_NOT_FOUND", message = "No matching employees found." });

        return Ok(resultList);
    }
}
