using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Tham số đồng bộ với nhà cung cấp hoá đơn điện tử của đơn vị (171).</summary>
public sealed record EInvoiceSyncSettingsInput(bool AutoRefresh, int RefreshDays, bool PaymentSync, int PaymentSyncDays, int CertWarnDays);

/// <summary>
/// Đồng bộ hoá đơn điện tử với nhà cung cấp (171): tệp nhà cung cấp lưu (XML đã ký, bản thể hiện PDF), trạng thái thanh toán, tự tra mã cơ quan thuế.
/// </summary>
public sealed partial class EInvoiceService
{
    public sealed record SyncSettings(bool AutoRefresh, int RefreshDays, bool PaymentSync, int PaymentSyncDays, int CertWarnDays);

    public static async Task<SyncSettings> SyncSettingsAsync(NpgsqlConnection conn, int companyId)
        => await conn.QuerySingleOrDefaultAsync<SyncSettings>("""
               select auto_refresh as "AutoRefresh", refresh_days as "RefreshDays", payment_sync as "PaymentSync",
                      payment_sync_days as "PaymentSyncDays", cert_warn_days as "CertWarnDays"
               from einvoice_settings where company_id = @companyId
               """, new { companyId }) ?? new SyncSettings(false, 30, false, 365, 30);

    /// <summary>
    /// Lấy tệp nhà cung cấp lưu: XML có chữ ký / mã CQT và bản thể hiện PDF theo mẫu của nhà cung cấp. Chỉ lấy tệp còn thiếu (hoặc <paramref name="force"/>).
    /// Lỗi không làm hỏng nghiệp vụ gọi (ghi lịch sử truyền nhận, lần sau lấy lại).
    /// </summary>
    private static async Task FetchProviderFilesAsync(NpgsqlConnection conn, int companyId, int? userId, long id, CancellationToken ct, bool force = false)
    {
        var inv = await Load(conn, null, companyId, id);
        if (inv.ProviderInvoiceNo is null || !LiveIssued.Contains(inv.Status)) return;
        var have = await conn.QuerySingleAsync<(bool Xml, bool Pdf)>(
            "select provider_xml is not null, provider_pdf is not null from einvoices where id = @id", new { id });
        var cn = await ConnectionOf(conn, null, companyId, inv);
        var provider = ProviderOf(cn, inv.Provider);
        var connection = cn is null ? new EInvoiceConnection(inv.Environment, null, null, null) : EInvoiceConnectionEndpoints.ToConnection(cn);
        if (force || !have.Xml)
        {
            try
            {
                if (await provider.GetSignedXmlAsync(inv.Ref, connection, ct) is string x)
                {
                    await conn.ExecuteAsync("update einvoices set provider_xml = @x, updated_at = now() where id = @id", new { x, id });
                    await Event(conn, null, id, "xml", inv.Status, "Đã lấy XML có chữ ký từ nhà cung cấp.", userId);
                }
            }
            catch (ErpException e)
            {
                await Event(conn, null, id, "xml", "error", "Chưa lấy được XML có chữ ký: " + e.Message, userId);
            }
        }
        if (force || !have.Pdf)
        {
            try
            {
                if (await provider.GetPdfAsync(inv.Ref, connection, ct) is byte[] pdf)
                {
                    await conn.ExecuteAsync("update einvoices set provider_pdf = @pdf, updated_at = now() where id = @id", new { pdf, id });
                    await Event(conn, null, id, "pdf", inv.Status, "Đã lấy bản thể hiện PDF từ nhà cung cấp.", userId);
                }
            }
            catch (ErpException e)
            {
                await Event(conn, null, id, "pdf", "error", "Chưa lấy được bản thể hiện PDF: " + e.Message, userId);
            }
        }
    }

