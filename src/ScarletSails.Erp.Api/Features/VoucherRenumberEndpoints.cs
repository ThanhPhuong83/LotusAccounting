using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Đánh lại số chứng từ của một hoặc nhiều tháng liền nhau (theo ngày chứng từ, tối đa 12 tháng; mỗi tháng đánh riêng từ 1) cho các loại chọn: xếp theo ngày chứng từ rồi số cũ, cấp lại tiền tố + yyMM + số thứ tự
/// liền mạch từ 1. Chỉ tháng chưa khoá sổ (cả tháng hạch toán của từng chứng từ). Mặc định chỉ đánh lại số dạng tự sinh (tiền tố loại + chữ số);
/// chọn "cả số gõ tay" thì đánh lại tất cả. Số cũng được sửa ở sổ cái, sổ kho, yêu cầu phê duyệt; bộ đếm số của tháng đặt về số cuối.
/// Số đã có ở chứng từ ngoài phạm vi (khác tháng nhưng mang số của tháng này) thì bỏ qua số đó.
/// </summary>
public static class VoucherRenumberEndpoints
{
    public sealed record RenumberInput(int Year, int Month, List<string>? Types, bool IncludeManual, bool Apply, int? ToYear = null, int? ToMonth = null);

    private sealed record Row(long Id, string VoucherType, string VoucherNo, DateTime VoucherDate, DateTime PostingDate, string Status, string? PartnerName,
        decimal TotalAmountVnd);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/voucher-renumber").RequireAuthorization().CompanyScope();

        g.MapGet("/types", () => Results.Ok(AllTypes().Select(t => new { code = t.Code, name = t.Name })));

