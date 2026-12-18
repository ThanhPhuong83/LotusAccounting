using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Ca của các trung tâm (274: ca, giờ nghỉ cụ thể) cộng khung làm thêm giờ ngoài ca (292) — nguồn chung của xếp giờ, ca, bảng giờ, ca, OEE và ca của lượt làm ở trạm.
/// </summary>
public sealed class ShiftCalendar
{
    private readonly ILookup<int, (string Code, TimeSpan Start, TimeSpan End, int Break)> _shifts;
    private readonly ILookup<string, (TimeSpan Start, TimeSpan End)> _breaks;
    private readonly ILookup<int, OvertimeRow> _overtime;

    private ShiftCalendar(ILookup<int, (string, TimeSpan, TimeSpan, int)> shifts, ILookup<string, (TimeSpan, TimeSpan)> breaks, ILookup<int, OvertimeRow> overtime)
        => (_shifts, _breaks, _overtime) = (shifts, breaks, overtime);

    /// <param name="center">Chỉ một trung tâm (null = mọi trung tâm của đơn vị).</param>
    /// <param name="from">Làm thêm từ ngày (ngày trước đó cũng nạp để có khung qua nửa đêm); null = mọi ngày.</param>
    public static async Task<ShiftCalendar> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? center = null, DateTime? from = null, DateTime? to = null)
    {
        var p = new { companyId, center, from = from?.Date.AddDays(-1), to = to?.Date };
        var shifts = (await conn.QueryAsync<(int Wc, string Code, TimeSpan Start, TimeSpan End, int Break)>("""
            select c.work_center_id, s.code, s.start_time::interval, s.end_time::interval, s.break_minutes
            from shopfloor_shifts s join shopfloor_shift_centers c on c.shift_id = s.id
            where s.company_id = @companyId and (@center::int is null or c.work_center_id = @center)
            """, p, tx)).ToLookup(x => x.Wc, x => (x.Code, x.Start, x.End, x.Break));
        var breaks = (await conn.QueryAsync<(string Code, TimeSpan Start, TimeSpan End)>("""
            select s.code, b.start_time::interval, b.end_time::interval from shopfloor_shift_breaks b join shopfloor_shifts s on s.id = b.shift_id where s.company_id = @companyId order by b.start_time
            """, p, tx)).ToLookup(x => x.Code, x => (x.Start, x.End));
        var ot = (await OvertimeAsync(conn, tx, companyId, center is int c ? [c] : null, p.from, p.to)).ToLookup(x => x.Center);
        return new ShiftCalendar(shifts, breaks, ot);
    }

    /// <summary>Các lần làm thêm của đơn vị (theo trung tâm, khoảng ngày nếu có).</summary>
    public static async Task<List<OvertimeRow>> OvertimeAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int[]? centers = null, DateTime? from = null, DateTime? to = null)
        => (await conn.QueryAsync<OvertimeRow>("""
            select id as "Id", work_center_id as "Center", day::timestamp as "Day", start_time::interval as "Start", end_time::interval as "End", break_minutes as "BreakMinutes", note as "Note", units as "Units"
            from work_center_overtime where company_id = @companyId and (@centers::int[] is null or work_center_id = any(@centers))
              and (@from::date is null or day >= @from::date) and (@to::date is null or day <= @to::date)
            order by day, start_time
            """, new { companyId, centers, from, to }, tx)).ToList();

    public bool HasShifts(int center) => _shifts[center].Any();

    public IEnumerable<(string Code, TimeSpan Start, TimeSpan End, int Break)> Shifts(int center) => _shifts[center];

    public IEnumerable<OvertimeRow> OvertimeOf(int center) => _overtime[center];

    /// <summary>Ca của trung tâm các ngày <paramref name="works"/> (ngày làm việc) cộng khung làm thêm (mọi ngày), theo giờ bắt đầu.</summary>
    public List<(DateTime Day, string Code, OeeShift Shift)> Windows(int center, DateTime from, DateTime to, Func<DateTime, bool> works)
        => [.. Oee.Windows(from, to, _shifts[center], works, code => _breaks[code]).Concat(Overtime.Windows(_overtime[center], from, to)).OrderBy(w => w.Shift.Window.Start)];

    /// <summary>Ca (hoặc khung làm thêm) chứa thời điểm <paramref name="at"/>; ca qua nửa đêm tính cho ngày bắt đầu.</summary>
    public (DateTime Day, string Code, OeeShift Shift)? At(int center, DateTime at)
        => Windows(center, at.Date.AddDays(-1), at.Date, _ => true).Where(w => w.Shift.Window.Start <= at && at < w.Shift.Window.End).Select(w => ((DateTime, string, OeeShift)?)w).FirstOrDefault();
}