    /// <summary>Lấy lại tệp từ nhà cung cấp (người dùng bấm).</summary>
    public async Task<object> FetchFilesAsync(int companyId, int userId, long id, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var inv = await Load(conn, null, companyId, id);
        if (!LiveIssued.Contains(inv.Status)) throw new ErpException("Chỉ lấy tệp của hoá đơn đã phát hành, còn hiệu lực.", 409);
        if (inv.ProviderInvoiceNo is null) throw new ErpException("Hoá đơn không phát hành qua nhà cung cấp — bản thể hiện do phần mềm dựng từ XML.", 409);
        await FetchProviderFilesAsync(conn, companyId, userId, id, ct, force: true);
        return await conn.QuerySingleAsync("select provider_xml is not null as has_xml, provider_pdf is not null as has_pdf from einvoices where id = @id", new { id });
    }

    private sealed record PayVoucher(long EInvoiceId, long VoucherId, string Status, string? HeaderAccount, int? PartnerId);

    /// <summary>
    /// Hoá đơn đã được thanh toán đủ chưa (theo sổ): mọi chứng từ của hoá đơn đã ghi sổ; chứng từ ghi Nợ TK tiền (111 / 112) → đã thu;
    /// ghi Nợ TK công nợ → phần còn nợ của chứng từ theo tuổi nợ (đối trừ đích danh + trừ dần theo hạn) bằng 0.
    /// </summary>
    internal static async Task<Dictionary<long, bool>> PaidMapAsync(NpgsqlConnection conn, int companyId, IReadOnlyCollection<long> einvoiceIds)
    {
        if (einvoiceIds.Count == 0) return [];
        var rows = (await conn.QueryAsync<PayVoucher>("""
            select e.id as "EInvoiceId", v.id as "VoucherId", v.status as "Status", v.header_account as "HeaderAccount", v.partner_id as "PartnerId"
            from einvoices e
            join lateral (select e.voucher_id as vid union select x.voucher_id from einvoice_vouchers x where x.einvoice_id = e.id) ids on true
            join vouchers v on v.id = ids.vid
            where e.company_id = @companyId and e.id = any(@ids)
            """, new { companyId, ids = einvoiceIds.ToArray() })).ToList();
        var remaining = new Dictionary<long, decimal>();
        var today = DateTime.Today;
        foreach (var g in rows.Where(r => r.Status == "posted" && r.PartnerId is not null && !IsCash(r.HeaderAccount) && r.HeaderAccount is not null)
                     .GroupBy(r => (r.HeaderAccount!, r.PartnerId!.Value)))
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, g.Key.Item1, today, g.Key.Item2);
            var open = aging.Partners.SelectMany(p => p.AllDocs).Where(d => d.VoucherId is not null)
                .GroupBy(d => d.VoucherId!.Value).ToDictionary(x => x.Key, x => x.Sum(d => d.Remaining));
            foreach (var r in g) remaining[r.VoucherId] = open.GetValueOrDefault(r.VoucherId);
        }
        return rows.GroupBy(r => r.EInvoiceId).ToDictionary(g => g.Key, g => g.All(r =>
            r.Status == "posted" && (IsCash(r.HeaderAccount) || (r.PartnerId is not null && r.HeaderAccount is not null && remaining.GetValueOrDefault(r.VoucherId) <= 0))));
    }

    private static bool IsCash(string? account) => account is not null && (account.StartsWith("111") || account.StartsWith("112"));

    /// <summary>Hoá đơn theo dõi thanh toán trên nhà cung cấp: gốc / thay thế còn hiệu lực (điều chỉnh không theo dõi riêng).</summary>
    private static bool PaymentTracked(InvRow inv, IEInvoiceProvider provider)
        => provider.SupportsPaymentStatus && LiveIssued.Contains(inv.Status) && inv.Kind is "original" or "replace" && inv.InvoiceNo is not null;

    /// <summary>
    /// Gửi trạng thái thanh toán theo sổ lên nhà cung cấp khi khác lần gửi trước. Trả "paid" / "unpaid" (đã gửi), "same" (không đổi), "skip" (không theo dõi).
    /// </summary>
    private static async Task<string> SyncPaymentOneAsync(NpgsqlConnection conn, int companyId, int? userId, long id, bool paid, CancellationToken ct)
    {
        var inv = await Load(conn, null, companyId, id);
        var cn = await ConnectionOf(conn, null, companyId, inv);
        var provider = ProviderOf(cn, inv.Provider);
        if (!PaymentTracked(inv, provider)) return "skip";
        var sent = await conn.ExecuteScalarAsync<bool?>("select provider_paid from einvoices where id = @id", new { id });
        if (sent == paid) return "same";
        var connection = cn is null ? new EInvoiceConnection(inv.Environment, null, null, null) : EInvoiceConnectionEndpoints.ToConnection(cn);
        try
        {
            await provider.SetPaymentStatusAsync(inv.Ref, paid, connection, ct);
        }
        catch (ErpException e)
        {
            await Event(conn, null, id, "payment", "error", "Chưa cập nhật được trạng thái thanh toán: " + e.Message, userId);
            throw;
        }
        await conn.ExecuteAsync("update einvoices set provider_paid = @paid, provider_paid_at = now(), updated_at = now() where id = @id", new { paid, id });
        await Event(conn, null, id, "payment", inv.Status, paid ? "Đã báo nhà cung cấp: hoá đơn đã thanh toán." : "Đã báo nhà cung cấp: hoá đơn chưa thanh toán.", userId);
        return paid ? "paid" : "unpaid";
    }

    public async Task<object> SyncPaymentAsync(int companyId, int userId, long id, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var inv = await Load(conn, null, companyId, id);
        var cn = await ConnectionOf(conn, null, companyId, inv);
        if (!PaymentTracked(inv, ProviderOf(cn, inv.Provider)))
            throw new ErpException("Chỉ cập nhật thanh toán cho hoá đơn gốc / thay thế còn hiệu lực, phát hành qua nhà cung cấp có theo dõi thanh toán.", 409);
        var paid = (await PaidMapAsync(conn, companyId, [id])).GetValueOrDefault(id);
        return new { result = await SyncPaymentOneAsync(conn, companyId, userId, id, paid, ct), paid };
    }

    public sealed record SyncSummary(int Refreshed, int Accepted, int Files, int Paid, int Unpaid, int Errors);

    /// <summary>
    /// Đồng bộ một đơn vị: (1) hoá đơn có mã chưa nhận mã CQT trong <c>refresh_days</c> ngày → tra trạng thái; thiếu tệp nhà cung cấp → lấy;
    /// (2) trạng thái thanh toán theo sổ khác lần gửi trước, hoá đơn lập trong <c>payment_sync_days</c> ngày → gửi. <paramref name="manual"/>: chạy cả khi chưa bật.
    /// </summary>
    public async Task<SyncSummary> SyncCompanyAsync(int companyId, int? userId, bool manual, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var st = await SyncSettingsAsync(conn, companyId);
        int refreshed = 0, accepted = 0, files = 0, paid = 0, unpaid = 0, errors = 0;
        if (manual || st.AutoRefresh)
        {
            var due = (await conn.QueryAsync<(long Id, string Status, string Serial, bool Files)>("""
                select id, status, serial, (provider_xml is null or provider_pdf is null) and provider_invoice_no is not null
                from einvoices
                where company_id = @companyId and provider not in ('none', 'sandbox') and status in ('sent', 'issued', 'accepted')
                  and issue_date >= @since
                order by issue_date, id
                """, new { companyId, since = DateTime.Today.AddDays(-st.RefreshDays) })).ToList();
            foreach (var d in due)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (d.Status != "accepted" && EInvoiceRules.HasTaxAuthorityCode(d.Serial))
                    {
                        var r = await RefreshCoreAsync(conn, companyId, userId, d.Id, ct);
                        refreshed++;
                        if (r == "accepted") accepted++;
                    }
                    else if (d.Files)
                    {
                        await FetchProviderFilesAsync(conn, companyId, userId, d.Id, ct);
                        files++;
                    }
                }
                catch (ErpException) { errors++; }
            }
        }
        if (manual || st.PaymentSync)
        {
            var cands = (await conn.QueryAsync<long>("""
                select id from einvoices
                where company_id = @companyId and status in ('sent', 'issued', 'accepted') and kind in ('original', 'replace')
                  and invoice_no is not null and issue_date >= @since
                order by issue_date, id
                """, new { companyId, since = DateTime.Today.AddDays(-st.PaymentSyncDays) })).ToList();
            foreach (var chunk in cands.Chunk(200))
            {
                var map = await PaidMapAsync(conn, companyId, chunk);
                foreach (var id in chunk)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var r = await SyncPaymentOneAsync(conn, companyId, userId, id, map.GetValueOrDefault(id), ct);
                        if (r == "paid") paid++;
                        else if (r == "unpaid") unpaid++;
                    }
                    catch (ErpException) { errors++; }
                }
            }
        }
        return new SyncSummary(refreshed, accepted, files, paid, unpaid, errors);
    }

    /// <summary>Các đơn vị bật tự đồng bộ (tiến trình nền).</summary>
    public async Task<List<int>> AutoSyncCompaniesAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return (await conn.QueryAsync<int>("select company_id from einvoice_settings where auto_refresh or payment_sync order by company_id")).ToList();
    }

    /// <summary>
    /// Chứng thư số trên tờ khai 01/ĐKTĐ-HĐĐT được chấp nhận gần nhất (trừ dòng ngừng sử dụng) hết hạn trong <c>cert_warn_days</c> ngày tới hoặc đã hết hạn.
    /// </summary>
    public static async Task<List<(string Serial, string Issuer, DateTime To)>> ExpiringCertsAsync(NpgsqlConnection conn, int companyId, DateTime today)
    {
        var st = await SyncSettingsAsync(conn, companyId);
        return (await conn.QueryAsync<(string Serial, string Issuer, DateTime To)>("""
            select coalesce(c->>'serial', ''), coalesce(c->>'issuer', ''), (c->>'to')::date::timestamp
            from (select certificates from einvoice_registrations where company_id = @companyId and status = 'accepted' and delegation_role is null
                  order by accepted_date desc nulls last, id desc limit 1) r
            cross join lateral jsonb_array_elements(r.certificates) c
            where coalesce(c->>'action', 'add') <> 'stop' and c->>'to' is not null and (c->>'to')::date <= @limit::date
            order by (c->>'to')::date
            """, new { companyId, limit = today.AddDays(st.CertWarnDays) })).ToList();
    }
}

