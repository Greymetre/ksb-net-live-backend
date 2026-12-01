using Application.Common;
using Application.DTOs.Expenses;
using Application.DTOs.Users;
using Application.Interfaces.Repositories;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public sealed class ExpenseRepository : IExpenseRepository
{
    private readonly AppDbContext _dbContext;

    public ExpenseRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyCollection<ExpenseDto>> GetExpensesAsync(ExpenseFilterDto filter, CancellationToken cancellationToken)
    {
        var query = ApplyFilters(_dbContext.Expenses.AsNoTracking(), filter);

        // Same reporting visibility the rest of the app uses: an admin scope sees
        // everything, a branch manager their branch, everyone else their own
        // reporting tree.
        var visibleUserIds = await VisibleUserIdsAsync(filter.ActorUserId, cancellationToken);
        if (visibleUserIds is not null)
        {
            query = query.Where(x => x.UserId.HasValue && visibleUserIds.Contains(x.UserId.Value));
        }

        // A claim raised by someone since switched off stays on the screen; the row says so in
        // its Employee Status column, and the Employee Status filter narrows to one side.
        if (Domain.Services.EmployeeStatus.Read(filter.EmployeeStatus) is { } employeeStatus)
        {
            var userIds = _dbContext.Users.AsNoTracking()
                .Where(user => employeeStatus == Domain.Services.EmployeeStatus.Inactive ? user.Active == "N" : user.Active != "N")
                .Select(user => user.Id);
            query = query.Where(x => x.UserId.HasValue && userIds.Contains(x.UserId.Value));
        }

        var rows = await (
            from expense in query
            join typeRow in _dbContext.ExpenseTypes.AsNoTracking() on expense.ExpensesType equals typeRow.Id into types
            from type in types.DefaultIfEmpty()
            join userRow in _dbContext.Users.AsNoTracking() on expense.UserId equals userRow.Id into users
            from user in users.DefaultIfEmpty()
            join designationRow in _dbContext.Designations.AsNoTracking() on user.DesignationId equals designationRow.Id into designations
            from designation in designations.DefaultIfEmpty()
            join branchRow in _dbContext.Branches.AsNoTracking() on user.PrimaryBranchId equals branchRow.Id into branches
            from branch in branches.DefaultIfEmpty()
            join divisionRow in _dbContext.Divisions.AsNoTracking() on user.DivisionId equals divisionRow.Id into divisions
            from division in divisions.DefaultIfEmpty()
            join approverRow in _dbContext.Users.AsNoTracking() on expense.ApproveRejectBy equals approverRow.Id into approvers
            from approver in approvers.DefaultIfEmpty()
            orderby expense.Id descending
            select new ExpenseDto
            {
                Id = expense.Id,
                ExpensesType = expense.ExpensesType,
                ExpenseTypeName = type.Name,
                UserId = expense.UserId,
                UserName = user.Name,
                EmployeeStatus = user.Active,
                EmployeeCode = user.EmployeeCodes,
                DesignationName = designation.DesignationName,
                BranchId = user.PrimaryBranchId,
                BranchName = branch.BranchName,
                DivisionId = user.DivisionId,
                DivisionName = division.DivisionName,
                Payroll = user.Payroll,
                Date = expense.Date ?? string.Empty,
                ClaimAmount = expense.ClaimAmount ?? 0,
                ApproveAmount = expense.ApproveAmount,
                StartKm = expense.StartKm,
                StopKm = expense.StopKm,
                TotalKm = expense.TotalKm,
                Note = expense.Note,
                CheckerStatus = expense.CheckerStatus,
                Reason = expense.Reason,
                ApproveRejectBy = expense.ApproveRejectBy,
                ApproveRejectByName = approver.Name,
                CreatedAt = expense.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var expenseIds = rows.Select(x => x.Id).ToArray();
        var media = await _dbContext.Media.AsNoTracking()
            .Where(x => x.ModelType == "App\\Models\\Expenses" && expenseIds.Contains(x.ModelId) && x.CollectionName == "expense_file")
            .OrderBy(x => x.OrderColumn)
            .Select(x => new { x.Id, x.ModelId, x.FileName, x.MimeType, x.Size })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            row.CheckerStatusName = ExpenseStatusLookups.StatusName(row.CheckerStatus);
            row.Attachments = media
                .Where(x => x.ModelId == row.Id)
                .Select(x => new ExpenseAttachmentDto
                {
                    Id = x.Id,
                    FileName = x.FileName,
                    MimeType = x.MimeType,
                    Size = x.Size,
                    Url = $"/uploads/expenses/{x.FileName}"
                })
                .ToArray();
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x =>
                x.Id.ToString().Contains(term)
                || (x.Date ?? string.Empty).ToLowerInvariant().Contains(term)
                || (x.UserName ?? string.Empty).ToLowerInvariant().Contains(term)
                || (x.EmployeeCode ?? string.Empty).ToLowerInvariant().Contains(term)
                || (x.DesignationName ?? string.Empty).ToLowerInvariant().Contains(term)
                || (x.ExpenseTypeName ?? string.Empty).ToLowerInvariant().Contains(term)
                || x.CheckerStatusName.ToLowerInvariant().Contains(term)
                || (x.Note ?? string.Empty).ToLowerInvariant().Contains(term)).ToList();
        }

        return rows;
    }

    public async Task<ExpenseDto?> GetExpenseDtoAsync(ulong id, CancellationToken cancellationToken) =>
        (await GetExpensesAsync(new ExpenseFilterDto { ExpenseId = id }, cancellationToken)).FirstOrDefault();

    public Task<Expense?> GetExpenseAsync(ulong id, CancellationToken cancellationToken) =>
        _dbContext.Expenses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<User?> GetUserAsync(ulong id, CancellationToken cancellationToken) =>
        _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<ExpenseType?> GetExpenseTypeAsync(ulong id, CancellationToken cancellationToken) =>
        _dbContext.ExpenseTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<ExpenseOptionsDto> GetOptionsAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, actorUserId, cancellationToken);
        var options = new ExpenseOptionsDto
        {
            Users = await ReportingVisibility.InternalUsersQuery(_dbContext, _dbContext.Users.AsNoTracking())
                .Where(user => user.Active == "Y" && visibleUserIds.Contains(user.Id))
                .OrderBy(x => x.Name)
                .Select(x => new ExpenseUserOptionDto { Id = x.Id, Name = x.Name, Payroll = x.Payroll })
                .ToListAsync(cancellationToken),
            ExpenseTypes = (await new ExpenseTypeRepository(_dbContext).GetExpenseTypesAsync(null, cancellationToken)).Where(x => x.Active == "Y").ToArray(),
            Branches = await _dbContext.BranchOptionsAsync(cancellationToken),
            Divisions = await _dbContext.Divisions.AsNoTracking()
                .OrderBy(x => x.DivisionName)
                .Select(x => new OptionDto { Id = x.Id, Name = x.DivisionName })
                .ToListAsync(cancellationToken),
            Payrolls = ExpenseTypeLookups.Payrolls.Select(x => new OptionDto { Id = x.Key, Name = x.Value }).ToArray(),
            Statuses = ExpenseStatusLookups.Statuses.Select(x => new OptionDto { Id = (ulong)x.Key, Name = x.Value }).ToArray()
        };

        var actor = actorUserId.HasValue
            ? await _dbContext.Users.AsNoTracking()
                .Where(x => x.Id == actorUserId.Value)
                .Select(x => new { x.Id, x.Name, x.Payroll })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        if (actor is not null)
        {
            var hasGrade = ulong.TryParse(actor.Payroll, out var grade) && grade > 0;
            options.Me = new ExpenseActorDto
            {
                Id = actor.Id,
                Name = actor.Name ?? string.Empty,
                Payroll = actor.Payroll,
                PayrollName = hasGrade ? ExpenseTypeLookups.PayrollName(grade) : string.Empty,
                HasGrade = hasGrade
            };
            options.MyExpenseTypes = hasGrade
                ? options.ExpenseTypes.Where(x => x.PayrollId is null or 0 || x.PayrollId == grade).ToArray()
                : [];
        }

        return options;
    }

    public async Task<IReadOnlyCollection<ExpenseLogDto>> GetLogsAsync(ulong expenseId, CancellationToken cancellationToken) =>
        await (from log in _dbContext.ExpenseLogs.AsNoTracking().Where(x => x.ExpenseId == expenseId)
               join userRow in _dbContext.Users.AsNoTracking() on log.CreatedBy equals userRow.Id into users
               from user in users.DefaultIfEmpty()
               orderby log.Id
               select new ExpenseLogDto
               {
                   Id = log.Id,
                   ExpenseId = expenseId,
                   StatusType = log.StatusType ?? string.Empty,
                   LogDate = log.LogDate == null ? string.Empty : log.LogDate.Value.ToString("yyyy-MM-dd"),
                   CreatedBy = log.CreatedBy,
                   CreatedByName = user.Name,
                   CreatedAt = log.CreatedAt
               }).ToListAsync(cancellationToken);

    /// <summary>Status counts and amounts over the same filtered, visibility-scoped set the list uses.</summary>
    public async Task<IReadOnlyCollection<ExpenseSummaryRow>> GetSummaryRowsAsync(ExpenseFilterDto filter, CancellationToken cancellationToken)
    {
        var query = ApplyFilters(_dbContext.Expenses.AsNoTracking(), filter);

        var visibleUserIds = await VisibleUserIdsAsync(filter.ActorUserId, cancellationToken);
        if (visibleUserIds is not null)
        {
            query = query.Where(x => x.UserId.HasValue && visibleUserIds.Contains(x.UserId.Value));
        }

        return await query
            .Select(x => new ExpenseSummaryRow(x.CheckerStatus, x.ClaimAmount ?? 0, x.ApproveAmount ?? 0, x.Date))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> CanActorReportOnAsync(ulong? actorUserId, ulong userId, CancellationToken cancellationToken)
    {
        var visibleUserIds = await VisibleUserIdsAsync(actorUserId, cancellationToken);
        return visibleUserIds is null || visibleUserIds.Contains(userId);
    }

    /// <summary>
    /// The user ids an actor may see, or null when no narrowing applies - either an
    /// internal call with no actor, or an actor whose scope already covers every
    /// internal user. Returning null there keeps rows of since-deactivated employees
    /// visible to admins instead of silently dropping them.
    /// </summary>
    private async Task<ulong[]?> VisibleUserIdsAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) return null;

        // Inactive employees come too: their past claims belong on the screen.
        var visibleUserIds = await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, actorUserId, includeInactive: true, cancellationToken);
        var totalInternal = await ReportingVisibility.InternalUsersQuery(_dbContext, _dbContext.Users.AsNoTracking())
            .CountAsync(x => !x.IsDeleted, cancellationToken);

        return visibleUserIds.Count >= totalInternal ? null : visibleUserIds.ToArray();
    }

    public async Task AddExpenseAsync(Expense expense, CancellationToken cancellationToken) =>
        await _dbContext.Expenses.AddAsync(expense, cancellationToken);

    public async Task AddLogAsync(ExpenseLog log, CancellationToken cancellationToken) =>
        await _dbContext.ExpenseLogs.AddAsync(log, cancellationToken);

    public async Task AddMediaAsync(Media media, CancellationToken cancellationToken) =>
        await _dbContext.Media.AddAsync(media, cancellationToken);

    public Task<Media?> GetAttachmentAsync(ulong expenseId, ulong attachmentId, CancellationToken cancellationToken) =>
        _dbContext.Media.FirstOrDefaultAsync(
            x => x.Id == attachmentId
                && x.ModelId == expenseId
                && x.ModelType == "App\\Models\\Expenses"
                && x.CollectionName == "expense_file",
            cancellationToken);

    public void RemoveMedia(Media media) => _dbContext.Media.Remove(media);

    public async Task<bool> DeleteExpenseAsync(ulong id, CancellationToken cancellationToken)
    {
        var logs = _dbContext.ExpenseLogs.Where(x => x.ExpenseId == id);
        _dbContext.ExpenseLogs.RemoveRange(logs);
        var expense = await _dbContext.Expenses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (expense is null) return false;
        _dbContext.Expenses.Remove(expense);
        return true;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        _dbContext.SaveChangesAsync(cancellationToken);

    private IQueryable<Expense> ApplyFilters(IQueryable<Expense> query, ExpenseFilterDto filter)
    {
        if (filter.ExpenseId.HasValue) query = query.Where(x => x.Id == filter.ExpenseId.Value);
        if (filter.ExecutiveId.HasValue) query = query.Where(x => x.UserId == filter.ExecutiveId.Value);
        if (filter.ExpensesType.HasValue) query = query.Where(x => x.ExpensesType == filter.ExpensesType.Value);
        if (filter.Status.HasValue) query = query.Where(x => x.CheckerStatus == filter.Status.Value);

        if (!string.IsNullOrWhiteSpace(filter.StartDate) && !string.IsNullOrWhiteSpace(filter.EndDate))
        {
            query = query.Where(x => string.Compare(x.Date, filter.StartDate) >= 0 && string.Compare(x.Date, filter.EndDate) <= 0);
        }

        if (FinancialYear.IsValid(filter.FinancialYear))
        {
            // The expense date is stored as yyyy-MM-dd text, so the year is a text range like the date filter above.
            var yearStart = $"{filter.FinancialYear}-01-01";
            var nextYearStart = $"{filter.FinancialYear + 1}-01-01";
            query = query.Where(x => string.Compare(x.Date, yearStart) >= 0 && string.Compare(x.Date, nextYearStart) < 0);
        }

        if (filter.BranchId.HasValue || filter.DivisionIds is { Length: > 0 } || !string.IsNullOrWhiteSpace(filter.Payroll))
        {
            var users = _dbContext.Users.AsNoTracking().AsQueryable();
            if (filter.BranchId.HasValue) users = users.Where(x => x.PrimaryBranchId == filter.BranchId.Value);
            if (filter.DivisionIds is { Length: > 0 }) users = users.Where(x => x.DivisionId.HasValue && filter.DivisionIds.Contains(x.DivisionId.Value));
            if (!string.IsNullOrWhiteSpace(filter.Payroll)) users = users.Where(x => x.Payroll == filter.Payroll);
            var userIds = users.Select(x => x.Id);
            query = query.Where(x => x.UserId.HasValue && userIds.Contains(x.UserId.Value));
        }

        return query;
    }
}
