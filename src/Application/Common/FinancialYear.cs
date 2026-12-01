using System.Globalization;
using System.Linq.Expressions;

namespace Application.Common;

/// <summary>KSB's financial year runs January to December, so financial year 2026 is
/// 1 Jan 2026 up to (not including) 1 Jan 2027. Listings and exports take it as an optional
/// <c>financialYear</c> filter; without it every year is returned, as before.</summary>
public static class FinancialYear
{
    /// <summary>Years outside this window are ignored rather than returning an empty list.</summary>
    private const int MinYear = 2000;
    private const int MaxYear = 2100;

    public static bool IsValid(int? year) => year is >= MinYear and <= MaxYear;

    /// <summary>Start (inclusive) and end (exclusive) of the year, as a range so the filter
    /// stays index-friendly instead of wrapping the column in YEAR().</summary>
    public static (DateTime Start, DateTime End) Range(int year) =>
        (new DateTime(year, 1, 1), new DateTime(year + 1, 1, 1));

    public static (DateOnly Start, DateOnly End) DateRange(int year) =>
        (new DateOnly(year, 1, 1), new DateOnly(year + 1, 1, 1));

    /// <summary>Keeps the rows whose <paramref name="date"/> falls in the financial year.
    /// Rows with no date are left out once a year is chosen. No year (or an invalid one)
    /// leaves the query untouched.</summary>
    public static IQueryable<T> WhereFinancialYear<T>(this IQueryable<T> query, int? year, Expression<Func<T, DateTime?>> date)
    {
        if (!IsValid(year)) return query;
        var (start, end) = Range(year!.Value);
        return query.Where(InRange(date, start, end));
    }

    /// <summary>Same as above for columns stored as a calendar date.</summary>
    public static IQueryable<T> WhereFinancialYear<T>(this IQueryable<T> query, int? year, Expression<Func<T, DateOnly?>> date)
    {
        if (!IsValid(year)) return query;
        var (start, end) = DateRange(year!.Value);
        return query.Where(InRange(date, start, end));
    }

    /// <summary>For hand-written SQL: <c> AND {column} &gt;= '20260101' AND {column} &lt; '20270101'</c>,
    /// or an empty string when no year is chosen. The literals come from an int, so nothing
    /// from the request reaches the SQL text; yyyyMMdd reads the same under any SQL Server
    /// language setting.</summary>
    public static string SqlClause(int? year, string column)
    {
        if (!IsValid(year)) return string.Empty;
        var (start, end) = Range(year!.Value);
        var from = start.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var to = end.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return $" AND {column} >= '{from}' AND {column} < '{to}'";
    }

    /// <summary>In-memory version, for lists that are built after the database read.</summary>
    public static IEnumerable<T> WhereFinancialYear<T>(this IEnumerable<T> rows, int? year, Func<T, DateTime?> date)
    {
        if (!IsValid(year)) return rows;
        var (start, end) = Range(year!.Value);
        return rows.Where(row => date(row) is DateTime value && value >= start && value < end);
    }

    private static Expression<Func<T, bool>> InRange<T, TDate>(Expression<Func<T, TDate?>> date, TDate start, TDate end)
        where TDate : struct
    {
        var lower = Expression.GreaterThanOrEqual(date.Body, Expression.Constant(start, typeof(TDate?)));
        var upper = Expression.LessThan(date.Body, Expression.Constant(end, typeof(TDate?)));
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(lower, upper), date.Parameters);
    }
}