        g.MapPost("", async (HttpContext ctx, Db db, RenumberInput i) =>
        {
            if (i.Month is < 1 or > 12 || i.Year is < 2000 or > 2100) throw new ErpException("Tháng / năm không hợp lệ.");
            var all = AllTypes().Select(t => t.Code).ToHashSet();
            var types = (i.Types ?? []).Select(t => t.Trim().ToUpperInvariant()).Where(t => t != "").Distinct().ToList();
            if (types.Count == 0) types = [.. all];
            var bad = types.FirstOrDefault(t => !all.Contains(t));
            if (bad is not null) throw new ErpException($"Loại chứng từ '{bad}' không hợp lệ.");

            var companyId = ctx.CompanyId();
            var from = new DateTime(i.Year, i.Month, 1);
            if (i.ToMonth is < 1 or > 12 || i.ToYear is < 2000 or > 2100) throw new ErpException("Tháng / năm cuối không hợp lệ.");
            var last = new DateTime(i.ToYear ?? i.Year, i.ToMonth ?? i.Month, 1);
            if (last < from) throw new ErpException("Tháng cuối phải sau tháng đầu.");
            if (last > from.AddMonths(11)) throw new ErpException("Đánh lại số tối đa 12 tháng một lần.");
            var to = last.AddMonths(1).AddDays(-1);
            var months = new List<DateTime>();
            for (var m = from; m <= last; m = m.AddMonths(1)) months.Add(m);
            static string Period(DateTime d) => d.ToString("yyMM", CultureInfo.InvariantCulture);
            var label = months.Count == 1 ? $"Tháng {from:MM'/'yyyy}" : $"Tháng {from:MM'/'yyyy} – {last:MM'/'yyyy}";

            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            foreach (var m in months) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, m);

            // Giữ bộ đếm số của tháng (chặn cấp số mới song song) rồi khoá các chứng từ trong phạm vi.
            if (i.Apply)
                await conn.ExecuteAsync("""
                    insert into voucher_sequences(company_id, voucher_type, period, last_no)
                    select distinct @companyId, voucher_type, to_char(voucher_date, 'YYMM'), 0 from vouchers
                    where company_id = @companyId and voucher_type = any(@types) and voucher_date between @from and @to
                    on conflict (company_id, voucher_type, period) do nothing;
                    select 1 from voucher_sequences where company_id = @companyId and voucher_type = any(@types) and period = any(@periods) for update;
                    """, new { companyId, types = types.ToArray(), periods = months.Select(Period).ToArray(), from, to }, tx);
            var rows = (await conn.QueryAsync<Row>($"""
                select v.id as "Id", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                       v.posting_date::timestamp as "PostingDate", v.status as "Status", coalesce(v.partner_name, p.name) as "PartnerName",
                       v.total_amount_vnd as "TotalAmountVnd"
                from vouchers v left join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.voucher_type = any(@types) and v.voucher_date between @from and @to
                order by v.voucher_type, v.voucher_date, length(v.voucher_no), v.voucher_no, v.id
                {(i.Apply ? "for update of v" : "")}
                """, new { companyId, types = types.ToArray(), from, to }, tx)).ToList();

            // Số đã có ở chứng từ ngoài phạm vi (không được cấp trùng).
            var ids = rows.Select(r => r.Id).ToArray();
            var taken = (await conn.QueryAsync<(string, string)>("""
                select voucher_type, voucher_no from vouchers
                where company_id = @companyId and voucher_type = any(@types) and not (id = any(@ids))
                """, new { companyId, types = types.ToArray(), ids }, tx)).ToHashSet();

            var result = new List<object>();
            var changes = new List<(Row Row, string NewNo)>();
            var lastNo = new Dictionary<(string Type, string Period), int>();
            var skipped = 0;
            foreach (var grp in rows.GroupBy(r => (Type: r.VoucherType, Month: new DateTime(r.VoucherDate.Year, r.VoucherDate.Month, 1))))
            {
                var (type, month) = grp.Key;
                var auto = new Regex($"^{Regex.Escape(type)}\\d+$");
                var seq = 0;
                foreach (var r in grp)
                {
                    if (!i.IncludeManual && !auto.IsMatch(r.VoucherNo))
                    {
                        skipped++;
                        result.Add(Out(r, r.VoucherNo, "manual"));
                        continue;
                    }
                    string no;
                    do no = VoucherRules.FormatNumber(type, month, ++seq); while (taken.Contains((type, no)));
                    lastNo[(type, Period(month))] = seq;
                    if (no != r.VoucherNo) changes.Add((r, no));
                    result.Add(Out(r, no, no == r.VoucherNo ? "same" : "changed"));
                }
            }

            // Tháng hạch toán ngoài khoảng cũng phải chưa khoá (sổ cái mang số chứng từ).
            var lockedPosting = changes.Select(c => c.Row).Where(r => r.PostingDate < from || r.PostingDate > to).ToList();
            foreach (var r in lockedPosting)
            {
                try { await VoucherService.EnsurePeriodOpen(conn, tx, companyId, r.PostingDate); }
                catch (ErpException) { throw new ErpException($"Chứng từ {r.VoucherNo} hạch toán ngày {r.PostingDate:dd'/'MM'/'yyyy} thuộc kỳ đã khoá sổ — mở khoá kỳ đó hoặc bỏ loại {r.VoucherType} khỏi lần đánh lại số."); }
            }

            if (i.Apply && changes.Count > 0)
            {
                var chIds = changes.Select(c => c.Row.Id).ToArray();
                var newNos = changes.Select(c => c.NewNo).ToArray();
                // Hai bước để không vướng ràng buộc số không trùng (đổi chéo số giữa các chứng từ).
                await conn.ExecuteAsync("update vouchers set voucher_no = '~' || id where id = any(@chIds)", new { chIds }, tx);
                await conn.ExecuteAsync("""
                    with m as (select * from unnest(@chIds, @newNos) as m(id, no))
                    update vouchers v set voucher_no = m.no, updated_by = @userId, updated_at = now() from m where v.id = m.id;
                    with m as (select * from unnest(@chIds, @newNos) as m(id, no))
                    update ledger_entries l set voucher_no = m.no from m where l.voucher_id = m.id;
                    with m as (select * from unnest(@chIds, @newNos) as m(id, no))
                    update stock_entries s set voucher_no = m.no from m where s.voucher_id = m.id;
                    with m as (select * from unnest(@chIds, @newNos) as m(id, no))
                    update approval_requests a set doc_no = m.no from m where a.voucher_id = m.id;
                    """, new { chIds, newNos, userId = ctx.UserId() }, tx);
            }
            if (i.Apply)
            {
                foreach (var ((type, period), seqNo) in lastNo)
                    await conn.ExecuteAsync(
                        "update voucher_sequences set last_no = @seqNo where company_id = @companyId and voucher_type = @type and period = @period",
                        new { companyId, type, period, seqNo }, tx);
                var detail = $"{label}, loại {string.Join(", ", types.Where(t => lastNo.Keys.Any(k => k.Type == t)))}: đổi {changes.Count} chứng từ"
                    + (changes.Count > 0 ? " (" + string.Join("; ", changes.Take(20).Select(c => $"{c.Row.VoucherNo} → {c.NewNo}")) + (changes.Count > 20 ? "; …" : "") + ")" : "");
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "renumber", "voucher", null, detail);
                await tx.CommitAsync();
            }
            return Results.Ok(new { applied = i.Apply, total = rows.Count, changed = changes.Count, skipped_manual = skipped, rows = result });
        }).RequirePerm(Perm.VoucherPost);
    }

    private static object Out(Row r, string newNo, string state) => new
    {
        id = r.Id, voucher_type = r.VoucherType, old_no = r.VoucherNo, new_no = newNo, voucher_date = r.VoucherDate, posting_date = r.PostingDate,
        status = r.Status, partner_name = r.PartnerName, total_amount_vnd = r.TotalAmountVnd, state,
    };

    private static IEnumerable<(string Code, string Name)> AllTypes()
        => VoucherTypes.All.Select(t => (t.Code, t.Name)).Concat(TradeTypes.All.Select(t => (t.Code, t.Name)));
}
