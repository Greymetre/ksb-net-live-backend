using Application.Common;
using Application.DTOs.Expenses;
using Application.DTOs.Users;
using Application.Interfaces.Repositories;
using Domain.Constants;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Domain.Services;

namespace Infrastructure.Repositories;

public sealed class UserRepository : IUserRepository
{
    private const string DistributorRoleName = "Distributor";
    private const int MaxRows = 50000;
    private readonly AppDbContext _dbContext;

    public UserRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyCollection<UserDto>> GetUsersAsync(UserListFiltersDto filters, CancellationToken cancellationToken)
    {
        var baseQuery = _dbContext.Users.AsNoTracking();
        if (!await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, filters.ActorUserId, cancellationToken))
        {
            var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, filters.ActorUserId, cancellationToken);
            baseQuery = ReportingVisibility.InternalUsersQuery(_dbContext, baseQuery)
                .Where(user => visibleUserIds.Contains(user.Id));
        }

        var query = ApplyUserFilters(baseQuery, new UserExportFiltersDto
        {
            ActorUserId = filters.ActorUserId,
            UserType = filters.UserType,
            Active = filters.Active,
            DivisionIds = filters.DivisionIds,
            BranchId = filters.BranchId,
            DepartmentId = filters.DepartmentId,
            DesignationId = filters.DesignationId,
            FinancialYear = filters.FinancialYear
        });

        if (!string.IsNullOrWhiteSpace(filters.Search))
        {
            var search = filters.Search.Trim();
            query = query.Where(x =>
                x.Name.Contains(search)
                || (x.Email != null && x.Email.Contains(search))
                || (x.Mobile != null && x.Mobile.Contains(search))
                || (x.EmployeeCodes != null && x.EmployeeCodes.Contains(search)));
        }

        var users = await ProjectUsersAsync(query
            .OrderByDescending(x => x.Id)
            .Take(MaxRows), cancellationToken);

        return users;
    }

    public async Task<UserDto?> GetUserDtoAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var query = _dbContext.Users.AsNoTracking().Where(x => x.Id == id);
        if (!await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, actorUserId, cancellationToken))
        {
            var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, actorUserId, cancellationToken);
            query = ReportingVisibility.InternalUsersQuery(_dbContext, query)
                .Where(user => visibleUserIds.Contains(user.Id));
        }

        var users = await ProjectUsersAsync(query, cancellationToken);
        return users.FirstOrDefault();
    }

    public async Task<IReadOnlyCollection<string>> GetCityNamesAsync(IReadOnlyCollection<ulong> cityIds, CancellationToken cancellationToken)
    {
        if (cityIds.Count == 0) return [];

        return await _dbContext.Cities.AsNoTracking()
            .Where(x => cityIds.Contains(x.Id))
            .OrderBy(x => x.CityName)
            .Select(x => x.CityName)
            .ToListAsync(cancellationToken);
    }

    public async Task<UserOptionsDto> GetUserOptionsAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, actorUserId, cancellationToken);
        var roles = await _dbContext.Roles.AsNoTracking()
            .Where(x => x.Name != "super-admin" && x.Name != DistributorRoleName)
            .OrderBy(x => x.Name)
            .Select(x => new OptionDto { Id = x.Id, Name = x.Name })
            .ToListAsync(cancellationToken);

        var branches = await _dbContext.Branches.AsNoTracking()
            .Where(x => x.Active == "Y")
            .OrderBy(x => x.BranchName)
            .Select(x => new OptionDto { Id = x.Id, Name = x.BranchName })
            .ToListAsync(cancellationToken);
        await _dbContext.AttachBranchZonesAsync(branches, cancellationToken);

        var designations = await _dbContext.Designations.AsNoTracking()
            .Where(x => x.Active == "Y")
            .OrderBy(x => x.DesignationName)
            .Select(x => new OptionDto { Id = x.Id, Name = x.DesignationName })
            .ToListAsync(cancellationToken);

        var divisions = (await _dbContext.Divisions.AsNoTracking()
            .Where(x => x.Active == "Y")
            .Select(x => new OptionDto { Id = x.Id, Name = x.DivisionName })
            .ToListAsync(cancellationToken)).ByZone(x => x.Name).ToList();

        var departments = await _dbContext.Departments.AsNoTracking()
            .Where(x => x.Active == "Y")
            .OrderBy(x => x.Name)
            .Select(x => new OptionDto { Id = x.Id, Name = x.Name })
            .ToListAsync(cancellationToken);

        var reportings = await InternalUsersQuery(_dbContext.Users.AsNoTracking())
            .Where(x => x.Active == "Y")
            .Where(x => visibleUserIds.Contains(x.Id))
            .OrderBy(x => x.Name)
            .Take(MaxRows)
            .Select(x => new OptionDto { Id = x.Id, Name = x.Name })
            .ToListAsync(cancellationToken);

        var cities = await _dbContext.Cities.AsNoTracking()
            .Where(x => x.Active == "Y" && x.DeletedAt == null)
            .OrderBy(x => x.CityName)
            .Take(MaxRows)
            .Select(x => new OptionDto { Id = x.Id, Name = x.CityName })
            .ToListAsync(cancellationToken);

        return new UserOptionsDto
        {
            Roles = roles,
            Branches = branches,
            Designations = designations,
            Divisions = divisions,
            Departments = departments,
            Reportings = reportings,
            Cities = cities,
            Payrolls = ExpenseTypeLookups.Payrolls.Select(x => new OptionDto { Id = x.Key, Name = x.Value }).ToArray()
        };
    }

    public async Task<IReadOnlyCollection<UserExcelRowDto>> ExportUsersAsync(UserExportFiltersDto filters, CancellationToken cancellationToken)
    {
        var baseQuery = _dbContext.Users.AsNoTracking();
        if (!await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, filters.ActorUserId, cancellationToken))
        {
            var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, filters.ActorUserId, cancellationToken);
            baseQuery = ReportingVisibility.InternalUsersQuery(_dbContext, baseQuery)
                .Where(user => visibleUserIds.Contains(user.Id));
        }

        var query = ApplyUserFilters(baseQuery, filters);

        var users = await (
            from user in query
            join details in _dbContext.UserDetails.AsNoTracking() on user.Id equals details.UserId into detailsJoin
            from details in detailsJoin.DefaultIfEmpty()
            join designation in _dbContext.Designations.AsNoTracking() on user.DesignationId equals designation.Id into designationJoin
            from designation in designationJoin.DefaultIfEmpty()
            join department in _dbContext.Departments.AsNoTracking() on user.DepartmentId equals department.Id into departmentJoin
            from department in departmentJoin.DefaultIfEmpty()
            join division in _dbContext.Divisions.AsNoTracking() on user.DivisionId equals division.Id into divisionJoin
            from division in divisionJoin.DefaultIfEmpty()
            join reporting in _dbContext.Users.AsNoTracking() on user.ReportingId equals reporting.Id into reportingJoin
            from reporting in reportingJoin.DefaultIfEmpty()
            orderby user.Id descending
            select new
            {
                user,
                details,
                DesignationName = designation == null ? null : designation.DesignationName,
                DepartmentName = department == null ? null : department.Name,
                DivisionName = division == null ? null : division.DivisionName,
                ReportingName = reporting == null ? null : reporting.Name
            })
            .ToListAsync(cancellationToken);

        var userIds = users.Select(x => x.user.Id).ToArray();
        var roles = await (
            from modelRole in _dbContext.ModelHasRoles.AsNoTracking()
            join role in _dbContext.Roles.AsNoTracking() on modelRole.RoleId equals role.Id
            where modelRole.ModelType == LaravelModelTypes.User && userIds.Contains(modelRole.ModelId)
            select new { modelRole.ModelId, role.Id, role.Name })
            .ToListAsync(cancellationToken);

        var branches = await _dbContext.Branches.AsNoTracking()
            .Select(x => new { x.Id, x.BranchName })
            .ToDictionaryAsync(x => x.Id.ToString(), x => x.BranchName, cancellationToken);

        // All reporting managers per user (reporting_ids), so the export's "Reporting To" and
        // "Reporting ID" columns carry every manager - and the id column round-trips through import.
        var managerIdsByUser = users.ToDictionary(
            x => x.user.Id,
            x => ReportingVisibility.ReportingManagerIds(x.user.ReportingIds, x.user.ReportingId));
        var managerIds = managerIdsByUser.Values.SelectMany(ids => ids).Distinct().ToArray();
        var managerNames = managerIds.Length == 0
            ? new Dictionary<ulong, string>()
            : await _dbContext.Users.AsNoTracking()
                .Where(x => managerIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name })
                .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        return users.Select(row =>
        {
            var userRoles = roles.Where(x => x.ModelId == row.user.Id).ToArray();
            var managerIdList = managerIdsByUser.TryGetValue(row.user.Id, out var mgrs) ? mgrs : [];
            return new UserExcelRowDto
            {
                Id = row.user.Id,
                EmployeeCodes = row.user.EmployeeCodes,
                Name = row.user.Name,
                DesignationName = row.DesignationName,
                RoleNames = string.Join(", ", userRoles.Select(x => x.Name)),
                BranchNames = ResolveBranchNames(row.user.BranchId, branches),
                Location = row.user.Location,
                DepartmentName = row.DepartmentName,
                DivisionName = row.DivisionName,
                ReportingName = row.ReportingName,
                ReportingNames = managerIdList.Count > 0
                    ? string.Join(", ", managerIdList
                        .Select(id => managerNames.TryGetValue(id, out var name) ? name : null)
                        .Where(name => !string.IsNullOrWhiteSpace(name)))
                    : row.ReportingName,
                Mobile = row.user.Mobile,
                Email = row.user.Email,
                // Anything other than an explicit "Y" is treated as inactive, which is
                // how the user list already reads the column.
                Status = string.Equals(row.user.Active, "Y", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive",
                DateOfJoining = row.details?.DateOfJoining ?? row.user.DateOfJoining,
                DateOfBirth = row.details?.DateOfBirth,
                DateOfConfirmation = row.details?.DateOfConfirmation,
                DateOfLeaving = row.details?.DateOfLeaving,
                Grade = row.user.Grade,
                DesignationCode = row.user.BloodGroup,
                EmployeeSuperCode = row.user.PersonalNumber,
                BaseLocationCoordinates = string.IsNullOrWhiteSpace(row.user.Latitude) || string.IsNullOrWhiteSpace(row.user.Longitude)
                    ? null
                    : $"{row.user.Latitude}, {row.user.Longitude}",
                ReportingId = row.user.ReportingId,
                ReportingIds = managerIdList.Count > 0 ? string.Join(",", managerIdList) : null,
                RoleIds = string.Join(", ", userRoles.Select(x => x.Id)),
                Payroll = row.user.Payroll,
                DesignationId = row.user.DesignationId,
                BranchId = row.user.BranchId,
                DivisionId = row.user.DivisionId,
                DepartmentId = row.user.DepartmentId,
                AttendanceSummaryReport = row.user.ShowAttandanceReport == "1" ? "Yes" : "No"
            };
        }).ToList();
    }

    public Task<User?> GetUserAsync(ulong id, CancellationToken cancellationToken) =>
        _dbContext.Users.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> UserEmailExistsAsync(string email, ulong? exceptUserId, CancellationToken cancellationToken) =>
        _dbContext.Users.AsNoTracking().AnyAsync(x =>
            x.Email == email
            && (!exceptUserId.HasValue || x.Id != exceptUserId.Value),
            cancellationToken);

    public Task<bool> UserMobileExistsAsync(string mobile, ulong? exceptUserId, CancellationToken cancellationToken) =>
        _dbContext.Users.AsNoTracking().AnyAsync(x =>
            x.Mobile == mobile
            && (!exceptUserId.HasValue || x.Id != exceptUserId.Value),
            cancellationToken);

    public Task<UserDetails?> GetUserDetailsAsync(ulong userId, CancellationToken cancellationToken) =>
        _dbContext.UserDetails.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public Task<Role?> GetRoleByNameAsync(string roleName, CancellationToken cancellationToken) =>
        _dbContext.Roles.FirstOrDefaultAsync(x => x.Name == roleName, cancellationToken);

    public async Task AddUserAsync(User user, CancellationToken cancellationToken) =>
        await _dbContext.Users.AddAsync(user, cancellationToken);

    public async Task AddUserDetailsAsync(UserDetails userDetails, CancellationToken cancellationToken) =>
        await _dbContext.UserDetails.AddAsync(userDetails, cancellationToken);

    public async Task AddUserEducationAsync(UserEducation userEducation, CancellationToken cancellationToken) =>
        await _dbContext.UserEducation.AddAsync(userEducation, cancellationToken);

    public async Task SyncUserRolesAsync(ulong userId, IEnumerable<ulong> roleIds, CancellationToken cancellationToken)
    {
        var currentRoles = _dbContext.ModelHasRoles.Where(x => x.ModelId == userId && x.ModelType == LaravelModelTypes.User);
        _dbContext.ModelHasRoles.RemoveRange(currentRoles);

        await _dbContext.ModelHasRoles.AddRangeAsync(roleIds.Distinct().Select(roleId => new ModelHasRole
        {
            RoleId = roleId,
            ModelId = userId,
            ModelType = LaravelModelTypes.User
        }), cancellationToken);
    }

    public async Task SyncUserCityAssignmentsAsync(ulong userId, IEnumerable<ulong> cityIds, ulong? reportingId, CancellationToken cancellationToken)
    {
        var currentAssignments = _dbContext.UserCityAssigns.Where(x => x.UserId == userId);
        _dbContext.UserCityAssigns.RemoveRange(currentAssignments);

        await _dbContext.UserCityAssigns.AddRangeAsync(cityIds
            .Where(cityId => cityId > 0)
            .Distinct()
            .Select(cityId => new UserCityAssign
            {
                UserId = userId,
                ReportingId = reportingId,
                CityId = cityId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }), cancellationToken);
    }

    public async Task<bool> DeleteUserAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (user is null) return false;

        user.IsDeleted = true;
        user.DeletedAt = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        // Signed out everywhere at once: a session opened before the delete stayed valid
        // until it expired. Only this user's CRM and field app tokens - customer tokens
        // share the table and can share an id.
        await _dbContext.OAuthAccessTokens
            .Where(x => x.UserId == id && !x.Revoked && x.Name != null && x.Name.StartsWith("users-"))
            .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.Revoked, true), cancellationToken);
        return true;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        _dbContext.SaveChangesAsync(cancellationToken);

    private IQueryable<User> ApplyUserFilters(IQueryable<User> query, UserExportFiltersDto filters)
    {
        query = query.WhereFinancialYear(filters.FinancialYear, x => x.CreatedAt);
        if (!string.IsNullOrWhiteSpace(filters.Active))
        {
            query = query.Where(x => x.Active == filters.Active.Trim());
        }

        if (filters.DivisionIds is { Length: > 0 })
        {
            query = query.Where(x => x.DivisionId.HasValue && filters.DivisionIds.Contains(x.DivisionId.Value));
        }

        if (!string.IsNullOrWhiteSpace(filters.BranchId))
        {
            var branchId = filters.BranchId.Trim();
            query = query.Where(x => x.BranchId != null && (x.BranchId == branchId || x.BranchId.StartsWith(branchId + ",") || x.BranchId.EndsWith("," + branchId) || x.BranchId.Contains("," + branchId + ",")));
        }

        if (filters.DepartmentId.HasValue)
        {
            query = query.Where(x => x.DepartmentId == filters.DepartmentId);
        }

        if (filters.DesignationId.HasValue)
        {
            query = query.Where(x => x.DesignationId == filters.DesignationId);
        }

        return string.Equals(filters.UserType, "customer", StringComparison.OrdinalIgnoreCase)
            ? query.Where(user => _dbContext.ModelHasRoles
                .Join(_dbContext.Roles, modelRole => modelRole.RoleId, role => role.Id, (modelRole, role) => new { modelRole, role })
                .Any(x => x.modelRole.ModelId == user.Id && x.modelRole.ModelType == LaravelModelTypes.User && x.role.Name == DistributorRoleName))
            : query.Where(user => !_dbContext.ModelHasRoles
                .Join(_dbContext.Roles, modelRole => modelRole.RoleId, role => role.Id, (modelRole, role) => new { modelRole, role })
                .Any(x => x.modelRole.ModelId == user.Id && x.modelRole.ModelType == LaravelModelTypes.User && x.role.Name == DistributorRoleName));
    }

    private IQueryable<User> InternalUsersQuery(IQueryable<User> query) =>
        query.Where(user =>
            !user.CustomerId.HasValue
            && !_dbContext.ModelHasRoles
                .Join(_dbContext.Roles, modelRole => modelRole.RoleId, role => role.Id, (modelRole, role) => new { modelRole, role })
                .Any(x => x.modelRole.ModelId == user.Id && x.modelRole.ModelType == LaravelModelTypes.User && x.role.Name == DistributorRoleName));

    private async Task<IReadOnlyCollection<UserDto>> ProjectUsersAsync(IQueryable<User> query, CancellationToken cancellationToken)
    {
        var users = await (
            from user in query
            join details in _dbContext.UserDetails.AsNoTracking() on user.Id equals details.UserId into detailsJoin
            from details in detailsJoin.DefaultIfEmpty()
            join designation in _dbContext.Designations.AsNoTracking() on user.DesignationId equals designation.Id into designationJoin
            from designation in designationJoin.DefaultIfEmpty()
            join department in _dbContext.Departments.AsNoTracking() on user.DepartmentId equals department.Id into departmentJoin
            from department in departmentJoin.DefaultIfEmpty()
            join division in _dbContext.Divisions.AsNoTracking() on user.DivisionId equals division.Id into divisionJoin
            from division in divisionJoin.DefaultIfEmpty()
            join reporting in _dbContext.Users.AsNoTracking() on user.ReportingId equals reporting.Id into reportingJoin
            from reporting in reportingJoin.DefaultIfEmpty()
            select new
            {
                user,
                details,
                DesignationName = designation == null ? null : designation.DesignationName,
                DepartmentName = department == null ? null : department.Name,
                DivisionName = division == null ? null : division.DivisionName,
                ReportingName = reporting == null ? null : reporting.Name
            })
            .ToListAsync(cancellationToken);

        var userIds = users.Select(x => x.user.Id).ToArray();
        var cityAssignments = await _dbContext.UserCityAssigns.AsNoTracking()
            .Where(x => userIds.Contains(x.UserId) && x.CityId.HasValue)
            .Select(x => new { x.UserId, CityId = x.CityId!.Value })
            .ToListAsync(cancellationToken);
        var roles = await (
            from modelRole in _dbContext.ModelHasRoles.AsNoTracking()
            join role in _dbContext.Roles.AsNoTracking() on modelRole.RoleId equals role.Id
            where modelRole.ModelType == LaravelModelTypes.User && userIds.Contains(modelRole.ModelId)
            select new { modelRole.ModelId, role.Id, role.Name })
            .ToListAsync(cancellationToken);

        var branches = await _dbContext.Branches.AsNoTracking()
            .Select(x => new { x.Id, x.BranchName })
            .ToDictionaryAsync(x => x.Id.ToString(), x => x.BranchName, cancellationToken);

        // A user can report to more than one manager (reporting_ids). Resolve every manager id
        // that appears across the loaded users to a name so the edit form can prefill the
        // multi-select and the list can show all managers, not just the primary one.
        var managerIdsByUser = users.ToDictionary(
            x => x.user.Id,
            x => ReportingVisibility.ReportingManagerIds(x.user.ReportingIds, x.user.ReportingId));
        var managerIds = managerIdsByUser.Values.SelectMany(ids => ids).Distinct().ToArray();
        var managerNames = managerIds.Length == 0
            ? new Dictionary<ulong, string>()
            : await _dbContext.Users.AsNoTracking()
                .Where(x => managerIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name })
                .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        return users.Select(row => new UserDto
        {
            Id = row.user.Id,
            Active = row.user.Active,
            Name = row.user.Name,
            FirstName = row.user.FirstName,
            LastName = row.user.LastName,
            EmployeeCodes = row.user.EmployeeCodes,
            Mobile = row.user.Mobile,
            Email = row.user.Email,
            ProfileImage = row.user.ProfileImage,
            BranchId = row.user.BranchId,
            BranchNames = ResolveBranchNames(row.user.BranchId, branches),
            DesignationId = row.user.DesignationId,
            DesignationName = row.DesignationName,
            DivisionId = row.user.DivisionId,
            DivisionName = row.DivisionName,
            DepartmentId = row.user.DepartmentId,
            DepartmentName = row.DepartmentName,
            ReportingId = row.user.ReportingId,
            ReportingName = row.ReportingName,
            ReportingManagerIds = managerIdsByUser.TryGetValue(row.user.Id, out var mgrIds) ? mgrIds : [],
            ReportingNames = managerIdsByUser.TryGetValue(row.user.Id, out var ids) && ids.Count > 0
                ? string.Join(", ", ids.Select(id => managerNames.TryGetValue(id, out var name) ? name : null)
                    .Where(name => !string.IsNullOrWhiteSpace(name)))
                : row.ReportingName,
            Location = row.user.Location,
            Latitude = row.user.Latitude,
            Longitude = row.user.Longitude,
            Payroll = row.user.Payroll,
            WarehouseId = row.user.WarehouseId,
            SalesType = row.user.SalesType,
            ShowAttandanceReport = row.user.ShowAttandanceReport,
            DateOfJoining = row.details?.DateOfJoining ?? row.user.DateOfJoining,
            PasswordString = row.user.PasswordString,
            CreatedAt = row.user.CreatedAt,
            UpdatedAt = row.user.UpdatedAt,
            CityIds = cityAssignments
                .Where(x => x.UserId == row.user.Id)
                .Select(x => x.CityId)
                .Distinct()
                .ToArray(),
            Roles = roles
                .Where(x => x.ModelId == row.user.Id)
                .Select(x => new UserRoleDto { Id = x.Id, Name = x.Name })
                .ToArray()
        }).ToList();
    }

    private static string ResolveBranchNames(string? branchIds, IReadOnlyDictionary<string, string> branches)
    {
        if (string.IsNullOrWhiteSpace(branchIds)) return "-";
        var names = branchIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(id => branches.TryGetValue(id, out var name) ? name : null)
            .Where(name => !string.IsNullOrWhiteSpace(name));
        return string.Join(", ", names);
    }
}
