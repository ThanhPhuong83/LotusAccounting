using System.Data;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="NormCost">Giá thành định mức một sản phẩm (phân bổ theo tỷ lệ định mức).</param>
/// <param name="BinId">Vị trí trong kho để thành phẩm nhập (thuộc kho của dòng; trống = chưa xếp vị trí).</param>
/// <param name="Serials">Serial thành phẩm nhập kho (thành phẩm theo dõi serial — phiếu nhập luôn ghi sổ nên cần đủ serial).</param>
/// <param name="CompletionId">Lần báo hoàn thành lệnh sản xuất (159) — dòng nhập thành phẩm gắn lần hoàn thành (truy xuất lô về NVL của lệnh);
/// <paramref name="LotNo"/> / <paramref name="ExpiryDate"/>: số lô, hạn dùng (trống thì lấy của lần hoàn thành; thành phẩm theo dõi lô vẫn trống thì tự sinh).</param>
public sealed record CostingProduct(int ItemId, int? WarehouseId, decimal Quantity, decimal? Coefficient, decimal? NormCost = null, int? BinId = null,
    List<string>? Serials = null, int? CompletionId = null, string? LotNo = null, DateTime? ExpiryDate = null);

/// <summary>Một vụ việc (đối tượng tập hợp chi phí) khi tính giá thành theo vụ việc.</summary>
/// <param name="OutputQuantity">Phân bước: SL bán thành phẩm hoàn thành của bước (không phải bước cuối) — đánh giá dở dang theo NVL.</param>
public sealed record CostingPool(int JobId, decimal WipClosing, decimal? WipQuantity, List<CostingProduct> Products, decimal? OutputQuantity = null);

/// <param name="Mode">"simple" (giản đơn, mặc định), "job" (theo vụ việc — dùng Pools) hoặc "step" (phân bước: Pools là các bước theo
/// thứ tự, bán thành phẩm bước trước chuyển sang bước sau, chỉ bước cuối nhập kho thành phẩm).</param>
/// <param name="AllocMethod">"coefficient" hệ số (mặc định) hoặc "norm" tỷ lệ theo giá thành định mức.</param>
/// <param name="WipMethod">"manual" nhập tay (mặc định) hoặc "material" theo chi phí NVL trực tiếp.</param>
/// <param name="SharedBasis">Căn cứ phân bổ chi phí chung cho vụ việc: "621", "622", "direct" (mặc định), theo giờ báo cáo công đoạn (162):
/// "labor-hours", "machine-hours", "hours" (622 theo giờ công, còn lại theo giờ máy).</param>
/// <param name="Excess">Vật tư vượt mức bình thường kế toán xác nhận (266): Nợ 632 / Có 621, không tính vào giá thành.</param>
/// <param name="TollAccount">TK 632 chi tiết ghi giá vốn gia công (271); trống = TK 632 duy nhất đang dùng.</param>
/// <param name="Abnormal">Nhân công, chi phí chung cố định trên mức bình thường kế toán xác nhận (273): Nợ 632 / Có 622, 627.</param>
/// <param name="ExcessAccount">TK 632 chi tiết ghi phần vượt (vật tư, nhân công, chi phí chung); trống = TK 632 duy nhất đang dùng.</param>
public sealed record CostingInput(int Year, int Month, decimal WipClosing, List<CostingProduct> Products,
    string? Mode = null, string? AllocMethod = null, string? WipMethod = null, decimal? WipQuantity = null,
    string? SharedBasis = null, List<CostingPool>? Pools = null, List<CostingExcess>? Excess = null, string? ExcessAccount = null, string? TollAccount = null, List<CostingAbnormal>? Abnormal = null);

/// <summary>Một dòng vật tư vượt mức: khoá (lệnh sản xuất, vật tư, TK 621, vụ việc) như số đã xuất trong tháng.</summary>
public sealed record CostingExcess(int? OrderId, int MaterialId, string Account, int? JobId, decimal Amount, string? Reason);
public sealed record JobPreview(List<GenLine> Lines, decimal Total, List<string> Notes);

/// <summary>
/// Nghiệp vụ cuối kỳ. Mỗi việc/tháng sinh một chứng từ hệ thống (ghi sổ ngay, ngày cuối tháng) và một dòng period_jobs.
/// Chạy lại = xoá chứng từ cũ rồi tính lại từ số liệu hiện tại.
/// Thứ tự đúng: khấu hao, phân bổ → giá thành → tính giá xuất kho → khấu trừ thuế → kết chuyển lãi lỗ.
/// </summary>
public sealed class PeriodEndService(Db db, VoucherService vouchers, TradeService trade)
{
    public static readonly (string Job, string Type, string Title)[] Jobs =
    [
        ("retained", "LN", "Kết chuyển lợi nhuận năm trước"),
        ("depreciation", "KH", "Khấu hao tài sản cố định"),
        ("allocation", "PB", "Phân bổ công cụ dụng cụ"),
        ("deferred-revenue", "DT", "Phân bổ doanh thu chưa thực hiện"),
        ("loan-interest", "LV", "Trích lãi vay"),
        ("rebate-accrual", "CT", "Trích trước chiết khấu thương mại"),
        ("costing", "GT", "Tính giá thành sản phẩm"),
        ("fx", "TG", "Đánh giá chênh lệch tỷ giá"),
        ("vat-offset", "KT", "Khấu trừ thuế GTGT"),
        ("closing", "KC", "Kết chuyển lãi lỗ"),
    ];

    private static (string Job, string Type, string Title) JobOf(string job)
        => Jobs.FirstOrDefault(j => j.Job == job) is { Job: not null } j ? j : throw new ErpException("Nghiệp vụ cuối kỳ không hợp lệ.");

    private static DateTime MonthEnd(int y, int m) => new DateTime(y, m, 1).AddMonths(1).AddDays(-1);