/// <summary>Tiến trình nền đồng bộ hoá đơn điện tử (171). <c>EInvoiceSync:Enabled=false</c> để tắt, <c>EInvoiceSync:IntervalSeconds</c> (mặc định 600).</summary>
public sealed class EInvoiceSyncWorker(EInvoiceService svc, IConfiguration cfg, ILogger<EInvoiceSyncWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["EInvoiceSync:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var seconds = int.TryParse(cfg["EInvoiceSync:IntervalSeconds"], out var s) && s >= 30 ? s : 600;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken); } catch (OperationCanceledException) { return; }
            try
            {
                foreach (var companyId in await svc.AutoSyncCompaniesAsync(stoppingToken))
                {
                    try
                    {
                        var r = await svc.SyncCompanyAsync(companyId, null, false, stoppingToken);
                        if (r.Refreshed + r.Files + r.Paid + r.Unpaid + r.Errors > 0)
                            log.LogInformation("HĐĐT đơn vị {Company}: tra {Refreshed} (có mã CQT {Accepted}), tệp {Files}, thanh toán {Paid} / bỏ {Unpaid}, lỗi {Errors}.",
                                companyId, r.Refreshed, r.Accepted, r.Files, r.Paid, r.Unpaid, r.Errors);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        log.LogError(ex, "HĐĐT đơn vị {Company}: lỗi đồng bộ.", companyId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "HĐĐT: lỗi đồng bộ.");
            }
        }
    }
}
