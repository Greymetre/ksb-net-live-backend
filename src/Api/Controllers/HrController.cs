using Api.Filters;
using Application.DTOs.Hr;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class HrController : ControllerBase
{
    private readonly IHrService _hrService;
    private readonly IHrRepository _hrRepository;

    public HrController(IHrService hrService, IHrRepository hrRepository)
    {
        _hrService = hrService;
        _hrRepository = hrRepository;
    }

    [HttpGet("hr/options")]
    public async Task<IActionResult> Options(CancellationToken cancellationToken) =>
        Ok(await _hrService.GetOptionsAsync(CurrentUserId(), cancellationToken));

    [HttpGet("tours/ajax-user-districts")]
    public async Task<IActionResult> UserDistricts([FromQuery(Name = "user_id")] ulong userId, CancellationToken cancellationToken)
    {
        if (!await CanAccessUserAsync(userId, cancellationToken)) return Forbid();
        return Ok(await _hrService.GetUserDistrictsAsync(userId, cancellationToken));
    }

    [HttpGet("tours/ajax-user-cities-by-district")]
    public async Task<IActionResult> UserCities([FromQuery(Name = "user_id")] ulong userId, [FromQuery(Name = "district_id")] ulong districtId, CancellationToken cancellationToken)
    {
        if (!await CanAccessUserAsync(userId, cancellationToken)) return Forbid();
        return Ok(await _hrService.GetUserCitiesAsync(userId, districtId, cancellationToken));
    }

    [RequirePermission("holiday.view")]
    [HttpGet("holidays")]
    [HttpGet("holiday")]
    public async Task<IActionResult> Holidays([FromQuery] string? search, [FromQuery(Name = "holiday_for")] string? holidayFor, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong[] divisionIds, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _hrService.GetHolidaysAsync(new HolidayListFilterDto { FinancialYear = financialYear, Search = search, HolidayFor = holidayFor, BranchId = branchId, DivisionIds = divisionIds }, cancellationToken));

    [RequirePermission("holiday.view")]
    [HttpGet("holidays/{id}")]
    [HttpGet("holiday/{id}")]
    public async Task<IActionResult> Holiday(ulong id, CancellationToken cancellationToken) =>
        Ok(await _hrService.GetHolidayAsync(id, cancellationToken));

    [RequirePermission("holiday.create")]
    [HttpPost("holidays")]
    [HttpPost("holiday")]
    public async Task<IActionResult> CreateHoliday([FromBody] HolidayRequestDto request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await _hrService.CreateHolidayAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("holiday.edit")]
    [HttpPut("holidays/{id}")]
    [HttpPatch("holidays/{id}")]
    [HttpPut("holiday/{id}")]
    [HttpPatch("holiday/{id}")]
    public async Task<IActionResult> UpdateHoliday(ulong id, [FromBody] HolidayRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _hrService.UpdateHolidayAsync(id, request, CurrentUserId(), cancellationToken));

    [RequirePermission("holiday.delete")]
    [HttpDelete("holidays/{id}")]
    [HttpDelete("holiday/{id}")]
    public async Task<IActionResult> DeleteHoliday(ulong id, CancellationToken cancellationToken) =>
        Ok(await _hrService.DeleteHolidayAsync(id, CurrentUserId(), cancellationToken));

    [RequirePermission("holiday.export")]
    [HttpGet("holidays/export")]
    public async Task<IActionResult> ExportHolidays([FromQuery] string? search, [FromQuery(Name = "holiday_for")] string? holidayFor, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong[] divisionIds, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _hrService.ExportHolidaysAsync(new HolidayListFilterDto { FinancialYear = financialYear, Search = search, HolidayFor = holidayFor, BranchId = branchId, DivisionIds = divisionIds }, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("leave.view")]
    [HttpGet("leaves")]
    public async Task<IActionResult> Leaves([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? status, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _hrService.GetLeavesAsync(new LeaveListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, StartDate = startDate, EndDate = endDate, Status = status, Search = search }, cancellationToken));

    [RequirePermission("leave.create")]
    [HttpPost("leaves")]
    public async Task<IActionResult> CreateLeave([FromBody] LeaveRequestDto request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await _hrService.CreateLeaveAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("leave.delete")]
    [HttpDelete("leaves/{id}")]
    public async Task<IActionResult> DeleteLeave(ulong id, CancellationToken cancellationToken) =>
        Ok(await _hrService.DeleteLeaveAsync(id, cancellationToken));

    [RequirePermission("leave.approve")]
    [HttpPost("leaves-approved")]
    [HttpPost("leaves/{id}/approve")]
    public async Task<IActionResult> ApproveLeave([FromRoute] ulong? id, [FromBody] IdRequest? request, [FromServices] Api.Services.HrPushNotifications push, CancellationToken cancellationToken)
    {
        var leaveId = id ?? request?.Id ?? 0;
        var result = await _hrService.ApproveLeaveAsync(leaveId, CurrentUserId(), cancellationToken);
        push.LeaveApproved(leaveId);
        return Ok(result);
    }

    [RequirePermission("leave.reject")]
    [HttpPost("leaverejected")]
    [HttpPost("leaves/{id}/reject")]
    public async Task<IActionResult> RejectLeave([FromRoute] ulong? id, [FromBody] LeaveStatusBody request, CancellationToken cancellationToken) =>
        Ok(await _hrService.RejectLeaveAsync(id ?? request.LeaveId ?? 0, new LeaveStatusRequestDto { RemarkStatus = request.RemarkStatus }, cancellationToken));

    [RequirePermission("leave.comp_off")]
    [HttpPost("combo-off-leave")]
    public async Task<IActionResult> CompOff([FromBody] CompOffRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _hrService.CreateCompOffAsync(request, cancellationToken));

    [RequirePermission("leave.export")]
    [HttpGet("leaves-export")]
    [HttpGet("leaves/export")]
    public async Task<IActionResult> ExportLeaves([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? status, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _hrService.ExportLeavesAsync(new LeaveListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, StartDate = startDate, EndDate = endDate, Status = status, Search = search }, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("tour.view")]
    [HttpGet("tours")]
    public async Task<IActionResult> Tours([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "division_id")] ulong[] divisionIds, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _hrService.GetToursAsync(new TourListFilterDto { FinancialYear = financialYear, ExecutiveId = executiveId, DivisionIds = divisionIds, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Search = search }, CurrentUserId(), cancellationToken));

    [RequirePermission("tour.view")]
    [HttpGet("tours/{id}")]
    public async Task<IActionResult> Tour(ulong id, CancellationToken cancellationToken)
    {
        if (!await CanAccessTourAsync(id, cancellationToken)) return Forbid();
        return Ok(await _hrService.GetTourAsync(id, cancellationToken));
    }

    [RequirePermission("tour.create")]
    [HttpPost("tours")]
    public async Task<IActionResult> CreateTour([FromBody] TourRequestDto request, CancellationToken cancellationToken)
    {
        if (request.UserId.HasValue && !await CanAccessUserAsync(request.UserId.Value, cancellationToken)) return Forbid();
        return StatusCode(StatusCodes.Status201Created, await _hrService.CreateTourAsync(request, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("tour.edit")]
    [HttpPut("tours/{id}")]
    [HttpPatch("tours/{id}")]
    public async Task<IActionResult> UpdateTour(ulong id, [FromBody] TourRequestDto request, CancellationToken cancellationToken)
    {
        if (!await CanAccessTourAsync(id, cancellationToken)) return Forbid();
        if (request.UserId.HasValue && !await CanAccessUserAsync(request.UserId.Value, cancellationToken)) return Forbid();
        return Ok(await _hrService.UpdateTourAsync(id, request, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("tour.delete")]
    [HttpDelete("tours/{id}")]
    public async Task<IActionResult> DeleteTour(ulong id, CancellationToken cancellationToken)
    {
        if (!await CanAccessTourAsync(id, cancellationToken)) return Forbid();
        return Ok(await _hrService.DeleteTourAsync(id, cancellationToken));
    }

    [RequirePermission("tour.status")]
    [HttpPost("tours-changeStatus")]
    [HttpPost("tours/change-status")]
    public async Task<IActionResult> ChangeTourStatus([FromBody] TourStatusRequestDto request, CancellationToken cancellationToken)
    {
        foreach (var id in request.Id ?? [])
        {
            if (!await CanAccessTourAsync(id, cancellationToken)) return Forbid();
        }

        return Ok(await _hrService.ChangeTourStatusAsync(request, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("tour.export")]
    [HttpGet("tours-download")]
    [HttpGet("tours/export")]
    public async Task<IActionResult> ExportTours([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "division_id")] ulong[] divisionIds, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _hrService.ExportToursAsync(new TourListFilterDto { FinancialYear = financialYear, ExecutiveId = executiveId, DivisionIds = divisionIds, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Search = search }, CurrentUserId(), cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("tour.template")]
    [HttpGet("tours-template")]
    [HttpGet("tours/template")]
    public async Task<IActionResult> TourTemplate(CancellationToken cancellationToken)
    {
        var file = await _hrService.GetTourTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("tour.import")]
    [HttpPost("tours-upload")]
    [HttpPost("tours/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadTours(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        return Ok(await _hrService.UploadToursAsync(stream, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("attendance.view")]
    [HttpGet("attendances")]
    [HttpGet("attendancesInfo")]
    public async Task<IActionResult> Attendances([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong? divisionId, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? active, [FromQuery(Name = "employee_status")] string? employeeStatus, [FromQuery] string? status, [FromQuery] string? type, [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery(Name = "page_size")] int pageSize = 10, [FromQuery] int? financialYear = null, CancellationToken cancellationToken = default) =>
        Ok(await _hrService.GetAttendancesAsync(new AttendanceListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, BranchId = branchId, DivisionId = divisionId, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Active = active ?? employeeStatus, Status = status, Type = type, Search = search, Page = page, PageSize = pageSize }, cancellationToken));

    [RequirePermission("attendance.view")]
    [HttpGet("attendance-plan")]
    public async Task<IActionResult> AttendancePlan([FromQuery(Name = "user_id")] ulong? userId, [FromQuery] DateTime? date, CancellationToken cancellationToken)
    {
        if (userId.HasValue && !await CanAccessUserAsync(userId.Value, cancellationToken)) return Forbid();
        return Ok(await _hrService.GetAttendancePlanAsync(new AttendancePlanLookupDto { UserId = userId, Date = date }, cancellationToken));
    }

    [RequirePermission("attendance.delete")]
    [HttpDelete("attendances/{id}")]
    public async Task<IActionResult> DeleteAttendance(ulong id, CancellationToken cancellationToken) =>
        Ok(await _hrService.DeleteAttendanceAsync(id, cancellationToken));

    [RequirePermission("attendance.view")]
    [HttpPost("get-tour-and-beat-plan")]
    public async Task<IActionResult> AttendancePlanPost([FromBody] AttendancePlanLookupDto request, CancellationToken cancellationToken)
    {
        if (request.UserId.HasValue && !await CanAccessUserAsync(request.UserId.Value, cancellationToken)) return Forbid();
        return Ok(await _hrService.GetAttendancePlanAsync(request, cancellationToken));
    }

    [RequirePermission("attendance.punch_in")]
    [HttpPost("attendances")]
    [HttpPost("submitAttendances")]
    [HttpPost("attendances/punch-in")]
    public async Task<IActionResult> PunchIn([FromBody] AttendancePunchInRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _hrService.PunchInAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("attendance.punch_out")]
    [HttpPost("punchoutnow")]
    [HttpPost("attendances/punch-out")]
    public async Task<IActionResult> PunchOut([FromBody] AttendancePunchOutRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _hrService.PunchOutAsync(request, cancellationToken));

    [RequirePermission("attendance.punch_out")]
    [HttpPost("removePunchout")]
    public async Task<IActionResult> RemovePunchOut([FromBody] IdRequest request, CancellationToken cancellationToken) =>
        Ok(await _hrService.RemovePunchOutAsync(request.Id, cancellationToken));

    [RequirePermission("attendance.approve")]
    [HttpPost("approveAttendance")]
    [HttpPost("attendances/approve")]
    public async Task<IActionResult> ApproveAttendance([FromBody] IdsRequest request, [FromServices] Api.Services.HrPushNotifications push, CancellationToken cancellationToken)
    {
        var ids = request.Ids();
        var result = await _hrService.ApproveAttendanceAsync(ids, CurrentUserId(), cancellationToken);
        push.AttendanceApproved(ids);
        return Ok(result);
    }

    [RequirePermission("attendance.reject")]
    [HttpPost("rejectAttendance")]
    [HttpPost("attendances/reject")]
    public async Task<IActionResult> RejectAttendance([FromBody] AttendanceRejectRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _hrService.RejectAttendanceAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("attendance.export")]
    [HttpGet("attendance-download")]
    [HttpGet("attendances/export")]
    public async Task<IActionResult> ExportAttendances([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong? divisionId, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery] string? active, [FromQuery(Name = "employee_status")] string? employeeStatus, [FromQuery] string? status, [FromQuery] string? type, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _hrService.ExportAttendancesAsync(new AttendanceListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, BranchId = branchId, DivisionId = divisionId, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Active = active ?? employeeStatus, Status = status, Type = type, Search = search }, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("attendance_summary.view")]
    [HttpGet("attendance-summary")]
    public async Task<IActionResult> AttendanceSummary([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong? divisionId, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery(Name = "employee_status")] string? employeeStatus, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _hrService.GetAttendanceSummaryAsync(new AttendanceListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, BranchId = branchId, DivisionId = divisionId, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Active = employeeStatus }, cancellationToken));

    [RequirePermission("attendance_summary.export")]
    [HttpGet("attendancesummary-download")]
    [HttpGet("attendance-summary/export")]
    public async Task<IActionResult> ExportAttendanceSummary([FromQuery(Name = "executive_id")] ulong? executiveId, [FromQuery(Name = "branch_id")] ulong? branchId, [FromQuery(Name = "division_id")] ulong? divisionId, [FromQuery(Name = "designation_id")] ulong? designationId, [FromQuery(Name = "start_date")] DateTime? startDate, [FromQuery(Name = "end_date")] DateTime? endDate, [FromQuery(Name = "employee_status")] string? employeeStatus, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _hrService.ExportAttendanceSummaryAsync(new AttendanceListFilterDto { FinancialYear = financialYear, ActorUserId = CurrentUserId(), ExecutiveId = executiveId, BranchId = branchId, DivisionId = divisionId, DesignationId = designationId, StartDate = startDate, EndDate = endDate, Active = employeeStatus }, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    private ulong? CurrentUserId()
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return ulong.TryParse(subject, out var userId) ? userId : null;
    }

    private async Task<bool> CanAccessUserAsync(ulong userId, CancellationToken cancellationToken)
    {
        var visibleUserIds = await _hrRepository.GetVisibleUserIdsAsync(CurrentUserId(), cancellationToken);
        return visibleUserIds.Contains(userId);
    }

    private async Task<bool> CanAccessTourAsync(ulong tourId, CancellationToken cancellationToken)
    {
        var tour = await _hrRepository.GetTourEntityAsync(tourId, cancellationToken);
        return tour?.UserId is { } userId && await CanAccessUserAsync(userId, cancellationToken);
    }

    public sealed class IdRequest
    {
        public ulong Id { get; init; }
    }

    public sealed class IdsRequest
    {
        public ulong[]? Id { get; init; }
        public string? IdsCsv { get; init; }
        public ulong[] Ids() => Id?.Length > 0 ? Id : (IdsCsv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ulong.Parse).ToArray();
    }

    public sealed class LeaveStatusBody
    {
        public ulong? LeaveId { get; init; }
        public string? RemarkStatus { get; init; }
    }
}