    private static void CheckMonth(int y, int m)
    {
        if (y is < 2000 or > 2100 || m is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
    }

    // ------------------------------------------------------------------ trạng thái

    public async Task<object> StatusAsync(int companyId, int y, int m)
    {
        var (locked, states, runs) = await JobStatesAsync(companyId, y, m);
        var list = states.Select(s =>
        {
            runs.TryGetValue(s.Job, out var run);
            return new
            {
                job = s.Job, voucher_type = s.Type, title = s.Title,
                fresh_total = s.Fresh,
                stale = s.Stale,
                run = run is null ? null : new { run.VoucherId, run.VoucherNo, run.Voucher2Id, run.Voucher2No, run.Amount, run.RunAt, run.RunBy },
            };
        }).ToList();
        return new { year = y, month = m, locked, jobs = list };
    }

    /// <summary>Trạng thái từng nghiệp vụ cuối kỳ của tháng (dùng ở màn Thực hiện cuối kỳ và kiểm tra trước khi khoá sổ).</summary>
    internal async Task<(bool Locked, List<PeriodJobState> Jobs, Dictionary<string, RunRow> Runs)> JobStatesAsync(int companyId, int y, int m)
    {
        CheckMonth(y, m);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var runs = (await conn.QueryAsync<RunRow>("""
            select j.job as "Job", j.voucher_id as "VoucherId", v.voucher_no as "VoucherNo", j.voucher2_id as "Voucher2Id",
                   v2.voucher_no as "Voucher2No", j.amount as "Amount", j.run_at as "RunAt", u.full_name as "RunBy", j.detail->>'sig' as "Sig"
            from period_jobs j
            left join vouchers v on v.id = j.voucher_id
            left join vouchers v2 on v2.id = j.voucher2_id
            left join users u on u.id = j.run_by
            where j.company_id = @companyId and j.year = @y and j.month = @m
            """, new { companyId, y, m }, tx)).ToDictionary(r => r.Job);
        var locked = await conn.ExecuteScalarAsync<bool>(
            "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @y and month = @m and is_locked)", new { companyId, y, m }, tx);

        var list = new List<PeriodJobState>();
        foreach (var (job, type, title) in Jobs)
        {
            // Kết chuyển 4212 → 4211 chỉ làm một lần đầu năm (tháng 01).
            if (job == "retained" && m != 1) continue;
            runs.TryGetValue(job, out var run);
            decimal? fresh = null;
            string? sig = null;
            if (job != "costing")
            {
                var p = await PreviewCore(conn, tx, companyId, job, y, m);
                fresh = p.Total;
                sig = Signature(p.Lines);
            }
            // Số liệu đã đổi sau lần chạy (so từng dòng bút toán, không chỉ tổng tiền). Giá thành: so chi phí, dở dang đầu vào của lần tính.
            var stale = run is not null && (job == "costing" ? await CostingStaleAsync(conn, tx, companyId, y, m)
                : sig is not null && (run.Sig is null ? fresh != run.Amount : sig != run.Sig));
            list.Add(new PeriodJobState(job, type, title, fresh, stale, run is not null, run?.VoucherNo, run?.RunAt));
        }
        await tx.RollbackAsync();
        return (locked, list, runs);
    }

    /// <summary>
    /// Tháng đã chạy nghiệp vụ trong khoảng [từ tháng, đến tháng] mà số liệu đã đổi sau lần chạy (so chữ ký bút toán như màn Thực hiện cuối kỳ) —
    /// vd tài sản thêm / sửa sau khi trích khấu hao. Chỉ đọc (rollback). Không áp cho giá thành.
    /// </summary>
    public async Task<List<DateTime>> StaleMonthsAsync(int companyId, string job, DateTime from, DateTime to)
    {
        JobOf(job);
        if (job == "costing") return [];
        await using var conn = await db.OpenAsync();
        return await StaleMonthsAsync(conn, companyId, job, from, to);
    }

    /// <summary>Như trên, trên kết nối người gọi đang giữ (chưa mở giao dịch) — không mở kết nối thứ hai.</summary>
    public async Task<List<DateTime>> StaleMonthsAsync(NpgsqlConnection conn, int companyId, string job, DateTime from, DateTime to)
    {
        JobOf(job);
        if (job == "costing") return [];
        await using var tx = await conn.BeginTransactionAsync();
        var runs = await conn.QueryAsync<(int Year, int Month, decimal Amount, string? Sig)>("""
            select year, month, amount, detail->>'sig' from period_jobs
            where company_id = @companyId and job = @job and make_date(year, month, 1) between date_trunc('month', @from::date) and @to::date
            order by year, month
            """, new { companyId, job, from, to }, tx);
        var stale = new List<DateTime>();
        foreach (var r in runs)
        {
            var p = await PreviewCore(conn, tx, companyId, job, r.Year, r.Month);
            if (r.Sig is null ? p.Total != r.Amount : Signature(p.Lines) != r.Sig) stale.Add(new DateTime(r.Year, r.Month, 1));
        }
        await tx.RollbackAsync();
        return stale;
    }

    public async Task<JobPreview> PreviewAsync(int companyId, string job, int y, int m)
    {
        CheckMonth(y, m);
        JobOf(job);
        if (job == "costing") throw new ErpException("Giá thành xem ở màn Tính giá thành.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var p = await PreviewCore(conn, tx, companyId, job, y, m);
        await tx.RollbackAsync();
        return p;
    }

    // ------------------------------------------------------------------ chạy / huỷ

    public async Task<object> RunAsync(int companyId, int userId, string job, int y, int m)
    {
        CheckMonth(y, m);
        var (_, type, title) = JobOf(job);
        if (job == "costing") throw new ErpException("Giá thành chạy ở màn Tính giá thành (cần nhập sản phẩm hoàn thành).");
        if (job == "retained" && m != 1) throw new ErpException("Kết chuyển lợi nhuận năm trước chỉ thực hiện ở tháng 01.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await Lock(conn, tx, companyId, job);
        await EnsureNoLaterRun(conn, tx, companyId, job, y, m);
        await RemoveRun(conn, tx, companyId, job, y, m);

        var p = await PreviewCore(conn, tx, companyId, job, y, m);
        long? voucherId = null;
        if (p.Lines.Count > 0)
        {
            var desc = job == "retained" ? $"Kết chuyển lợi nhuận chưa phân phối năm {y - 1} sang năm trước" : $"{title} tháng {m:00}/{y}";
            voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId,
                SystemVoucher(type, desc, job == "retained" ? new DateTime(y, 1, 1) : MonthEnd(y, m), p.Lines));
            if (job is "depreciation" or "allocation")
                await SaveDepreciationLines(conn, tx, companyId, job, y, m, voucherId.Value);
            // Doanh thu chưa thực hiện (143): ghi số phân bổ từng khoản theo chứng từ (huỷ / chạy lại xoá chứng từ → xoá theo).
            if (job == "deferred-revenue")
                foreach (var (r, amount) in await DeferredRevenueEndpoints.DueAsync(conn, tx, companyId, y, m))
                    await conn.ExecuteAsync("""
                        insert into deferred_revenue_lines(company_id, deferred_id, year, month, amount, voucher_id)
                        values (@companyId, @id, @y, @m, @amount, @voucherId)
                        """, new { companyId, id = r.Id, y, m, amount, voucherId }, tx);
            // Trích trước chiết khấu thương mại (157): ghi số trích từng thoả thuận × kỳ theo chứng từ (huỷ / chạy lại xoá chứng từ → xoá theo).
            if (job == "rebate-accrual")
            {
                var st = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
                foreach (var a in (await RebateEndpoints.AccrualAsync(conn, tx, companyId, y, m, [])).Where(a => a.Delta != 0))
                    await conn.ExecuteAsync("""
                        insert into rebate_accrual_lines(company_id, agreement_id, period_from, year, month, estimate, amount, debit_account, credit_account, voucher_id)
                        values (@companyId, @AgreementId, @PeriodFrom, @y, @m, @Estimate, @Delta, @debit, @credit, @voucherId)
                        """, new { companyId, a.AgreementId, a.PeriodFrom, y, m, a.Estimate, a.Delta, debit = st.RebateAccrualDebit, credit = st.RebateAccrualCredit, voucherId }, tx);
            }
            // Đánh giá tỷ giá, trích lãi vay ngoại tệ: dòng thuộc số dư ngoại tệ mang loại tiền (và nguyên tệ) trên sổ cái.
            if (p.Lines.Any(l => l.Currency is not null)) await TagLedgerCurrency(conn, tx, voucherId.Value, p.Lines);
        }
        await SaveRun(conn, tx, companyId, userId, job, y, m, voucherId, null, p.Total, new { lines = p.Lines.Count, notes = p.Notes, sig = Signature(p.Lines) });
        await Audit.WriteAsync(conn, tx, companyId, userId, "run", "period-end", voucherId, $"{job} {m:00}/{y} {p.Total:0}");
        await tx.CommitAsync();
        return new { voucher_id = voucherId, total = p.Total, lines = p.Lines.Count, notes = p.Notes };
    }

    public async Task UndoAsync(int companyId, int userId, string job, int y, int m)
    {
        CheckMonth(y, m);
        JobOf(job);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await Lock(conn, tx, companyId, job);
        await EnsureNoLaterRun(conn, tx, companyId, job, y, m);
        if (!await RemoveRun(conn, tx, companyId, job, y, m)) throw new ErpException("Tháng này chưa chạy nghiệp vụ đó.", 404);
        if (job == "costing") await CompletionReceipts.RestoreAsync(conn, tx, companyId, userId, y, m);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo", "period-end", null, $"{job} {m:00}/{y}");
        await tx.CommitAsync();
    }

    // ------------------------------------------------------------------ giá thành

    public async Task<object> CostingInfoAsync(int companyId, int y, int m)
    {
        CheckMonth(y, m);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var exclude = await RunVoucherIds(conn, tx, companyId, "costing", y, m);
        var info = await CostingBase(conn, tx, companyId, y, m, exclude);
        var byJob = await CostEntries(conn, tx, companyId, y, m, exclude);
        var jobs = (await conn.QueryAsync<(int Id, string Code, string Name)>(
            "select id, code, name from jobs where company_id = @companyId", new { companyId }, tx)).ToDictionary(j => j.Id);
        var run = await conn.QuerySingleOrDefaultAsync<CostingRun>("""
            select j.detail::text as "Detail", j.voucher_id as "GtId", v.voucher_no as "GtNo", v2.voucher_no as "NkNo", j.voucher2_id as "NkId",
                   j.voucher3_id as "ExcessId", v3.voucher_no as "ExcessNo" from period_jobs j
            left join vouchers v on v.id = j.voucher_id left join vouchers v2 on v2.id = j.voucher2_id left join vouchers v3 on v3.id = j.voucher3_id
            where j.company_id = @companyId and j.job = 'costing' and j.year = @y and j.month = @m
            """, new { companyId, y, m }, tx);
        // Các tháng sau đã tính giá thành: tính lại tháng này làm dở dang đầu kỳ các tháng đó đổi theo.
        var later = new List<object>();
        foreach (var x in await conn.QueryAsync<(int Year, int Month)>("""
            select year, month from period_jobs where company_id = @companyId and job = 'costing' and (year > @y or (year = @y and month > @m)) order by year, month limit 24
            """, new { companyId, y, m }, tx))
            later.Add(new { year = x.Year, month = x.Month, stale = await CostingStaleAsync(conn, tx, companyId, x.Year, x.Month) });
        var stale = run is not null && await CostingStaleAsync(conn, tx, companyId, y, m);
        var provisional = await CompletionReceipts.MonthAsync(conn, tx, companyId, y, m);
        var recovered = (await RecoveredAsync(conn, tx, companyId, y, m, exclude)).Sum(r => r.Amount);
        var excess = await ExcessInfoAsync(conn, tx, companyId, y, m);
        var ab = await AbnormalCostStore.SuggestAsync(conn, tx, companyId, y, m, byJob.Costs);
        var toll = (await TollStore.MonthAsync(conn, tx, companyId, y, m)).ToDictionary(t => t.JobId);
        var cogs = toll.Count == 0 ? [] : await CogsAccountsAsync(conn, tx, companyId);
        await tx.RollbackAsync();
        object Entry(CostEntry c) => new
        {
            account = c.Account, name = info.Names.GetValueOrDefault(c.Account) ?? "", job_id = c.JobId,
            job_code = c.JobId is int j && jobs.TryGetValue(j, out var jj) ? jj.Code : null, amount = c.Amount,
        };
        return new
        {
            year = y, month = m,
            // Thu hồi phụ phẩm, phế liệu trong tháng (266) đã ghi Có 154: cộng trả vào dở dang đầu kỳ, nêu riêng.
            wip_before = info.Wip154 + recovered, recovered, excess,
            // Nhân công, chi phí chung cố định trên mức bình thường (273).
            abnormal = new
            {
                labor_rate = ab.LaborRate, fixed_accounts = ab.Fixed, capacities = ab.Capacities,
                rows = ab.Rows.Select(r => new { kind = r.Kind, account = r.Account, name = info.Names.GetValueOrDefault(r.Account) ?? "", job_id = r.JobId, job_code = r.JobId is int jj && jobs.TryGetValue(jj, out var jr) ? jr.Code : null,
                    amount = r.Amount, suggest_amount = r.Suggest, basis = r.Basis }),
            },
            // Đơn nhận gia công (271): số đã giao trong tháng, làm xong chưa giao — gợi ý dở dang cuối kỳ.
            toll = new
            {
                accounts = cogs.Select(a => new { code = a.Code, name = a.Name }),
                jobs = toll.Values.Select(t => new { job_id = t.JobId, order_no = t.No, delivered = t.Delivered, waiting = t.Waiting, pending = t.Pending }),
            },
            costs = info.Costs.Select(c => new { account = c.Account, name = c.Name, amount = c.Amount }),
            total_cost = info.Costs.Sum(c => c.Amount),
            // Theo vụ việc: chi phí và dở dang 154 tách theo vụ việc (null = không vụ việc).
            cost_entries = byJob.Costs.Where(c => c.Amount != 0).Select(Entry),
            wip_entries = byJob.Wip.Where(c => c.Amount != 0).Select(Entry),
            run = run is CostingRun r ? new
            {
                detail = r.Detail is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(r.Detail),
                gt_voucher_id = r.GtId, gt_voucher_no = r.GtNo, excess_voucher_id = r.ExcessId, excess_voucher_no = r.ExcessNo, nk_voucher_no = r.NkNo, nk_voucher_id = r.NkId, stale,
            } : null,
            later,
            // Thành phẩm đã nhập kho khi báo hoàn thành (242): số phiếu, giá trị theo giá tạm tính.
            provisional = new
            {
                count = provisional.Count,
                amount = provisional.Sum(r => decimal.Round(r.Quantity * (r.Provisional ?? r.UnitCost), 0, MidpointRounding.AwayFromZero)),
            },
        };
    }

    /// <summary>Xem trước kết quả tính giá thành (không lưu): số trước khi chạy, kể cả khi tháng đã chạy.</summary>
    public async Task<object> PreviewCostingAsync(int companyId, CostingInput input)
    {
        CheckMonth(input.Year, input.Month);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var exclude = await RunVoucherIds(conn, tx, companyId, "costing", input.Year, input.Month);
        await CompletionReceipts.EnsurePostedAsync(conn, tx, companyId, input.Year, input.Month);
        var plan = await PlanCosting(conn, tx, companyId, input, exclude);
        await tx.RollbackAsync();
        return plan.Detail;
    }

    public async Task<object> RunCostingAsync(int companyId, int userId, CostingInput input)
    {
        CheckMonth(input.Year, input.Month);
        var (y, m) = (input.Year, input.Month);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await Lock(conn, tx, companyId, "costing");
        await CompletionReceipts.EnsurePostedAsync(conn, tx, companyId, y, m);
        // Serial thành phẩm của lượt cũ: kiểm chuỗi sau khi lập phiếu nhập mới (serial đã bán sau đó vẫn hợp lệ nếu lượt mới ghi lại).
        var oldSerials = await conn.QueryAsync<long>("""
            select m.serial_id from period_jobs j join trade_lines t on t.voucher_id = j.voucher2_id join trade_line_serials m on m.trade_line_id = t.id
            where j.company_id = @companyId and j.job = 'costing' and j.year = @y and j.month = @m
            """, new { companyId, y, m }, tx);
        // Phiếu kiểm tra chất lượng thành phẩm của lượt cũ (158): tách ra trước khi xoá phiếu nhập cũ, gắn lại vào dòng cùng mặt hàng / kho / số lượng
        // của phiếu nhập mới (giữ kết quả, kết luận, xử lý hàng không đạt).
        var oldNk = await conn.ExecuteScalarAsync<long?>(
            "select voucher2_id from period_jobs where company_id = @companyId and job = 'costing' and year = @y and month = @m", new { companyId, y, m }, tx);
        var qcDetached = oldNk is long onk ? await QcStore.DetachAsync(conn, tx, onk) : [];
        await RemoveRun(conn, tx, companyId, "costing", y, m, checkSerials: false);
        // Phiếu nhập theo lần báo hoàn thành (242) ghi Có 154 tạm tính: loại khỏi dở dang, sau đó lấy đơn giá thực tế.
        var receipts = await CompletionReceipts.MonthAsync(conn, tx, companyId, y, m);
        var plan = await PlanCosting(conn, tx, companyId, input, receipts.Select(r => r.VoucherId).ToArray());
        var repriced = await CompletionReceipts.ApplyAsync(conn, tx, companyId, userId, receipts, plan.Reprice);

        long? gtId = null, nkId = null;
        var genLines = plan.Pools.SelectMany(p => p.Lines).ToList();
        if (genLines.Count > 0)
            gtId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, SystemVoucher("GT", $"Kết chuyển chi phí sản xuất tháng {m:00}/{y}", MonthEnd(y, m), genLines));
        long? excessId = null;
        if (plan.Excess.Count + plan.Abnormal.Count > 0)
            excessId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, SystemVoucher("PK", $"{(plan.Abnormal.Count == 0 ? "Vật tư vượt mức bình thường" : "Chi phí trên mức bình thường")} không tính vào giá thành tháng {m:00}/{y}", MonthEnd(y, m),
                [.. plan.Excess.Select(x => new GenLine(x.DebitAccount, x.Account, x.Amount, x.Description, x.JobId)), .. plan.Abnormal.Select(x => new GenLine(x.DebitAccount, x.Account, x.Amount, x.Description, x.JobId))]));
        if (plan.NkLines.Count > 0)
            nkId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput(
                "NK", null, MonthEnd(y, m), null, null, null, null, null, $"Nhập kho thành phẩm hoàn thành tháng {m:00}/{y}", "154",
                null, null, null, null, null, 0, true, plan.NkLines));
        if (nkId is long newNk) await ApprovalEndpoints.AutoApproveSystemAsync(conn, tx, companyId, userId, newNk, $"phiếu do tính giá thành tháng {m:00}/{y} lập");

