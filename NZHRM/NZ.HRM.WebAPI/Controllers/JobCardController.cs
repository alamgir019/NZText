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
        [FromQuery] int year,
        [FromQuery] int month,
        [FromQuery] string? designationId = null,
        [FromQuery] string? sectionId = null)
    {
        var hasEmployees = employeeIds != null && employeeIds.Any(id => !string.IsNullOrWhiteSpace(id));
        var hasDesignation = !string.IsNullOrWhiteSpace(designationId);
        var hasSection = !string.IsNullOrWhiteSpace(sectionId);

        if (!hasEmployees && !hasDesignation && !hasSection)
            return BadRequest(new { code = "FILTER_REQUIRED", message = "Provide employeeIds, designationId, or sectionId." });

        if (month < 1 || month > 12)
            return BadRequest(new { code = "INVALID_MONTH", message = "Month must be between 1 and 12." });

        var results = await _jobCardQuery.GetMonthlyJobCardsAsync(
            employeeIds, year, month, designationId, sectionId, cancellationToken: default);

        var resultList = results.ToList();
        if (resultList.Count == 0)
            return NotFound(new { code = "EMPLOYEES_NOT_FOUND", message = "No matching employees found." });

        return Ok(resultList);
    }
}
