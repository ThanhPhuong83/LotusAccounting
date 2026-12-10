using System.Data;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhắc nhà cung cấp giao hàng / xuất hoá đơn cho khoản đã trả trước quá hạn: số dư Nợ 331 chưa trừ vào hoá đơn gán cho chứng từ trả tiền mới nhất
/// trước (<see cref="DebtAging.Prepaid"/>); hạn = hạn ghi trên chứng từ trả tiền, trống thì ngày trả + số ngày trả trước của đơn vị
/// (company_settings.prepay_days). Thư theo mẫu loại "prepay-reminder" (nhiều mức theo số ngày quá hạn, chưa soạn thì mẫu mặc định), gửi qua
/// <see cref="DebtReminderService.SendOneAsync"/>
/// (kèm biên bản đối chiếu, ghi debt_reminders với TK 331). Tự động: đơn vị bật gửi thư + "tự nhắc trả trước" (chạy trong lượt nhắc nợ).
/// </summary>
public static class PrepaymentReminders
{
    /// <param name="custom">Mẫu đang soạn để xem thử (chưa lưu).</param>
    public static async Task<DebtReminderService.Message> BuildAsync(IDbConnection conn, int companyId, int partnerId, DateTime asOf, string account,
        MailTemplates.Template? custom = null)
    {
        var co = await conn.QuerySingleAsync<(string Name, string? TaxCode, string? Address, string? Phone, string? Email)>(
            "select name, tax_code, address, phone, email from companies where id = @companyId", new { companyId });
        var who = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string? Email)?>(
            "select code, name, nullif(trim(email), '') from partners where id = @partnerId and company_id = @companyId", new { partnerId, companyId })
            ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.", 404);
        var p = (await DebtEndpoints.AgingAsync(conn, companyId, account, asOf, partnerId)).Partners.FirstOrDefault();
        var all = p?.Prepaid ?? [];
        var overdue = all.Where(d => d.DaysOverdue > 0).ToList();
        var total = overdue.Sum(d => d.Amount);
        var ids = overdue.Select(d => d.VoucherId).OfType<long>().ToArray();
        var desc = (await conn.QueryAsync<(long Id, string? Description)>("select id, description from vouchers where id = any(@ids)", new { ids }))
            .ToDictionary(x => x.Id, x => x.Description);
        string E(string? s) => Mailer.Esc(s);
        string Day(DateTime d) => DebtSettlementEndpoints.Day(d);
        string Vnd(decimal v) => DebtSettlementEndpoints.Vnd(v);

        var table = new StringBuilder();
        table.Append("<table cellpadding=\"6\" style=\"border-collapse:collapse;font-size:13px\" border=\"1\"><tr><th>Chứng từ</th><th>Ngày trả</th><th>Nội dung</th>" +
                     "<th>Hạn giao hàng / hoá đơn</th><th>Số trả trước chưa nhận hoá đơn</th><th>Quá hạn (ngày)</th></tr>");
        foreach (var d in overdue)
            table.Append($"<tr><td>{E(d.DocNo)}</td><td>{Day(d.DocDate)}</td><td>{E(d.VoucherId is long v ? desc.GetValueOrDefault(v) : null)}</td>" +
                         $"<td>{Day(d.DueDate)}</td><td align=\"right\">{Vnd(d.Amount)}</td><td align=\"right\">{d.DaysOverdue}</td></tr>");
        table.Append($"<tr><td colspan=\"4\"><b>Cộng quá hạn</b></td><td align=\"right\"><b>{Vnd(total)}</b></td><td></td></tr></table>");
        var balance = all.Sum(d => d.Amount);
        if (balance > total) table.Append($"<p>Tổng số đã trả trước chưa nhận hoá đơn (gồm khoản chưa đến hạn): <b>{Vnd(balance)}</b> đồng.</p>");
        var maxDays = overdue.Count == 0 ? 0 : overdue.Max(d => d.DaysOverdue);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var values = new Dictionary<string, string>
        {
            ["ten_ncc"] = p?.PartnerName ?? who.Name, ["ma_ncc"] = who.Code, ["ngay"] = Day(asOf),
            ["tong_qua_han"] = Vnd(total), ["so_khoan"] = overdue.Count.ToString(inv), ["qua_han_lau_nhat"] = maxDays.ToString(inv),
            ["tong_tra_truoc"] = Vnd(balance),
            ["ten_don_vi"] = co.Name, ["ma_so_thue"] = co.TaxCode ?? "", ["dia_chi"] = co.Address ?? "", ["dien_thoai"] = co.Phone ?? "", ["email_don_vi"] = co.Email ?? "",
            ["bang_tra_truoc"] = table.ToString(), ["chu_ky"] = DebtReminderService.Signature(co.Name, co.TaxCode, co.Address, co.Phone, co.Email),
        };
        var tpl = custom ?? MailTemplates.Pick(await DebtReminderService.TemplatesAsync(conn, companyId, MailTemplates.PrepayKind), maxDays, MailTemplates.DefaultPrepay);
        var htmlKeys = MailTemplates.PrepayFields.Where(f => f.Html).Select(f => f.Key).ToHashSet();
        return new(partnerId, p?.Email ?? who.Email, MailTemplates.RenderSubject(tpl.Subject, values), MailTemplates.RenderBody(tpl.Body, values, htmlKeys),
            total, overdue.Count)
        {
            TemplateMinDays = custom is null ? tpl.MinDays : null,
        };
    }
}