        var z = plan.Pools.Sum(p => p.Total - p.TransferOut);
        var runId = await SaveRun(conn, tx, companyId, userId, "costing", y, m, gtId, nkId, z, plan.Detail);
        if (excessId is not null) await conn.ExecuteAsync("update period_jobs set voucher3_id = @excessId where id = @runId", new { excessId, runId }, tx);
        foreach (var x in plan.Excess)
            await conn.ExecuteAsync("""
                insert into costing_excess(period_job_id, company_id, year, month, order_id, material_id, account, job_id, quantity, amount, reason)
                values (@runId, @companyId, @y, @m, @OrderId, @MaterialId, @Account, @JobId, @Quantity, @Amount, @Reason)
                """, new { runId, companyId, y, m, x.OrderId, x.MaterialId, x.Account, x.JobId, x.Quantity, x.Amount, x.Reason }, tx);
        foreach (var x in plan.Abnormal)
            await conn.ExecuteAsync("""
                insert into costing_abnormal(period_job_id, company_id, year, month, kind, account, job_id, amount, reason) values (@runId, @companyId, @y, @m, @Kind, @Account, @JobId, @Amount, @Reason)
                """, new { runId, companyId, y, m, x.Kind, x.Account, x.JobId, x.Amount, x.Reason }, tx);
        // Phiếu nhập thành phẩm đã gắn với lượt tính giá thành → lập phiếu kiểm (thành phẩm nhập từ sản xuất), gắn lại phiếu kiểm cũ.
        if (nkId is long nnk) await QcStore.SyncAsync(conn, tx, companyId, nnk, true);
        await QcStore.ReattachAsync(conn, tx, qcDetached, nkId);
        if (nkId is long nnk2) await TradeService.EnsureNoNegativeStock(conn, tx, companyId,
            await conn.QueryAsync<(int, int)>("select distinct item_id, warehouse_id from stock_entries where voucher_id = @nnk2", new { nnk2 }, tx));
        await SerialStore.EnsureAsync(conn, tx, companyId, nkId, oldSerials);
        foreach (var (jobId, sp) in plan.Elements)
            for (var e = 0; e < CostElements.Keys.Length; e++)
                await conn.ExecuteAsync("""
                    insert into costing_elements(period_job_id, company_id, year, month, job_id, element, wip_open, cost, transfer_in, wip_close, product_cost, recovered)
                    values (@runId, @companyId, @y, @m, @jobId, @el, @open, @cost, @tin, @close, @product, @rec)
                    """, new { runId, companyId, y, m, jobId, el = CostElements.Keys[e], open = sp.Open[e], cost = sp.Cost[e],
                        tin = e == 0 ? sp.TransferIn : 0, rec = e == 0 ? sp.Recovered : 0, close = sp.Close[e], product = sp.Product[e] }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "run", "period-end", gtId,
            $"costing {m:00}/{y} {z:0}{(plan.Excess.Count > 0 ? $", vật tư vượt mức {plan.Excess.Sum(x => x.Amount):0} ghi 632" : "")}{(plan.Abnormal.Count > 0 ? $", nhân công, chi phí chung vượt mức {plan.Abnormal.Sum(x => x.Amount):0} ghi 632" : "")}{(receipts.Count > 0 ? $", {receipts.Count} phiếu nhập khi báo hoàn thành lấy giá thực tế" : "")}");
        await tx.CommitAsync();
        // Đơn giá nhập trong tháng đổi: hàng đã bán / giao theo giá tạm tính lấy lại giá vốn. Lỗi ở bước này (đang có người tính giá…) không huỷ kết quả tính
        // giá thành — dấu "cần tính lại giá xuất kho" vẫn còn.
        string? warning = null;
        if (repriced > 0)
        {
            await conn.CloseAsync();
            try { await trade.RecalcCostAsync(companyId, userId, new DateTime(y, m, 1), MonthEnd(y, m)); }
            catch (ErpException e)
            {
                warning = $"Đã tính giá thành nhưng chưa tính lại được giá vốn hàng đã xuất trong tháng: {e.Message} Chạy Tính giá xuất kho tháng {m:00}/{y}.";
            }
        }
        return new { total = z, gt_voucher_id = gtId, nk_voucher_id = nkId, excess_voucher_id = excessId, repriced, warning };
    }

    private sealed record CompletionLot(string? LotNo, DateTime? ExpiryDate, decimal Quantity, int ItemId, DateTime Date);

    /// <param name="Reprice">Đơn giá thực tế cho phiếu nhập đã lập khi báo hoàn thành (242) — không nằm trong NkLines.</param>
    private sealed record CostingPlan(List<CostPoolResult> Pools, List<TradeLineInput> NkLines, object Detail, List<(int? JobId, ElementSplit Split)> Elements,
        List<CompletionReceipts.Price> Reprice, List<ExcessLine> Excess, List<AbnormalCostStore.Line> Abnormal);

    /// <summary>Dòng ghi Nợ 632 / Có 621 của vật tư vượt mức (266).</summary>
    private sealed record ExcessLine(int? OrderId, int MaterialId, string DebitAccount, string Account, int? JobId, decimal Quantity, decimal Amount, string Reason, string Description);

    /// <summary>
    /// Dòng sổ cái (bí danh e) là thu hồi phụ phẩm, phế liệu (266): phiếu nhập kho đánh dấu thu hồi, hoặc bán ngay không qua kho (Nợ 111, 112, 131 / Có 154);
    /// bồi thường sản phẩm hỏng không sửa chữa được (282): Nợ 1388, 334 / Có 154 — giảm chi phí sản xuất như thu hồi.
    /// </summary>
    internal const string RecoverySql = """
        (e.account like '154%' and (exists(select 1 from vouchers rv where rv.id = e.voucher_id and rv.recovery)
         or (e.credit <> 0 and e.voucher_type not in ('GT', 'KC') and e.contra_account ~ '^(111|112|131|1388|334)')))
        """;

    /// <summary>Thu hồi phụ phẩm, phế liệu đã ghi Có 154 trong tháng theo vụ việc (số dương).</summary>
    private static async Task<List<CostEntry>> RecoveredAsync(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m, long[] exclude)
        => (await conn.QueryAsync<(string Account, int? JobId, decimal Amount)>($"""
            select e.account, e.job_id, sum(e.credit - e.debit) from ledger_entries e
            where e.company_id = @companyId and e.posting_date between @from::date and @end::date and not (e.voucher_id = any(@exclude)) and {RecoverySql}
              and not exists(select 1 from vouchers sv where sv.id = e.voucher_id and sv.subcontract_order_id is not null)
            group by 1, 2 having sum(e.credit - e.debit) <> 0
            """, new { companyId, from = new DateTime(y, m, 1), end = MonthEnd(y, m), exclude }, tx)).Select(x => new CostEntry(x.Account, x.JobId, x.Amount)).ToList();

    /// <summary>Vật tư đã ghi Nợ 621 trong tháng theo lệnh sản xuất, vật tư, TK, vụ việc: phiếu xuất kho trừ phiếu nhập lại.</summary>
    private static async Task<List<MaterialCost>> MaterialCostsAsync(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m)
        => (await conn.QueryAsync<MaterialCost>("""
            select v.production_order_id as "OrderId", t.item_id as "MaterialId", v.header_account as "Account", t.job_id as "JobId",
                   sum(case when v.voucher_type = 'XK' then t.quantity else -t.quantity end) as "Quantity", sum(case when v.voucher_type = 'XK' then t.cost_amount else -t.amount end) as "Amount"
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('XK', 'NK') and v.header_account like '621%' and v.posting_date between @from::date and @end::date
            group by 1, 2, 3, 4 having sum(case when v.voucher_type = 'XK' then t.quantity else -t.quantity end) > 0
            """, new { companyId, from = new DateTime(y, m, 1), end = MonthEnd(y, m) }, tx)).ToList();

    /// <summary>
    /// Vật tư vượt mức bình thường (266): mọi vật tư xuất trong tháng kèm SL, tiền gợi ý (đơn vị chưa khai mức vượt thì không gợi ý). Gợi ý theo từng lệnh sản xuất,
    /// so luỹ kế đến cuối tháng với định mức của lệnh, trừ phần các tháng trước đã ghi 632. carried: phần vượt đã kết chuyển vào giá thành tháng trước, không còn trên 621.
    /// </summary>
    private static async Task<object> ExcessInfoAsync(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m)
    {
        var (from, end) = (new DateTime(y, m, 1), MonthEnd(y, m));
        var rate = await conn.ExecuteScalarAsync<decimal?>("select material_excess_rate from company_settings where company_id = @companyId", new { companyId }, tx);
        var costs = await MaterialCostsAsync(conn, tx, companyId, y, m);
        var suggest = new Dictionary<MaterialCost, (decimal Quantity, decimal Amount)>();
        var carried = new List<(int OrderId, int MaterialId, decimal Quantity)>();
        if (rate is decimal r)
        {
            // Lệnh có xuất vật tư hoặc báo hoàn thành trong tháng.
            var ids = costs.Select(c => c.OrderId).OfType<int>().Concat(await conn.QueryAsync<int>("""
                select distinct c.order_id from production_completions c join production_orders o on o.id = c.order_id where o.company_id = @companyId and c.completion_date between @from::date and @end::date
                """, new { companyId, from, end }, tx)).Distinct().ToArray();
            var lines = (await conn.QueryAsync<(int OrderId, int LineId, int ItemId, decimal Planned, decimal Completed, bool Closed)>("""
                select l.order_id, l.id, l.item_id, l.quantity, coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id and c.completion_date <= @end::date), 0),
                       o.status = 'done' and not exists(select 1 from production_completions c where c.order_id = o.id and c.completion_date > @end::date)
                from production_order_lines l join production_orders o on o.id = l.order_id where l.order_id = any(@ids)
                """, new { ids, end }, tx)).ToLookup(l => l.OrderId);
            var orders = await ProductionOrderEndpoints.LoadMaterialsAsync(conn, tx, ids.ToDictionary(id => id, id => lines[id].Select(l => new OrderLineQty(l.LineId, l.ItemId, l.Planned, l.Completed)).ToList()), end);
            var prior = (await conn.QueryAsync<(int OrderId, int MaterialId, decimal Quantity)>("""
                select order_id, material_id, sum(quantity) from costing_excess where company_id = @companyId and order_id = any(@ids) and (year < @y or (year = @y and month < @m)) group by 1, 2
                """, new { companyId, ids, y, m }, tx)).ToLookup(x => x.OrderId);
            foreach (var id in ids)
            {
                var o = orders[id];
                var finished = lines[id].All(l => l.Closed || l.Completed >= l.Planned);
                // Phần tháng trước đã ghi 632 bằng vật tư thay: quy về vật tư chính.
                decimal Prior(int material) => prior[id].Sum(p => p.MaterialId == material ? p.Quantity
                    : o.Replacements.ContainsKey((material, p.MaterialId)) ? p.Quantity / o.Substitutes.First(s => s.MaterialId == material && s.SubstituteId == p.MaterialId).Factor : 0);
                foreach (var mat in o.Materials)
                {
                    var over = MaterialExcess.Over(mat, finished, r) - Prior(mat.MaterialId);
                    if (over <= 0) continue;
                    var sources = costs.Where(c => c.OrderId == id && c.MaterialId == mat.MaterialId).Select(c => new ExcessSource(c, 1, c.Quantity))
                        .Concat(o.Replacements.Where(x => x.Key.MaterialId == mat.MaterialId).SelectMany(x => costs.Where(c => c.OrderId == id && c.MaterialId == x.Key.SubstituteId)
                            .Select(c => new ExcessSource(c, o.Substitutes.First(s => s.MaterialId == mat.MaterialId && s.SubstituteId == x.Key.SubstituteId).Factor, x.Value))));
                    var (rows, left) = MaterialExcess.Spread(over, sources);
                    foreach (var x in rows)
                    {
                        var had = suggest.GetValueOrDefault(x.Cost);
                        suggest[x.Cost] = (Math.Min(x.Cost.Quantity, had.Quantity + x.Quantity), Math.Min(x.Cost.Amount, had.Amount + x.Amount));
                    }
                    if (left > 0) carried.Add((id, mat.MaterialId, left));
                }
            }
        }
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)",
            new { ids = costs.Select(c => c.MaterialId).Concat(carried.Select(c => c.MaterialId)).Distinct().ToArray() }, tx)).ToDictionary(x => x.Id);
        var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from production_orders where id = any(@ids)",
            new { ids = costs.Select(c => c.OrderId).OfType<int>().Concat(carried.Select(c => c.OrderId)).Distinct().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Code);
        var jobs = (await conn.QueryAsync<(int Id, string Code)>("select id, code from jobs where id = any(@ids)", new { ids = costs.Select(c => c.JobId).OfType<int>().Distinct().ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.Code);
        return new
        {
            rate,
            accounts = (await CogsAccountsAsync(conn, tx, companyId)).Select(a => new { code = a.Code, name = a.Name }),
            rows = costs.Select(c => new
            {
                order_id = c.OrderId, order_code = c.OrderId is int o ? codes[o] : null, material_id = c.MaterialId, item_code = items[c.MaterialId].Code, item_name = items[c.MaterialId].Name,
                unit = items[c.MaterialId].Unit, account = c.Account, job_id = c.JobId, job_code = c.JobId is int j ? jobs[j] : null, quantity = c.Quantity, amount = c.Amount,
                suggest_quantity = suggest.GetValueOrDefault(c).Quantity, suggest_amount = suggest.GetValueOrDefault(c).Amount,
            }).OrderBy(x => x.order_code ?? "~", StringComparer.Ordinal).ThenBy(x => x.item_code, StringComparer.Ordinal),
            carried = carried.Select(c => new { order_code = codes[c.OrderId], item_code = items[c.MaterialId].Code, item_name = items[c.MaterialId].Name, unit = items[c.MaterialId].Unit, quantity = c.Quantity }),
        };
    }

    /// <summary>TK 632 chi tiết đang dùng.</summary>
    private static async Task<List<AccountInfo>> CogsAccountsAsync(IDbConnection conn, IDbTransaction tx, int companyId)
        => (await VoucherService.LoadAccounts(conn, tx, companyId)).Values.Where(a => a.Code.StartsWith("632", StringComparison.Ordinal) && a.IsDetail && a.IsActive)
            .OrderBy(a => a.Code, StringComparer.Ordinal).ToList();

    /// <summary>Kiểm số vật tư vượt mức kế toán nhập: đúng vật tư đã xuất trong tháng, không quá tiền đã xuất và số còn trên TK 621, phải có lý do.</summary>
    private static async Task<List<ExcessLine>> ExcessLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, CostingInput input, List<CostEntry> costs)
    {
        var given = (input.Excess ?? []).Where(x => x.Amount != 0).ToList();
        if (given.Count == 0) return [];
        var accounts = (await CogsAccountsAsync(conn, tx, companyId)).Select(a => a.Code).ToList();
        var debit = string.IsNullOrWhiteSpace(input.ExcessAccount) ? accounts.Count == 1 ? accounts[0] : throw new ErpException("Chọn TK 632 để ghi vật tư vượt mức.") : input.ExcessAccount.Trim();
        if (!accounts.Contains(debit)) throw new ErpException($"TK {debit} không phải TK 632 chi tiết đang dùng.");
        var issued = (await MaterialCostsAsync(conn, tx, companyId, input.Year, input.Month)).ToDictionary(c => (c.OrderId, c.MaterialId, c.Account, c.JobId));
        var names = (await conn.QueryAsync<(int Id, string Code)>("select id, code from items where company_id = @companyId and id = any(@ids)", new { companyId, ids = given.Select(x => x.MaterialId).Distinct().ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.Code);
        var orders = (await conn.QueryAsync<(int Id, string Code)>("select id, code from production_orders where company_id = @companyId and id = any(@ids)", new { companyId, ids = given.Select(x => x.OrderId).OfType<int>().Distinct().ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.Code);
        var result = new List<ExcessLine>();
        foreach (var g in given)
        {
            var code = names.GetValueOrDefault(g.MaterialId) ?? throw new ErpException("Vật tư vượt mức không thuộc đơn vị đang làm việc.");
            var label = code + (g.OrderId is int o && orders.TryGetValue(o, out var oc) ? $" lệnh {oc}" : "");
            if (!issued.TryGetValue((g.OrderId, g.MaterialId, g.Account, g.JobId), out var cost)) throw new ErpException($"Vật tư vượt mức {label}: không có số xuất vào TK {g.Account} trong tháng. Tải lại màn rồi nhập lại.");
            if (result.Any(x => (x.OrderId, x.MaterialId, x.Account, x.JobId) == (g.OrderId, g.MaterialId, g.Account, g.JobId))) throw new ErpException($"Vật tư vượt mức {label} nhập hai lần.");
            if (g.Amount < 0 || decimal.Round(g.Amount, 0) != g.Amount) throw new ErpException($"Vật tư vượt mức {label}: số tiền là số nguyên, không âm.");
            if (g.Amount > cost.Amount) throw new ErpException($"Vật tư vượt mức {label}: số tiền lớn hơn giá trị đã xuất trong tháng ({FinancialReports.Fmt(cost.Amount)}).");
            var reason = string.IsNullOrWhiteSpace(g.Reason) ? throw new ErpException($"Vật tư vượt mức {label}: nhập lý do.") : g.Reason.Trim();
            if (reason.Length > 500) throw new ErpException($"Vật tư vượt mức {label}: lý do tối đa 500 ký tự.");
            result.Add(new(g.OrderId, g.MaterialId, debit, g.Account, g.JobId, decimal.Round(cost.Quantity * g.Amount / cost.Amount, 3), g.Amount, reason, $"Vật tư vượt mức bình thường {label}: {reason}"));
        }
        foreach (var g in result.GroupBy(x => (x.Account, x.JobId)))
            if (g.Sum(x => x.Amount) is var sum && sum > costs.Where(c => c.Account == g.Key.Account && c.JobId == g.Key.JobId).Sum(c => c.Amount))
                throw new ErpException($"Vật tư vượt mức {FinancialReports.Fmt(sum)} lớn hơn số còn trên TK {g.Key.Account}: chi phí đã được kết chuyển hoặc ghi giảm bằng chứng từ khác.");
        return result;
    }

    /// <summary>
    /// Tính giá thành: tập hợp chi phí (giản đơn hoặc theo vụ việc), đánh giá dở dang, phân bổ cho thành phẩm theo hệ số
    /// hoặc giá thành định mức. Dùng chung cho xem trước và chạy.
    /// </summary>
    private static async Task<CostingPlan> PlanCosting(IDbConnection conn, IDbTransaction tx, int companyId, CostingInput input, long[] exclude)
    {
        var (y, m) = (input.Year, input.Month);
        var mode = input.Mode ?? "simple";
        if (mode is not ("simple" or "job" or "step")) throw new ErpException("Cách tính giá thành phải là giản đơn, theo vụ việc hoặc phân bước.");
        var byJob = mode != "simple";
        if (!byJob && await PlantStore.ContextAsync(conn, tx, companyId) is { Costing: true } plantCtx && plantCtx.Plants.Count(p => p.IsActive) > 1)
            throw new ErpException("Đơn vị tính giá thành riêng từng nhà máy. Chọn cách tính Theo vụ việc, mỗi nhà máy một vụ việc; muốn tính gộp thì đổi ở màn Nhà máy.");
        var steps = mode == "step";
        var alloc = input.AllocMethod ?? "coefficient";
        if (alloc is not ("coefficient" or "norm")) throw new ErpException("Cách phân bổ giá thành phải là theo hệ số hoặc theo định mức.");
        var wipMethod = input.WipMethod ?? "manual";
        var basis = input.SharedBasis ?? "direct";

        var entries = await CostEntries(conn, tx, companyId, y, m, exclude);
        var jobs = (await conn.QueryAsync<(int Id, string Code, string Name)>(
            "select id, code, name from jobs where company_id = @companyId", new { companyId }, tx)).ToDictionary(j => j.Id);
        var groups = mode == "simple"
            ? [new CostingPool(0, input.WipClosing, input.WipQuantity, input.Products ?? [])]
            : input.Pools ?? [];
        // Giá thành định mức để trống → lấy theo danh mục giá thành định mức / kế hoạch còn hiệu lực cuối tháng (134).
        var norms = StandardCosts.Effective(await conn.QueryAsync<StandardCost>("""
            select item_id as "ItemId", effective_from::timestamp as "EffectiveFrom", material as "Material", labor as "Labor", machine as "Machine",
                   overhead as "Overhead"
            from standard_costs where company_id = @companyId
            """, new { companyId }, tx), new DateTime(y, m, 1).AddMonths(1).AddDays(-1));
        groups = groups.Select(g => g with
        {
            Products = (g.Products ?? []).Select(p => (p.NormCost ?? 0) > 0 || !norms.TryGetValue(p.ItemId, out var n) ? p : p with { NormCost = n.Total }).ToList(),
        }).ToList();
        if (byJob)
        {
            if (groups.Count == 0) throw new ErpException(steps ? "Chưa khai các bước (vụ việc) để tính giá thành phân bước." : "Chưa chọn vụ việc để tính giá thành.");
            foreach (var g in groups)
                if (!jobs.ContainsKey(g.JobId)) throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        }

        decimal Units(CostingProduct p) => alloc == "norm" ? p.Quantity : p.Quantity * (p.Coefficient ?? 1m);
        bool IsLast(int i) => i == groups.Count - 1;
        // Đơn nhận gia công (271): vụ việc của đơn không nhập kho thành phẩm, giá thành kết chuyển thẳng vào giá vốn.
        var tolls = await TollStore.JobsAsync(conn, tx, companyId);
        var touched = entries.Costs.Concat(entries.Wip).Where(c => c.Amount != 0 && c.JobId is int j && tolls.ContainsKey(j)).Select(c => c.JobId!.Value).Distinct().ToList();
        if (touched.Count > 0 && mode != "job") throw new ErpException($"Tháng có chi phí của đơn nhận gia công {string.Join(", ", touched.Select(j => tolls[j].No))}. Chọn cách tính Theo vụ việc.");
        if (byJob && touched.FirstOrDefault(j => groups.All(g => g.JobId != j)) is > 0 and var absent) throw new ErpException($"Chưa chọn vụ việc của đơn nhận gia công {tolls[absent].No}: để ngoài thì chi phí của đơn bị chia cho vụ việc khác.");
        bool IsToll(int i) => byJob && tolls.ContainsKey(groups[i].JobId);
        if (groups.Where((g, i) => IsToll(i) && (g.Products ?? []).Any(p => p.Quantity > 0)).FirstOrDefault() is { } wrong) throw new ErpException($"Đơn nhận gia công {tolls[wrong.JobId].No}: sản phẩm là hàng của khách, không nhập kho. Bỏ dòng thành phẩm.");
        var tollMonth = tolls.Count == 0 ? [] : (await TollStore.MonthAsync(conn, tx, companyId, y, m)).ToDictionary(t => t.JobId);
        string? tollAccount = null;
        if (groups.Where((_, i) => IsToll(i)).Any())
        {
            var cogs = (await CogsAccountsAsync(conn, tx, companyId)).Select(a => a.Code).ToList();
            tollAccount = string.IsNullOrWhiteSpace(input.TollAccount) ? cogs.Count == 1 ? cogs[0] : throw new ErpException("Chọn TK 632 để ghi giá vốn gia công.") : input.TollAccount.Trim();
            if (!cogs.Contains(tollAccount)) throw new ErpException($"TK {tollAccount} không phải TK 632 chi tiết đang dùng.");
        }
        var specs = groups.Select((g, i) => new CostPoolSpec(byJob ? g.JobId : null, wipMethod, g.WipClosing, g.WipQuantity ?? 0,
            IsToll(i) ? tollMonth.GetValueOrDefault(g.JobId).Delivered : steps && !IsLast(i) ? g.OutputQuantity ?? 0 : (g.Products ?? []).Where(p => p.Quantity > 0).Sum(Units),
            byJob ? jobs[g.JobId].Code : null)).ToList();
        // Giờ công / giờ máy thực tế báo cáo công đoạn trong tháng theo vụ việc của lệnh sản xuất (162) — căn cứ phân bổ chi phí chung theo giờ.
        var hours = (await conn.QueryAsync<(int JobId, decimal Labor, decimal Machine)>("""
            select o.job_id, sum(r.labor_hours), sum(r.machine_hours)
            from production_operation_reports r join production_orders o on o.id = r.order_id
            where o.company_id = @companyId and o.job_id is not null and r.report_date between @from::date and @to::date
            group by o.job_id
            """, new { companyId, from = new DateTime(y, m, 1), to = new DateTime(y, m, 1).AddMonths(1).AddDays(-1) }, tx))
            .ToDictionary(x => x.JobId, x => (x.Labor, x.Machine));
        // Vật tư vượt mức (266) ghi 632, không vào giá thành. Chữ ký số liệu đầu vào vẫn tính trên số gốc.
        var excess = await ExcessLinesAsync(conn, tx, companyId, input, entries.Costs);
        var abnormal = await AbnormalCostStore.LinesAsync(conn, tx, companyId, input.Abnormal, entries.Costs, input.ExcessAccount);
        var net = entries.Costs.Concat(excess.Select(x => new CostEntry(x.Account, x.JobId, -x.Amount))).Concat(abnormal.Select(x => new CostEntry(x.Account, x.JobId, -x.Amount))).GroupBy(c => (c.Account, c.JobId)).Select(g => new CostEntry(g.Key.Account, g.Key.JobId, g.Sum(c => c.Amount))).ToList();
        var recovered = await RecoveredAsync(conn, tx, companyId, y, m, exclude);
        var pools = PeriodEndRules.CostPools(net, entries.Wip, specs, byJob, basis, steps, hours, recovered, byJob ? await PlantStore.CostScopeAsync(conn, tx, companyId) : null,
            byJob ? await ShopHoursAsync(conn, tx, companyId, y, m) : null);
        // Khoản mục (110): dở dang đầu kỳ theo tỷ lệ dở dang cuối kỳ của lần tính giá thành gần nhất trước tháng này.
        var prevClose = (await conn.QueryAsync<(int? JobId, string Element, decimal WipClose)>("""
            select job_id, element, wip_close from costing_elements
            where period_job_id = (select id from period_jobs where company_id = @companyId and job = 'costing' and (year < @y or (year = @y and month < @m))
                                   order by year desc, month desc limit 1)
            """, new { companyId, y, m }, tx)).ToList();
        // Chưa có lần tính trước cho đối tượng: chia theo khoản mục của dở dang đầu kỳ đã khai báo (128).
        var openEl = (await conn.QueryAsync<(int? JobId, decimal M, decimal L, decimal Mc, decimal O)>(
            "select job_id, material, labor, machine, overhead from wip_openings where company_id = @companyId", new { companyId }, tx)).ToList();
        decimal[] PrevOf(int? jobId)
        {
            var prev = CostElements.Keys.Select(k => prevClose.Where(p => p.Element == k && (!byJob || p.JobId == jobId)).Sum(p => p.WipClose)).ToArray();
            if (prev.Sum() > 0) return prev;
            var o = openEl.Where(x => !byJob || x.JobId == jobId).ToList();
            return [o.Sum(x => x.M), o.Sum(x => x.L), o.Sum(x => x.Mc), o.Sum(x => x.O)];
        }
        var splits = pools.Select(r => (r.JobId, Split: CostElements.Split(CostElements.Opening(PrevOf(r.JobId), r.WipOpen),
            r.ElementCost ?? new decimal[CostElements.Keys.Length], r.TransferIn, r.WipClosing, wipMethod, r.Recovered))).ToList();

        var nk = new List<TradeLineInput>();
        var receipts = (await CompletionReceipts.MonthAsync(conn, tx, companyId, y, m)).ToDictionary(r => r.CompletionId);
        var reprice = new List<CompletionReceipts.Price>();
        var detailPools = new List<object>();
        var allRows = new List<object>();
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var r = pools[i];
            var label = byJob ? $"{(steps ? $"Bước {i + 1}" : "Vụ việc")} {jobs[g.JobId].Code}: " : "";
            var products = steps && !IsLast(i) ? [] : g.Products ?? [];
            if (IsToll(i))
            {
                var mt = tollMonth.GetValueOrDefault(g.JobId);
                if (r.Total > 0 && mt.Delivered <= 0 && mt.Pending) throw new ErpException($"{label}tháng này chưa giao sản phẩm gia công. Ghi toàn bộ {FinancialReports.Fmt(r.Total + r.WipClosing)} vào dở dang cuối kỳ.");
                if (r.Total > 0) r.Lines.Add(new GenLine(tollAccount!, "154", r.Total, $"Giá vốn gia công đơn {tolls[g.JobId].No}", g.JobId));
            }
            else if (r.Total > 0 && r.TransferOut == 0 && products.Count == 0) throw new ErpException($"{label}chưa nhập sản phẩm hoàn thành để nhận giá thành.");
            var rows = new List<object>();
            if (r.Total > 0 && r.TransferOut == 0 && !IsToll(i))
            {
                if (alloc == "norm" && products.Any(p => (p.NormCost ?? 0) <= 0))
                    throw new ErpException($"{label}phân bổ theo định mức cần giá thành định mức của từng sản phẩm.");
                var amounts = PeriodEndRules.Allocate(r.Total,
                    products.Select(p => (p.Quantity, alloc == "norm" ? p.NormCost!.Value : p.Coefficient ?? 1m)).ToList());
                for (var k = 0; k < products.Count; k++)
                {
                    var p = products[k];
                    var price = decimal.Round(amounts[k] / p.Quantity, 2, MidpointRounding.AwayFromZero);
                    var serials = SerialRules.Normalize($"{(label == "" ? "Thành phẩm" : label + "thành phẩm")} dòng {k + 1}", p.Serials);
                    var lot = p.CompletionId is int cid
                        ? await conn.QuerySingleOrDefaultAsync<CompletionLot>("""
                            select c.lot_no as "LotNo", c.expiry_date::timestamp as "ExpiryDate", c.quantity as "Quantity", l.item_id as "ItemId",
                                   c.completion_date::timestamp as "Date"
                            from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id
                            where c.id = @cid and o.company_id = @companyId
                            """, new { cid, companyId }, tx) ?? throw new ErpException($"{label}thành phẩm dòng {k + 1}: không tìm thấy lần báo hoàn thành.")
                        : null;
                    if (lot is not null && (lot.ItemId != p.ItemId || lot.Quantity != p.Quantity || lot.Date.Year != y || lot.Date.Month != m))
                        throw new ErpException($"{label}thành phẩm dòng {k + 1}: mặt hàng / số lượng / tháng khác lần báo hoàn thành — lấy lại SL từ lệnh sản xuất.");
                    var own = p.CompletionId is int pc ? receipts.GetValueOrDefault(pc) : null;
                    if (own is not null)
                    {
                        if (reprice.Any(x => x.CompletionId == own.CompletionId))
                            throw new ErpException($"{label}thành phẩm dòng {k + 1}: lần báo hoàn thành đã có ở dòng khác.");
                        if (byJob && own.JobId != r.JobId)
                            throw new ErpException($"{label}thành phẩm dòng {k + 1}: lệnh {own.OrderCode} thuộc vụ việc khác — bấm Lấy SL hoàn thành từ lệnh sản xuất.");
                        if (price <= 0) throw new ErpException($"{label}thành phẩm dòng {k + 1}: giá thành bằng 0 — kiểm tra hệ số / định mức.");
                        reprice.Add(new CompletionReceipts.Price(own.CompletionId, price, r.JobId));
                    }
                    else nk.Add(new TradeLineInput(p.ItemId, p.WarehouseId, null, null, p.Quantity, price, null, null, null, null, r.JobId, null, BinId: p.BinId,
                        Serials: serials.Count > 0 ? serials : null, CompletionId: p.CompletionId,
                        LotNo: string.IsNullOrWhiteSpace(p.LotNo) ? lot?.LotNo : p.LotNo.Trim(), ExpiryDate: p.ExpiryDate ?? lot?.ExpiryDate));
                    rows.Add(new { job_id = r.JobId, item_id = p.ItemId, warehouse_id = p.WarehouseId, bin_id = p.BinId, quantity = p.Quantity, coefficient = p.Coefficient ?? 1m,
                        norm_cost = p.NormCost, amount = amounts[k], unit_cost = price, serials, completion_id = p.CompletionId,
                        receipt_no = own?.VoucherNo, provisional_cost = own?.Provisional,
                        lot_no = string.IsNullOrWhiteSpace(p.LotNo) ? lot?.LotNo : p.LotNo.Trim(), expiry_date = p.ExpiryDate ?? lot?.ExpiryDate });
                }
            }
            allRows.AddRange(rows);
            detailPools.Add(new
            {
                job_id = r.JobId, job_code = r.JobId is int jid ? jobs[jid].Code : null, job_name = r.JobId is int jn ? jobs[jn].Name : null,
                wip_before = r.WipOpen, direct_cost = r.Direct, shared_cost = r.Shared, material = r.Material,
                wip_quantity = g.WipQuantity, wip_closing = r.WipClosing, total = r.Total, products = rows, toll_order_no = IsToll(i) ? tolls[g.JobId].No : null,
                // Gợi ý dở dang của đơn gia công: phần chi phí của sản phẩm làm xong chưa giao.
                wip_suggested = IsToll(i) ? TollRules.WipForUndelivered(r.Total + r.WipClosing, tollMonth.GetValueOrDefault(g.JobId).Delivered, tollMonth.GetValueOrDefault(g.JobId).Waiting) : (decimal?)null,
                transfer_in = r.TransferIn, transfer_out = r.TransferOut, output_quantity = g.OutputQuantity, recovered = r.Recovered,
                elements = CostElements.Keys.Select((k, e) => new
                {
                    element = k, wip_open = splits[i].Split.Open[e], cost = splits[i].Split.Cost[e], wip_close = splits[i].Split.Close[e],
                    product_cost = splits[i].Split.Product[e], recovered = e == 0 ? splits[i].Split.Recovered : 0,
                }).ToArray(),
            });
        }
        // Mọi phiếu nhập theo giá tạm tính của tháng phải nhận giá thực tế — thiếu thì TK 154 còn số tạm tính.
        var missing = receipts.Values.Where(r => reprice.All(x => x.CompletionId != r.CompletionId)).ToList();
        if (missing.Count > 0)
            throw new ErpException($"Còn {missing.Count} lần báo hoàn thành đã nhập kho theo giá tạm tính chưa nhận giá thành: "
                + string.Join(", ", missing.Take(5).Select(r => $"{r.ItemCode} {r.Quantity:0.###} ({r.VoucherNo}, lệnh {r.OrderCode})")) + (missing.Count > 5 ? "…" : "")
                + (pools.Sum(p => p.Total) > 0 ? " — bấm Lấy SL hoàn thành từ lệnh sản xuất; tính theo vụ việc thì lệnh phải gắn vụ việc."
                    : " — tháng này chưa có chi phí sản xuất để tính giá thành."));
        var totalCost = pools.Sum(p => p.Direct + p.Shared);
        var detail = new
        {
            mode, alloc_method = alloc, wip_method = wipMethod, shared_basis = basis,
            hours = byJob && basis.EndsWith("hours", StringComparison.Ordinal)
                ? groups.Select(g => new { job_id = g.JobId, labor_hours = hours.GetValueOrDefault(g.JobId).Labor, machine_hours = hours.GetValueOrDefault(g.JobId).Machine }).ToArray()
                : null,
            wip_before = pools.Sum(p => p.WipOpen), total_cost = totalCost, wip_closing = pools.Sum(p => p.WipClosing),
            total = pools.Sum(p => p.Total - p.TransferOut),
            recovered = pools.Sum(p => p.Recovered),
            // Thu hồi của vụ việc không tính (hoặc không ghi vụ việc) không trừ được vào giá thành nào.
            recovered_unassigned = byJob ? recovered.Where(x => x.JobId is null || !groups.Any(g => g.JobId == x.JobId)).Sum(x => x.Amount) : 0,
            toll_account = tollAccount,
            excess_total = excess.Sum(x => x.Amount), excess_account = excess.FirstOrDefault()?.DebitAccount ?? abnormal.FirstOrDefault()?.DebitAccount,
            abnormal_total = abnormal.Sum(x => x.Amount), abnormal = abnormal.Select(x => new { kind = x.Kind, account = x.Account, job_id = x.JobId, amount = x.Amount, reason = x.Reason }),
            excess = excess.Select(x => new { order_id = x.OrderId, material_id = x.MaterialId, account = x.Account, job_id = x.JobId, quantity = x.Quantity, amount = x.Amount, reason = x.Reason }),
            products = allRows,
            pools = detailPools,
            // Chữ ký chi phí, dở dang đầu vào — phát hiện chứng từ đổi sau lần tính (CostingStaleAsync).
            cost_sig = CostEntryRules.Signature(entries.Costs, entries.Wip),
            unassigned_wip = byJob ? entries.Wip.Where(w => w.JobId is null || !groups.Any(g => g.JobId == w.JobId)).Sum(w => w.Amount) : 0,
        };
        return new CostingPlan(pools, nk, detail, splits, reprice, excess, abnormal);
    }

    private sealed record CostEntries2(List<CostEntry> Costs, List<CostEntry> Wip);

    /// <summary>
    /// Phân xưởng (287): vụ việc chi phí chung của trung tâm → giờ công, giờ máy báo cáo công đoạn trong tháng tại các trung tâm đó theo vụ việc của lệnh.
    /// Có mọi vụ việc phân xưởng (kể cả tháng không có giờ) để chi phí của nó không bị chia như chi phí chung cả đơn vị.
    /// </summary>
    internal static async Task<Dictionary<int, IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>>> ShopHoursAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m)
    {
        var from = new DateTime(y, m, 1);
        var rows = (await conn.QueryAsync<(int Shop, int Job, decimal Labor, decimal Machine)>("""
            select w.cost_job_id, o.job_id, sum(r.labor_hours), sum(r.machine_hours)
            from production_operation_reports r join production_orders o on o.id = r.order_id join production_order_operations p on p.id = r.operation_id
                 join work_centers w on w.id = p.work_center_id
            where o.company_id = @companyId and w.cost_job_id is not null and o.job_id is not null and r.report_date between @from::date and @to::date
            group by w.cost_job_id, o.job_id
            """, new { companyId, from, to = from.AddMonths(1).AddDays(-1) }, tx)).ToLookup(x => x.Shop);
        var shops = await conn.QueryAsync<int>("select distinct cost_job_id from work_centers where company_id = @companyId and cost_job_id is not null", new { companyId }, tx);
        return shops.ToDictionary(s => s, s => (IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>)rows[s].ToDictionary(x => x.Job, x => (x.Labor, x.Machine)));
    }

    /// <summary>Số dư cuối tháng của TK chi phí sản xuất (621/622/623/627) và dở dang 154 theo vụ việc.</summary>
    private static async Task<CostEntries2> CostEntries(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m, long[] exclude)
    {
        var rows = (await conn.QueryAsync<(string Account, int? JobId, decimal Amount)>("""
            select account, job_id, sum(d) from (
                select account, job_id, debit - credit as d from opening_balances
                where company_id = @companyId and (account like '154%' or account like '621%' or account like '622%' or account like '623%' or account like '627%')
                  -- Có khai báo dở dang đầu kỳ theo đối tượng (128) thì dùng số đó thay số dư đầu kỳ TK 154.
                  and not (account like '154%' and exists(select 1 from wip_openings w where w.company_id = @companyId))
                union all
                select account, job_id, material + labor + machine + overhead from wip_openings where company_id = @companyId
                union all
                select account, job_id, debit - credit from ledger_entries
                where company_id = @companyId and posting_date <= @end::date and not (voucher_id = any(@exclude))
                  and (account like '154%' or account like '621%' or account like '622%' or account like '623%' or account like '627%')
                  -- Gia công ngoài (161): chứng từ của lệnh gia công tự cân TK tập hợp (nhập thành phẩm = NVL + phí + chi phí), kể cả kho tại bên gia công
                  -- đặt TK 154 — không thuộc giá thành sản xuất trong tháng.
                  and not exists(select 1 from vouchers sv where sv.id = ledger_entries.voucher_id and sv.subcontract_order_id is not null)
            ) x group by account, job_id having sum(d) <> 0
            """, new { companyId, end = MonthEnd(y, m), exclude }, tx)).ToList();
        return new CostEntries2(
            rows.Where(r => !r.Account.StartsWith("154")).Select(r => new CostEntry(r.Account, r.JobId, r.Amount)).ToList(),
            rows.Where(r => r.Account.StartsWith("154")).Select(r => new CostEntry(r.Account, r.JobId, r.Amount)).ToList());
    }

    /// <summary>Tháng đã tính giá thành mà chi phí 621 / 622 / 623 / 627 hoặc dở dang 154 (theo TK, vụ việc) khác lúc tính → cần huỷ và tính lại.</summary>
    private static async Task<bool> CostingStaleAsync(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m)
    {
        var d = await conn.QuerySingleOrDefaultAsync<(string? Sig, decimal? Cost, decimal? Wip)>("""
            select detail->>'cost_sig', (detail->>'total_cost')::numeric, (detail->>'wip_before')::numeric + coalesce((detail->>'unassigned_wip')::numeric, 0)
            from period_jobs where company_id = @companyId and job = 'costing' and year = @y and month = @m
            """, new { companyId, y, m }, tx);
        var e = await CostEntries(conn, tx, companyId, y, m, await RunVoucherIds(conn, tx, companyId, "costing", y, m));
        return CostEntryRules.Stale(d.Sig, d.Cost, d.Wip, e.Costs, e.Wip);
    }

    // ------------------------------------------------------------------ tính

    private async Task<JobPreview> PreviewCore(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, string job, int y, int m)
    {
        var exclude = await RunVoucherIds(conn, tx, companyId, job, y, m);
        var end = MonthEnd(y, m);
        var notes = new List<string>();
        List<GenLine> lines;
        switch (job)
        {
            case "depreciation":
            case "allocation":
                var dep = await DepreciationAmounts(conn, tx, companyId, job == "depreciation" ? "fixed" : "tool", y, m);
                lines = dep.GroupBy(d => (d.Expense, d.Credit, d.JobId))
                    .Select(g => new GenLine(g.Key.Expense, g.Key.Credit, g.Sum(d => d.Amount),
                        job == "depreciation" ? "Trích khấu hao TSCĐ" : "Phân bổ chi phí công cụ dụng cụ", g.Key.JobId))
                    .ToList();
                if (dep.Count == 0) notes.Add(job == "depreciation" ? "Không có TSCĐ cần trích khấu hao trong tháng." : "Không có CCDC cần phân bổ trong tháng.");
                else notes.Add($"{dep.Count} tài sản.");
                break;
            case "deferred-revenue":
                // Nợ 3387 / Có TK doanh thu theo từng khoản (khách hàng, vụ việc của khoản).
                var due = await DeferredRevenueEndpoints.DueAsync(conn, tx, companyId, y, m);
                lines = due.Select(d => new GenLine(d.Row.DeferredAccount, d.Row.RevenueAccount, d.Amount, $"Phân bổ doanh thu chưa thực hiện {d.Row.Code} – {d.Row.Name}",
                    d.Row.JobId, d.Row.PartnerId)).ToList();
                notes.Add(due.Count == 0 ? "Không có khoản doanh thu chưa thực hiện cần phân bổ trong tháng." : $"{due.Count} khoản doanh thu chưa thực hiện.");
                break;
            case "retained":
            {
                lines = [];
                if (m != 1) { notes.Add("Chỉ thực hiện ở tháng 01: chuyển số dư 4212 cuối năm trước sang 4211."); break; }
                var startDate = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
                if (new DateTime(y, 1, 1) < startDate)
                {
                    notes.Add($"Năm {y} bắt đầu dùng phần mềm sau ngày 01/01: lợi nhuận các năm trước nhập thẳng vào số dư đầu kỳ TK 4211.");
                    break;
                }
                var prevEnd = new DateTime(y - 1, 12, 31);
                var bal = await Balances(conn, tx, companyId, prevEnd, exclude);
                var net4212 = bal.Where(b => b.Account == "4212").Sum(b => b.NetDebit);
                if (PeriodEndRules.RetainedCarry(net4212) is GenLine carry) lines.Add(carry);
                notes.Add(net4212 < 0 ? $"Lãi năm {y - 1} chuyển sang 4211: {FinancialReports.Fmt(-net4212)}."
                    : net4212 > 0 ? $"Lỗ năm {y - 1} chuyển sang 4211: {FinancialReports.Fmt(net4212)}." : $"TK 4212 cuối năm {y - 1} không còn số dư.");
                // TK 621/622/623/627 thuộc giá thành (kết chuyển sang 154), không xét ở đây.
                var open = bal.Where(b => b.Account[0] is >= '5' and <= '9' && !b.Account.StartsWith("62")).GroupBy(b => b.Account)
                    .Where(g => g.Sum(b => b.NetDebit) != 0).Select(g => g.Key).OrderBy(a => a).ToList();
                if (open.Count > 0)
                    notes.Add($"Cuối năm {y - 1} TK {string.Join(", ", open)} còn số dư: hãy kết chuyển lãi lỗ tháng 12/{y - 1} trước rồi chạy lại.");
                break;
            }
            case "fx":
            {
                var fx = await FxBalancesAsync(conn, tx, companyId, end, exclude);
                var loanIds = fx.Where(b => b.LoanId is not null).Select(b => b.LoanId!.Value).Distinct().ToArray();
                var loanCodes = loanIds.Length == 0 ? new Dictionary<int, string>()
                    : (await conn.QueryAsync<(int Id, string Code)>("select id, code from loan_contracts where id = any(@loanIds)", new { loanIds }, tx))
                        .ToDictionary(r => r.Id, r => r.Code);
                var currencies = fx.Select(b => b.Currency).Distinct().ToArray();
                var rates = (await conn.QueryAsync<(string Currency, decimal Rate)>("""
                    select distinct on (currency) currency, rate from exchange_rates
                    where currency = any(@currencies) and rate_date <= @end::date order by currency, rate_date desc
                    """, new { currencies, end }, tx)).ToDictionary(r => r.Currency.Trim(), r => r.Rate);
                var missing = new List<string>();
                lines = PeriodEndRules.FxRevaluation(fx, rates, missing, loanCodes: loanCodes);
                if (fx.Count == 0) notes.Add("Không có số dư ngoại tệ.");
                if (loanCodes.Count > 0) notes.Add($"Số dư vay / lãi vay ngoại tệ đánh giá riêng từng khế ước: {string.Join(", ", loanCodes.Values.Order(StringComparer.Ordinal))}.");
                foreach (var r in rates.OrderBy(r => r.Key)) notes.Add($"Tỷ giá {r.Key} cuối kỳ: {r.Value.ToString("#,0.####", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}.");
                if (missing.Count > 0) notes.Add($"Chưa có tỷ giá {string.Join(", ", missing)} đến ngày {end.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}: nhập ở Tiền tệ và tỷ giá rồi chạy lại.");
                var gain = lines.Where(l => l.Credit == "515").Sum(l => l.Amount);
                var loss = lines.Where(l => l.Debit == "635").Sum(l => l.Amount);
                if (lines.Count > 0) notes.Add($"Lãi chênh lệch {FinancialReports.Fmt(gain)}, lỗ chênh lệch {FinancialReports.Fmt(loss)}.");
                break;
            }
            case "loan-interest":
            {
                // Lãi tháng của từng khế ước đang bật trích lãi = dư nợ gốc từng ngày × lãi suất / 365 + gốc quá hạn từng ngày × (lãi suất quá hạn − lãi suất)
                // / 365, trừ phần lãi đã ghi chi phí 635 trong tháng cho khế ước đó (trả lãi thẳng vào chi phí). Khế ước ngoại tệ: tính theo nguyên tệ, quy
                // đổi theo tỷ giá danh mục cuối tháng, dòng 335 mang nguyên tệ (đánh giá lại cuối kỳ, trả lãi bằng ngoại tệ trừ vào đó).
                var monthStart = new DateTime(y, m, 1);
                var ids = (await conn.QueryAsync<int>("""
                    select id from loan_contracts
                    where company_id = @companyId and accrue_interest
                      and (interest_rate > 0 or coalesce(overdue_rate, 0) > 0 or coalesce(late_interest_rate, 0) > 0) order by code
                    """, new { companyId }, tx)).ToList();
                // Lãi đã ghi trong tháng: vay — Nợ 635; cho vay (121) — Có 515 (đổi dấu cho cùng chiều).
                var booked = (await conn.QueryAsync<(int LoanId, decimal Vnd, decimal Fc)>("""
                    select e.loan_id, sum((e.debit - e.credit) * s.k), sum((e.debit_fc - e.credit_fc) * s.k) from ledger_entries e
                    join loan_contracts lc on lc.id = e.loan_id
                    cross join lateral (select case when lc.direction = 'lend' then -1 else 1 end as k, case when lc.direction = 'lend' then '515%' else '635%' end as acc) s
                    where e.company_id = @companyId and e.account like s.acc and e.voucher_type <> 'TG'
                      and e.posting_date between @monthStart::date and @end::date and not (e.voucher_id = any(@exclude))
                    group by 1
                    """, new { companyId, monthStart, end, exclude }, tx)).ToDictionary(x => x.LoanId);
                lines = [];
                decimal penaltyTotal = 0, lateTotal = 0;
                foreach (var id in ids)
                {
                    var l = await LoanScheduleEndpoints.LoadAsync(conn, companyId, id, tx);
                    var from = monthStart < l.CompanyStart ? l.CompanyStart : monthStart;
                    if (from > end) continue;
                    var li = await LoanScheduleEndpoints.InterestAsync(conn, companyId, l, from, end, tx);
                    var (penalty, late, interest) = (li.Penalty, li.Late, li.Total);
                    var b = booked.GetValueOrDefault(id);
                    var already = l.Foreign ? b.Fc : b.Vnd;
                    string Amt(decimal v) => l.Foreign ? $"{v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} {l.Currency}" : FinancialReports.Fmt(v);
                    if (already != 0)
                        notes.Add($"{l.Code}: lãi tháng {Amt(interest)}, đã ghi {(l.Lend ? "doanh thu" : "chi phí")} {Amt(already)} trong tháng — trích phần còn lại.");
                    var accrue = interest - already;
                    if (accrue <= 0) continue;
                    var extra = new List<string>();
                    if (penalty > 0) extra.Add($"lãi quá hạn {Amt(penalty)}");
                    if (late > 0) extra.Add($"lãi chậm trả trên tiền lãi {Amt(late)}");
                    var desc = $"{(l.Lend ? "Trích lãi cho vay dự thu" : "Trích lãi vay")} {l.Code} tháng {m:00}/{y}" + (extra.Count > 0 ? $" (gồm {string.Join(", ", extra)})" : "");
                    var (dr, cr) = l.Lend ? ("1388", "515") : ("635", "335");
                    // Lãi dự thu theo dõi theo bên vay.
                    var who = l.Lend ? await conn.ExecuteScalarAsync<int?>("select lender_id from loan_contracts where id = @id", new { id }, tx) : null;
                    penaltyTotal += penalty;
                    lateTotal += late;
                    if (!l.Foreign)
                    {
                        lines.Add(new GenLine(dr, cr, accrue, desc, PartnerId: who, LoanId: l.Id));
                        continue;
                    }
                    if (await LoanScheduleEndpoints.RateAsync(conn, l, end, tx) is not decimal rate)
                    {
                        notes.Add($"{l.Code}: chưa có tỷ giá {l.Currency} đến ngày {end:dd'/'MM'/'yyyy} — nhập tỷ giá rồi chạy lại (lãi {Amt(accrue)}).");
                        continue;
                    }
                    lines.Add(new GenLine(dr, cr, decimal.Round(accrue * rate, 0, MidpointRounding.AwayFromZero), desc + $" — tỷ giá {rate:#,0.##}",
                        PartnerId: who, LoanId: l.Id, Currency: l.Currency, AmountFc: accrue));
                }
                notes.Insert(0, lines.Count == 0 ? "Không có lãi vay / lãi cho vay cần trích (khế ước đang bật trích lãi, có lãi suất, còn dư nợ)."
                    : $"{lines.Count} khế ước: lãi = dư nợ gốc từng ngày × lãi suất năm / 365"
                      + (penaltyTotal > 0 ? "; gốc quá hạn tính thêm phần chênh lãi suất quá hạn" : "")
                      + (lateTotal > 0 ? "; tiền lãi đến hạn chưa trả tính lãi chậm trả" : "") + ".");
                break;
            }
            case "rebate-accrual":
            {
                // Nợ / Có hai TK do đơn vị chọn ở Tuỳ chọn đơn vị; số trích tháng = ước tính đến cuối tháng − đã trích (âm = ghi đảo).
                lines = [];
                var st = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
                if (st.RebateAccrualDebit is not string dr || st.RebateAccrualCredit is not string cr)
                {
                    notes.Add("Chưa chọn TK trích trước chiết khấu thương mại ở Tuỳ chọn đơn vị — không trích trước.");
                    break;
                }
                var acc = await RebateEndpoints.AccrualAsync(conn, tx, companyId, y, m, exclude);
                foreach (var a in acc.Where(a => a.Delta != 0))
                {
                    var desc = $"Trích trước chiết khấu {a.Code} kỳ {a.PeriodFrom:dd'/'MM'/'yyyy} – {a.PeriodTo:dd'/'MM'/'yyyy}" + (a.Delta < 0 ? " (ghi giảm)" : "");
                    lines.Add(a.Delta > 0 ? new GenLine(dr, cr, a.Delta, desc, PartnerId: a.PartnerId) : new GenLine(cr, dr, -a.Delta, desc, PartnerId: a.PartnerId));
                }
                notes.Add(acc.Count == 0 ? "Không có thoả thuận chiết khấu bên bán cần trích trước." : $"{acc.Count} kỳ thoả thuận; ước tính luỹ kế {FinancialReports.Fmt(acc.Sum(a => a.Estimate))}.");
                break;
            }
            case "vat-offset":
            {
                var bal = (await Balances(conn, tx, companyId, end, exclude)).ToDictionary(b => b.Account, b => b.NetDebit);
                // Thuế GTGT nộp thay nhà thầu nước ngoài cùng TK 33311 nhưng phải nộp riêng: phần chưa nộp không bù trừ với thuế đầu vào của đơn vị (243).
                var contractor = await TaxAllocations.ContractorVatOutstandingAsync(conn, tx, companyId, end);
                var output = -bal.GetValueOrDefault("33311") - contractor;
                lines = [];
                var remaining = Math.Max(0, output);
                foreach (var acc in new[] { "1331", "1332" })
                {
                    var input = Math.Max(0, bal.GetValueOrDefault(acc));
                    var x = Math.Min(remaining, input);
                    if (x > 0) lines.Add(new GenLine("33311", acc, x, "Khấu trừ thuế GTGT đầu vào"));
                    remaining -= x;
                }
                var inputLeft = Math.Max(0, bal.GetValueOrDefault("1331")) + Math.Max(0, bal.GetValueOrDefault("1332")) - lines.Sum(l => l.Amount);
                // Thuế không được khấu trừ của kỳ khai kết thúc tháng này (244) chưa chuyển khỏi TK 133 thì đang bị khấu trừ nhầm.
                var quarterly = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).VatPeriod == "Q";
                if (!quarterly || m % 3 == 0)
                {
                    var r = await FinancialEndpoints.VatReturnFullAsync(conn, companyId, quarterly ? new DateTime(y, m - 2, 1) : new DateTime(y, m, 1), end);
                    if (r.Allocation.Pending) notes.Add("Lưu ý: " + VatAllocationEndpoints.PendingMessage);
                    if (r.Allocation.NotDeductible > r.Booked)
                        notes.Add($"Lưu ý: còn {FinancialReports.Fmt(r.Allocation.NotDeductible - r.Booked)} thuế đầu vào không được khấu trừ chưa chuyển khỏi TK 133 — lập bút toán ở Tờ khai thuế GTGT (Phân bổ, điều chỉnh) trước khi chạy.");
                }
                if (contractor != 0)
                    notes.Add($"TK 33311 còn {FinancialReports.Fmt(contractor)} thuế GTGT nộp thay nhà thầu nước ngoài chưa nộp — để riêng, không bù trừ với thuế đầu vào. Nếu đã nộp, ghi loại thuế cho chứng từ nộp ở màn Nộp thuế rồi xem lại.");
                notes.Add(remaining > 0 ? $"Thuế GTGT của đơn vị còn phải nộp: {FinancialReports.Fmt(remaining)}." : $"Thuế GTGT đầu vào còn được khấu trừ chuyển kỳ sau: {FinancialReports.Fmt(inputLeft)}.");
                break;
            }
            case "closing":
            {
                var bal = await Balances(conn, tx, companyId, end, exclude);
                lines = PeriodEndRules.Closing(bal);
                var production = bal.Where(b => b.Account.StartsWith("621") || b.Account.StartsWith("622") || b.Account.StartsWith("623") || b.Account.StartsWith("627")).Sum(b => b.NetDebit);
                if (production != 0) notes.Add($"TK 621/622/627 còn số dư {FinancialReports.Fmt(production)}: chưa tính giá thành (không kết chuyển vào 911).");
                var result = lines.Where(l => l.Credit == "4212").Sum(l => l.Amount) - lines.Where(l => l.Debit == "4212").Sum(l => l.Amount);
                notes.Add(result >= 0 ? $"Lãi: {FinancialReports.Fmt(result)}." : $"Lỗ: {FinancialReports.Fmt(-result)}.");
                break;
            }
            default:
                throw new ErpException("Nghiệp vụ cuối kỳ không hợp lệ.");
        }
        return new JobPreview(lines, lines.Sum(l => l.Amount), notes);
    }

    internal sealed record DepAmount(int AssetId, string Expense, string Credit, int? JobId, decimal Amount);

    internal static async Task<List<DepAmount>> DepreciationAmounts(IDbConnection conn, IDbTransaction tx, int companyId, string kind, int y, int m,
        int? assetId = null)
    {
        var start = new DateTime(y, m, 1);
        var end = MonthEnd(y, m);
        // Ghi giảm trong tháng: tài sản tính theo ngày vẫn có khấu hao những ngày trước ngày ghi giảm.
        var assets = await conn.QueryAsync<DepAsset>("""
            select a.id as "Id", a.original_cost as "Cost", a.months as "Months",
                   a.accumulated_opening + coalesce((select sum(d.amount) from depreciation_lines d
                       where d.asset_id = a.id and (d.year < @y or (d.year = @y and d.month < @m))), 0) as "Accumulated",
                   a.expense_account as "Expense", coalesce(a.dep_account, a.asset_account) as "Credit", a.job_id as "JobId",
                   a.start_date::timestamp as "StartDate", a.disposal_date::timestamp as "DisposalDate", a.prorate_by_day as "ByDay"
            from fixed_assets a
            where a.company_id = @companyId and a.kind = @kind and a.start_date <= @end::date
              and (a.disposal_date is null or a.disposal_date > @start::date)
              and (@assetId::int is null or a.id = @assetId)
            order by a.code
            """, new { companyId, kind, y, m, start, end, assetId }, tx);
        var list = assets.ToList();
        var ids = list.Select(a => a.Id).ToArray();
        var revs = await AssetService.Revaluations(conn, tx, ids);
        var moves = await AssetService.Transfers(conn, tx, ids);
        var convs = await AssetService.Conversions(conn, tx, ids);
        return list
            .Select(a =>
            {
                // Điều chuyển sau tháng này: tháng này vẫn tính vào TK chi phí / vụ việc cũ.
                var asg = PeriodEndRules.AssignmentFor(new AssetAssignment(null, a.Expense, a.JobId), moves[a.Id], y, m);
                // Chuyển TSCĐ thuê tài chính thành sở hữu sau tháng này: tháng này vẫn ghi Có TK hao mòn thuê tài chính.
                var credit = convs[a.Id].Where(c => c.Month > start).Select(c => c.OldDep).FirstOrDefault() ?? a.Credit;
                return new DepAmount(a.Id, asg.ExpenseAccount, credit, asg.JobId,
                    PeriodEndRules.AssetDepreciation(a.Cost, a.Months, a.Accumulated, a.StartDate, a.DisposalDate, y, m, a.ByDay, revs[a.Id].ToList()));
            })
            .Where(a => a.Amount > 0).ToList();
    }

    private static async Task SaveDepreciationLines(IDbConnection conn, IDbTransaction tx, int companyId, string job, int y, int m, long voucherId)
    {
        foreach (var d in await DepreciationAmounts(conn, tx, companyId, job == "depreciation" ? "fixed" : "tool", y, m))
            await conn.ExecuteAsync("""
                insert into depreciation_lines(company_id, asset_id, year, month, amount, voucher_id)
                values (@companyId, @AssetId, @y, @m, @Amount, @voucherId)
                """, new { companyId, d.AssetId, y, m, d.Amount, voucherId }, tx);
    }

    private sealed record CostLine(string Account, string Name, decimal Amount);
    private sealed record CostingBaseInfo(decimal Wip154, List<CostLine> Costs, Dictionary<string, string> Names);

    private static async Task<CostingBaseInfo> CostingBase(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m, long[] exclude)
    {
        var bal = await Balances(conn, tx, companyId, MonthEnd(y, m), exclude);
        var names = (await conn.QueryAsync<(string Code, string Name)>(
            "select code, name from accounts where company_id = @companyId", new { companyId }, tx)).ToDictionary(a => a.Code, a => a.Name);
        var costs = bal.Where(b => b.Account.StartsWith("621") || b.Account.StartsWith("622") || b.Account.StartsWith("623") || b.Account.StartsWith("627"))
            .OrderBy(b => b.Account).Select(b => new CostLine(b.Account, names.GetValueOrDefault(b.Account) ?? "", b.NetDebit)).ToList();
        var wip = bal.Where(b => b.Account.StartsWith("154")).Sum(b => b.NetDebit);
        return new CostingBaseInfo(wip, costs, names);
    }

    /// <summary>Số dư mọi TK chi tiết tại ngày (số dư đầu + sổ cái), bỏ qua các chứng từ chỉ định.</summary>
    internal static async Task<List<AccountBalance>> Balances(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime date, long[] exclude)
        => (await conn.QueryAsync<AccountBalance>("""
            select account as "Account", sum(d) as "NetDebit" from (
                select account, debit - credit as d from opening_balances where company_id = @companyId
                union all
                select account, debit - credit from ledger_entries
                where company_id = @companyId and posting_date <= @date::date and not (voucher_id = any(@exclude))
            ) x group by account having sum(d) <> 0
            """, new { companyId, date, exclude }, tx)).ToList();

    // ------------------------------------------------------------------ tiện ích

    private static string Signature(IEnumerable<GenLine> lines)
        => string.Join(";", lines.Select(l => $"{l.Debit}/{l.Credit}/{l.Amount:0.##}/{l.JobId}/{l.PartnerId}/{l.Currency}{(l.LoanId is int k ? "/L" + k : "")}{(l.AmountFc is decimal f ? "/F" + f.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "")}").Order(StringComparer.Ordinal));

    internal static VoucherInput SystemVoucher(string type, string description, DateTime date, List<GenLine> lines)
        => new(type, null, date, null, null, null, null, null, description, "VND", 1, null, null, 0, true,
            lines.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount, l.Description, l.PartnerId, l.JobId,
                CreditJobSplit: l.CreditJobSplit, CreditJobId: l.CreditJobId, LoanId: l.LoanId)).ToList());

    /// <summary>
    /// Bút toán chênh lệch tỷ giá là chứng từ VND nhưng thuộc về số dư ngoại tệ: gắn loại tiền vào dòng sổ cái
    /// (nguyên tệ 0) để lần đánh giá sau tính trên số dư VND đã điều chỉnh.
    /// </summary>
    private static async Task TagLedgerCurrency(IDbConnection conn, IDbTransaction tx, long voucherId, List<GenLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Currency is string cur)
                await conn.ExecuteAsync("""
                    update ledger_entries set currency = @cur,
                        debit_fc = case when debit <> 0 then coalesce(@fc, 0) else 0 end, credit_fc = case when credit <> 0 then coalesce(@fc, 0) else 0 end
                    where line_id = (select id from voucher_lines where voucher_id = @voucherId and line_no = @no)
                    """, new { cur, voucherId, no = i + 1, fc = lines[i].AmountFc }, tx);
    }

    private static Task Lock(IDbConnection conn, IDbTransaction tx, int companyId, string job)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('period-end:' || @companyId || ':' || @job))", new { companyId, job }, tx);

    /// <summary>
    /// Số dư các khoản mục tiền tệ ngoại tệ đến hết ngày <paramref name="end"/> (bỏ các chứng từ <paramref name="exclude"/>), số dư TK vay 341 / lãi phải
    /// trả 335 tách theo từng khế ước (dòng sổ ghi khế ước; số dư đầu kỳ chia theo dư nợ gốc đầu kỳ khai trên khế ước) — dùng cho bút toán đánh giá lại
    /// tỷ giá cuối kỳ và giá trị ghi sổ VND của khế ước ngoại tệ trên báo cáo. <paramref name="loansOnly"/>: chỉ TK 341.
    /// </summary>
    internal static async Task<List<FxBalance>> FxBalancesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime end, long[] exclude,
        bool loansOnly = false)
    {
        var rows = await conn.QueryAsync<FxRow>("""
            select x.account as "Account", case when a.track_partner then x.partner_id end as "PartnerId", trim(x.currency) as "Currency",
                   x.loan_id as "LoanId", x.opening as "Opening", sum(x.fc) as "Fc", sum(x.vnd) as "Vnd"
            from (
                select account, partner_id, currency, null::int as loan_id, true as opening, debit_fc - credit_fc as fc, debit - credit as vnd
                from opening_balances where company_id = @companyId and currency <> 'VND'
                union all
                select account, partner_id, currency, loan_id, false, debit_fc - credit_fc, debit - credit
                from ledger_entries where company_id = @companyId and currency <> 'VND' and posting_date <= @end::date
                  and not (voucher_id = any(@exclude))
            ) x
            join accounts a on a.company_id = @companyId and a.code = x.account
            -- 1381 / 3381 (tài sản thiếu / thừa chờ xử lý, kể cả chênh lệch kiểm kê quỹ ngoại tệ) không phải khoản mục tiền tệ: giữ giá trị đã ghi.
            -- 1111 / 1121 là tiền Việt: chứng từ mua ngoại tệ / vàng trả bằng VNĐ ghi bên Có 1111 / 1121 kèm nguyên tệ — số VNĐ đó là đúng, không đánh giá lại.
            -- 335 ngoại tệ: lãi vay trích theo nguyên tệ của khế ước ngoại tệ (khoản phải trả bằng ngoại tệ).
            where x.account ~ '^(111|112|113|128|131|136|138|141|244|331|335|336|338|341|344)' and x.account !~ '^(1381|3381|1111|1121)'
              and (not @loansOnly or x.account like '341%')
            group by 1, 2, 3, 4, 5
            having sum(x.fc) <> 0 or sum(x.vnd) <> 0
            """, new { companyId, end, exclude, loansOnly }, tx);
        var openings = (await conn.QueryAsync<LoanOpening>("""
            select id as "LoanId", account as "Account", lender_id as "LenderId", trim(currency) as "Currency", opening_balance as "Fc"
            from loan_contracts where company_id = @companyId and currency <> 'VND' and opening_balance <> 0
            """, new { companyId }, tx)).ToList();
        return PeriodEndRules.FxByLoan(rows, openings);
    }

    /// <summary>Giá trị ghi sổ VND (dư Có) phần TK 341 của từng khế ước ngoại tệ đến hết ngày, tách như bước đánh giá tỷ giá cuối kỳ.</summary>
    internal static async Task<Dictionary<int, decimal>> LoanBookVndAsync(IDbConnection conn, int companyId, DateTime asOf, IDbTransaction? tx = null)
        => (await FxBalancesAsync(conn, tx, companyId, asOf.Date, [], loansOnly: true))
            .Where(b => b.LoanId is not null).GroupBy(b => b.LoanId!.Value).ToDictionary(g => g.Key, g => -g.Sum(b => b.Vnd));

    private static async Task<long[]> RunVoucherIds(IDbConnection conn, IDbTransaction tx, int companyId, string job, int y, int m)
        => (await conn.QueryAsync<long?>("""
            select unnest(array[voucher_id, voucher2_id, voucher3_id]) from period_jobs
            where company_id = @companyId and job = @job and year = @y and month = @m
            """, new { companyId, job, y, m }, tx)).Where(id => id is not null).Select(id => id!.Value)
            // Giá thành: cả phiếu nhập khi báo hoàn thành trong tháng (242) — đầu ra của tháng, không phải dở dang.
            .Concat(job == "costing" ? (await CompletionReceipts.MonthAsync(conn, tx, companyId, y, m)).Select(r => r.VoucherId) : []).ToArray();

    /// <summary>Khấu hao/phân bổ luỹ kế theo tháng: đã chạy tháng sau thì phải huỷ tháng sau trước.</summary>
    private static async Task EnsureNoLaterRun(IDbConnection conn, IDbTransaction tx, int companyId, string job, int y, int m)
    {
        if (job is not ("depreciation" or "allocation" or "deferred-revenue" or "rebate-accrual")) return;
        var later = await conn.QuerySingleOrDefaultAsync<string?>("""
            select lpad(month::text, 2, '0') || '/' || year from period_jobs
            where company_id = @companyId and job = @job and (year > @y or (year = @y and month > @m))
            order by year, month limit 1
            """, new { companyId, job, y, m }, tx);
        if (later is not null) throw new ErpException($"Đã chạy nghiệp vụ này cho tháng {later}: hãy huỷ các tháng sau trước (số luỹ kế phụ thuộc tháng trước).");
    }

    /// <summary>Xoá lần chạy cũ (chứng từ + dòng period_jobs). Trả về false nếu chưa từng chạy.</summary>
    private static async Task<bool> RemoveRun(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, string job, int y, int m, bool checkSerials = true)
    {
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, MonthEnd(y, m));
        var row = await conn.QuerySingleOrDefaultAsync<JobRow>("""
            select id as "Id", voucher_id as "V1", voucher2_id as "V2", voucher3_id as "V3" from period_jobs where company_id = @companyId and job = @job and year = @y and month = @m for update
            """, new { companyId, job, y, m }, tx);
        if (row is not JobRow r) return false;
        if (job == "rebate-accrual" && r.V1 is long av) await RebateEndpoints.EnsureAccrualRemovable(conn, tx, av);
        if (r.V2 is long nk) await TradeService.DeleteInTxAsync(conn, tx, companyId, nk, checkSerials);
        await conn.ExecuteAsync("delete from vouchers where id = any(@ids) and company_id = @companyId", new { ids = new[] { r.V1, r.V3 }.OfType<long>().ToArray(), companyId }, tx);
        await conn.ExecuteAsync("delete from period_jobs where id = @id", new { id = r.Id }, tx);
        return true;
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static Task<int> SaveRun(IDbConnection conn, IDbTransaction tx, int companyId, int userId, string job, int y, int m,
        long? voucherId, long? voucher2Id, decimal amount, object detail)
        => conn.ExecuteScalarAsync<int>("""
            insert into period_jobs(company_id, job, year, month, voucher_id, voucher2_id, amount, detail, run_by)
            values (@companyId, @job, @y, @m, @voucherId, @voucher2Id, @amount, @detail::jsonb, @userId)
            returning id
            """, new { companyId, job, y, m, voucherId, voucher2Id, amount, detail = JsonSerializer.Serialize(detail, Json), userId }, tx);

    private sealed record CostingRun(string? Detail, long? GtId, string? GtNo, string? NkNo, long? NkId, long? ExcessId, string? ExcessNo);
    private sealed record JobRow(int Id, long? V1, long? V2, long? V3);
    private sealed record DepAsset(int Id, decimal Cost, int Months, decimal Accumulated, string Expense, string Credit, int? JobId,
        DateTime StartDate, DateTime? DisposalDate, bool ByDay);
    internal sealed record RunRow(string Job, long? VoucherId, string? VoucherNo, long? Voucher2Id, string? Voucher2No, decimal Amount, DateTime RunAt, string? RunBy, string? Sig);
}
