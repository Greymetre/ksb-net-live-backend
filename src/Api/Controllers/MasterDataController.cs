using Api.Filters;
using Application.Common;
using Application.DTOs.MasterData;
using Application.Interfaces.Services;
using Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Api.Controllers;

[ApiController]
[Route("api")]
public sealed class MasterDataController : ControllerBase
{
    private readonly IMasterDataService _masterDataService;
    private readonly AppDbContext _dbContext;

    public MasterDataController(IMasterDataService masterDataService, AppDbContext dbContext)
    {
        _masterDataService = masterDataService;
        _dbContext = dbContext;
    }

    [HttpGet("getcountry")]
    public async Task<IActionResult> GetCountry([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCountriesAsync(search, null, null, cancellationToken);
        return Ok(response);
    }

    [HttpGet("getstate")]
    public async Task<IActionResult> GetState([FromQuery(Name = "country_id")] ulong? countryId, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetStatesAsync(countryId, search, null, null, cancellationToken);
        return Ok(response);
    }

    [HttpGet("getdistrict")]
    public async Task<IActionResult> GetDistrict([FromQuery(Name = "state_id")] ulong? stateId, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDistrictsAsync(stateId, search, null, null, cancellationToken);
        return Ok(response);
    }

    [HttpGet("getcity")]
    public async Task<IActionResult> GetCity([FromQuery(Name = "state_id")] ulong? stateId, [FromQuery(Name = "district_id")] ulong? districtId, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCitiesAsync(stateId, districtId, search, null, null, cancellationToken);
        return Ok(response);
    }

    [HttpGet("getpincode")]
    public async Task<IActionResult> GetPincode([FromQuery(Name = "city_id")] ulong? cityId, [FromQuery] string? pincode, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetPincodesAsync(cityId, pincode, 1, 200, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.view")]
    [HttpGet("countries")]
    public async Task<IActionResult> GetCountries([FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCountriesAsync(search, page, pageSize, cancellationToken, includeInactive: true, financialYear: financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.view")]
    [HttpGet("states")]
    public async Task<IActionResult> GetStates([FromQuery(Name = "country_id")] ulong? countryId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetStatesAsync(countryId, search, page, pageSize, cancellationToken, includeInactive: true, financialYear: financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.view")]
    [HttpGet("districts")]
    public async Task<IActionResult> GetDistricts([FromQuery(Name = "state_id")] ulong? stateId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDistrictsAsync(stateId, search, page, pageSize, cancellationToken, includeInactive: true, financialYear: financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.view")]
    [HttpGet("cities")]
    public async Task<IActionResult> GetCities([FromQuery(Name = "state_id")] ulong? stateId, [FromQuery(Name = "district_id")] ulong? districtId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCitiesAsync(stateId, districtId, search, page, pageSize, cancellationToken, includeInactive: true, financialYear: financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.view")]
    [HttpGet("pincodes")]
    public async Task<IActionResult> GetPincodes(
        [FromQuery(Name = "city_id")] ulong? cityId,
        [FromQuery] string? pincode,
        [FromQuery] string? search,
        [FromQuery] int? financialYear,
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var response = await _masterDataService.GetPincodesAsync(cityId, pincode ?? search, page, pageSize, cancellationToken, includeInactive: true, financialYear: financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.export")]
    [HttpGet("country-download")]
    [HttpGet("countries/export")]
    public async Task<IActionResult> ExportCountries([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportCountriesAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("country.template")]
    [HttpGet("country-template")]
    [HttpGet("countries/template")]
    public async Task<IActionResult> CountryTemplate(CancellationToken cancellationToken)
    {
        var file = await _masterDataService.GetCountryTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("country.import")]
    [HttpPost("country-upload")]
    [HttpPost("countries/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadCountries(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        var response = await _masterDataService.UploadCountriesAsync(stream, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.export")]
    [HttpGet("state-download")]
    [HttpGet("states/export")]
    public async Task<IActionResult> ExportStates([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportStatesAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("state.template")]
    [HttpGet("state-template")]
    [HttpGet("states/template")]
    public async Task<IActionResult> StateTemplate(CancellationToken cancellationToken)
    {
        var file = await _masterDataService.GetStateTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("state.import")]
    [HttpPost("state-upload")]
    [HttpPost("states/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadStates(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        var response = await _masterDataService.UploadStatesAsync(stream, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.export")]
    [HttpGet("district-download")]
    [HttpGet("districts/export")]
    public async Task<IActionResult> ExportDistricts([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportDistrictsAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("district.template")]
    [HttpGet("district-template")]
    [HttpGet("districts/template")]
    public async Task<IActionResult> DistrictTemplate(CancellationToken cancellationToken)
    {
        var file = await _masterDataService.GetDistrictTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("district.import")]
    [HttpPost("district-upload")]
    [HttpPost("districts/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadDistricts(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        var response = await _masterDataService.UploadDistrictsAsync(stream, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.export")]
    [HttpGet("city-download")]
    [HttpGet("cities/export")]
    public async Task<IActionResult> ExportCities([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportCitiesAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("city.template")]
    [HttpGet("city-template")]
    [HttpGet("cities/template")]
    public async Task<IActionResult> CityTemplate(CancellationToken cancellationToken)
    {
        var file = await _masterDataService.GetCityTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("city.import")]
    [HttpPost("city-upload")]
    [HttpPost("cities/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadCities(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        var response = await _masterDataService.UploadCitiesAsync(stream, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.export")]
    [HttpGet("pincode-download")]
    [HttpGet("pincodes/export")]
    public async Task<IActionResult> ExportPincodes([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportPincodesAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("pincode.template")]
    [HttpGet("pincode-template")]
    [HttpGet("pincodes/template")]
    public async Task<IActionResult> PincodeTemplate(CancellationToken cancellationToken)
    {
        var file = await _masterDataService.GetPincodeTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("pincode.import")]
    [HttpPost("pincode-upload")]
    [HttpPost("pincodes/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadPincodes(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        var response = await _masterDataService.UploadPincodesAsync(stream, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.view")]
    [HttpGet("country/{id}")]
    [HttpGet("countries/{id}")]
    public async Task<IActionResult> GetCountryById(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCountryAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.create")]
    [HttpPost("country")]
    [HttpPost("countries")]
    public async Task<IActionResult> CreateCountry([FromBody] CountryRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateCountryAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("country.edit")]
    [HttpPut("country/{id}")]
    [HttpPut("countries/{id}")]
    [HttpPatch("country/{id}")]
    [HttpPatch("countries/{id}")]
    public async Task<IActionResult> UpdateCountry(ulong id, [FromBody] CountryRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateCountryAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.active")]
    [HttpPatch("country/{id}/status")]
    [HttpPatch("countries/{id}/status")]
    public async Task<IActionResult> SetCountryActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetCountryActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("country.delete")]
    [HttpDelete("country/{id}")]
    [HttpDelete("countries/{id}")]
    public async Task<IActionResult> DeleteCountry(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteCountryAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.view")]
    [HttpGet("state/{id}")]
    [HttpGet("states/{id}")]
    public async Task<IActionResult> GetStateById(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetStateAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.create")]
    [HttpPost("state")]
    [HttpPost("states")]
    public async Task<IActionResult> CreateState([FromBody] StateRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateStateAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("state.edit")]
    [HttpPut("state/{id}")]
    [HttpPut("states/{id}")]
    [HttpPatch("state/{id}")]
    [HttpPatch("states/{id}")]
    public async Task<IActionResult> UpdateState(ulong id, [FromBody] StateRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateStateAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.active")]
    [HttpPatch("state/{id}/status")]
    [HttpPatch("states/{id}/status")]
    public async Task<IActionResult> SetStateActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetStateActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("state.delete")]
    [HttpDelete("state/{id}")]
    [HttpDelete("states/{id}")]
    public async Task<IActionResult> DeleteState(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteStateAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.view")]
    [HttpGet("district/{id}")]
    [HttpGet("districts/{id}")]
    public async Task<IActionResult> GetDistrictById(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDistrictAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.create")]
    [HttpPost("district")]
    [HttpPost("districts")]
    public async Task<IActionResult> CreateDistrict([FromBody] DistrictRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateDistrictAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("district.edit")]
    [HttpPut("district/{id}")]
    [HttpPut("districts/{id}")]
    [HttpPatch("district/{id}")]
    [HttpPatch("districts/{id}")]
    public async Task<IActionResult> UpdateDistrict(ulong id, [FromBody] DistrictRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateDistrictAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.active")]
    [HttpPatch("district/{id}/status")]
    [HttpPatch("districts/{id}/status")]
    public async Task<IActionResult> SetDistrictActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetDistrictActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("district.delete")]
    [HttpDelete("district/{id}")]
    [HttpDelete("districts/{id}")]
    public async Task<IActionResult> DeleteDistrict(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteDistrictAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.view")]
    [HttpGet("city/{id}")]
    [HttpGet("cities/{id}")]
    public async Task<IActionResult> GetCityById(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetCityAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.create")]
    [HttpPost("city")]
    [HttpPost("cities")]
    public async Task<IActionResult> CreateCity([FromBody] CityRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateCityAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("city.edit")]
    [HttpPut("city/{id}")]
    [HttpPut("cities/{id}")]
    [HttpPatch("city/{id}")]
    [HttpPatch("cities/{id}")]
    public async Task<IActionResult> UpdateCity(ulong id, [FromBody] CityRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateCityAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.active")]
    [HttpPatch("city/{id}/status")]
    [HttpPatch("cities/{id}/status")]
    public async Task<IActionResult> SetCityActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetCityActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("city.delete")]
    [HttpDelete("city/{id}")]
    [HttpDelete("cities/{id}")]
    public async Task<IActionResult> DeleteCity(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteCityAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.view")]
    [HttpGet("pincode/{id}")]
    [HttpGet("pincodes/{id}")]
    public async Task<IActionResult> GetPincodeById(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetPincodeAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.create")]
    [HttpPost("pincode")]
    [HttpPost("pincodes")]
    public async Task<IActionResult> CreatePincode([FromBody] PincodeRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreatePincodeAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("pincode.edit")]
    [HttpPut("pincode/{id}")]
    [HttpPut("pincodes/{id}")]
    [HttpPatch("pincode/{id}")]
    [HttpPatch("pincodes/{id}")]
    public async Task<IActionResult> UpdatePincode(ulong id, [FromBody] PincodeRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdatePincodeAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.active")]
    [HttpPatch("pincode/{id}/status")]
    [HttpPatch("pincodes/{id}/status")]
    public async Task<IActionResult> SetPincodeActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetPincodeActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("pincode.delete")]
    [HttpDelete("pincode/{id}")]
    [HttpDelete("pincodes/{id}")]
    public async Task<IActionResult> DeletePincode(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeletePincodeAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    // Dropdown feed: branch names fill filters all over the app, so the option route
    // needs no branch-master permission. The listing route below stays gated.
    [Authorize]
    [HttpGet("getbranches")]
    public async Task<IActionResult> BranchOptions([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetBranchesAsync(search, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("branch.view")]
    [HttpGet("branches")]
    public async Task<IActionResult> GetBranches([FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetBranchesAsync(search, cancellationToken, financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("branch.export")]
    [HttpGet("branch_report/download")]
    [HttpGet("branches/export")]
    public async Task<IActionResult> ExportBranches([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportBranchesAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("branch.view")]
    [HttpGet("branches/{id}")]
    public async Task<IActionResult> GetBranch(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetBranchAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("branch.create")]
    [HttpPost("branches")]
    public async Task<IActionResult> CreateBranch([FromBody] BranchRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateBranchAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("branch.edit")]
    [HttpPut("branches/{id}")]
    [HttpPatch("branches/{id}")]
    public async Task<IActionResult> UpdateBranch(ulong id, [FromBody] BranchRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateBranchAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("branch.active")]
    [HttpPatch("branches/{id}/status")]
    public async Task<IActionResult> SetBranchActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetBranchActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("branch.delete")]
    [HttpDelete("branches/{id}")]
    public async Task<IActionResult> DeleteBranch(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteBranchAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    // Dropdown feed: zone names fill filters all over the app, so the option route
    // needs no division-master permission. The listing routes below stay gated.
    [Authorize]
    [HttpGet("getdivisions")]
    public async Task<IActionResult> DivisionOptions([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDivisionsAsync(search, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("zone.view")]
    [HttpGet("division")]
    [HttpGet("divisions")]
    public async Task<IActionResult> GetDivisions([FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDivisionsAsync(search, cancellationToken, financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("zone.export")]
    [HttpGet("division_report/download")]
    [HttpGet("divisions/export")]
    public async Task<IActionResult> ExportDivisions([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportDivisionsAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("zone.view")]
    [HttpGet("division/{id}")]
    [HttpGet("divisions/{id}")]
    public async Task<IActionResult> GetDivision(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDivisionAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("zone.create")]
    [HttpPost("division")]
    [HttpPost("divisions")]
    public async Task<IActionResult> CreateDivision([FromBody] DivisionRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateDivisionAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("zone.edit")]
    [HttpPut("division/{id}")]
    [HttpPut("divisions/{id}")]
    [HttpPatch("division/{id}")]
    [HttpPatch("divisions/{id}")]
    public async Task<IActionResult> UpdateDivision(ulong id, [FromBody] DivisionRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateDivisionAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("zone.active")]
    [HttpPatch("division/{id}/status")]
    [HttpPatch("divisions/{id}/status")]
    public async Task<IActionResult> SetDivisionActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetDivisionActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("zone.delete")]
    [HttpDelete("division/{id}")]
    [HttpDelete("divisions/{id}")]
    public async Task<IActionResult> DeleteDivision(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteDivisionAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    // Dropdown feed - see BranchOptions above. The listing route below stays gated.
    [Authorize]
    [HttpGet("getdesignations")]
    public async Task<IActionResult> DesignationOptions([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDesignationsAsync(search, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("designation.view")]
    [HttpGet("designation")]
    [HttpGet("designations")]
    public async Task<IActionResult> GetDesignations([FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var query = _dbContext.Designations.AsNoTracking().Where(x => x.DeletedAt == null && x.Active == "Y")
            .WhereFinancialYear(financialYear, x => x.CreatedAt);
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(x => x.DesignationName.Contains(search.Trim()));
        }

        var data = await query
            .OrderBy(x => x.DesignationName)
            .Select(x => new { id = x.Id, designation_name = x.DesignationName })
            .ToListAsync(cancellationToken);
        return Ok(new { status = true, message = "Designations retrieved successfully", data });
    }

    [Authorize]
    [RequirePermission("designation.export")]
    [HttpGet("designations/export")]
    public async Task<IActionResult> ExportDesignations([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportDesignationsAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("designation.view")]
    [HttpGet("designation/{id}")]
    [HttpGet("designations/{id}")]
    public async Task<IActionResult> GetDesignation(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDesignationAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("designation.create")]
    [HttpPost("designation")]
    [HttpPost("designations")]
    public async Task<IActionResult> CreateDesignation([FromBody] DesignationRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateDesignationAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("designation.edit")]
    [HttpPut("designation/{id}")]
    [HttpPut("designations/{id}")]
    [HttpPatch("designation/{id}")]
    [HttpPatch("designations/{id}")]
    public async Task<IActionResult> UpdateDesignation(ulong id, [FromBody] DesignationRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateDesignationAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("designation.active")]
    [HttpPatch("designation/{id}/status")]
    [HttpPatch("designations/{id}/status")]
    public async Task<IActionResult> SetDesignationActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetDesignationActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("designation.delete")]
    [HttpDelete("designation/{id}")]
    [HttpDelete("designations/{id}")]
    public async Task<IActionResult> DeleteDesignation(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteDesignationAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    // Dropdown feed - see BranchOptions above. The listing route below stays gated.
    [Authorize]
    [HttpGet("getdepartments")]
    public async Task<IActionResult> DepartmentOptions([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDepartmentsAsync(search, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("department.view")]
    [HttpGet("departments")]
    public async Task<IActionResult> GetDepartments([FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDepartmentsAsync(search, cancellationToken, financialYear);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("department.export")]
    [HttpGet("department_report/download")]
    [HttpGet("departments/export")]
    public async Task<IActionResult> ExportDepartments([FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _masterDataService.ExportDepartmentsAsync(cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [Authorize]
    [RequirePermission("department.view")]
    [HttpGet("departments/{id}")]
    public async Task<IActionResult> GetDepartment(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetDepartmentAsync(id, cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("department.create")]
    [HttpPost("departments")]
    public async Task<IActionResult> CreateDepartment([FromBody] DepartmentRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.CreateDepartmentAsync(request, CurrentUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [Authorize]
    [RequirePermission("department.edit")]
    [HttpPut("departments/{id}")]
    [HttpPatch("departments/{id}")]
    public async Task<IActionResult> UpdateDepartment(ulong id, [FromBody] DepartmentRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.UpdateDepartmentAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("department.active")]
    [HttpPatch("departments/{id}/status")]
    public async Task<IActionResult> SetDepartmentActive(ulong id, [FromBody] ActiveStatusRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.SetDepartmentActiveAsync(id, request, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [Authorize]
    [RequirePermission("department.delete")]
    [HttpDelete("departments/{id}")]
    public async Task<IActionResult> DeleteDepartment(ulong id, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.DeleteDepartmentAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [HttpGet("getlocationdetails")]
    public async Task<IActionResult> GetLocationDetails([FromQuery] string? pincode, [FromQuery(Name = "state_id")] ulong? stateId, [FromQuery(Name = "city_id")] ulong? cityId, [FromQuery] string? city, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetLocationDetailsAsync(pincode, stateId, cityId, city, cancellationToken);
        return Ok(response);
    }

    [HttpPost("getlocationdetails")]
    public async Task<IActionResult> GetLocationDetails([FromBody] LocationDetailsRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _masterDataService.GetLocationDetailsAsync(request.Pincode, request.StateId, request.CityId, request.City, cancellationToken);
        return Ok(response);
    }

    private ulong? CurrentUserId()
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return ulong.TryParse(subject, out var userId) ? userId : null;
    }
}
