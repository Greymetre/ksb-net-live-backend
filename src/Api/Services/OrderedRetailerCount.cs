using System.Data;
using System.Globalization;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

/// <summary>
/// "Retailers ordered this year" on the CRM sales dashboard and in the field app's summary.
/// A retailer belongs to a team when the team created it, when it is assigned to someone on
/// the team (customers.executive_id or employee_details), or when someone on the team took
/// its order. Every such retailer with at least one order in the window counts once, so the
/// figure matches the distinct retailers in the order export for the same people and dates.
/// </summary>
public static class OrderedRetailerCount
{
    public static async Task<int> CountAsync(AppDbContext db, IEnumerable<ulong> userIds, DateTime start, DateTime endExclusive, CancellationToken ct)
    {
        var ids = string.Join(',', userIds.Distinct());
        if (ids.Length == 0) return 0;
        var from = start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var to = endExclusive.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var sql = $@"SELECT COUNT(DISTINCT o.buyer_id) FROM orders o
LEFT JOIN customers c ON c.id = o.buyer_id
WHERE o.deleted_at IS NULL AND o.buyer_id IS NOT NULL AND o.order_date >= '{from}' AND o.order_date < '{to}'
AND (o.created_by IN ({ids}) OR c.created_by IN ({ids}) OR c.executive_id IN ({ids})
    OR EXISTS (SELECT 1 FROM employee_details ed WHERE ed.customer_id = o.buyer_id AND ed.deleted_at IS NULL AND ed.user_id IN ({ids})))";

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
}
