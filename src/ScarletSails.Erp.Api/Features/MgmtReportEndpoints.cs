using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MgmtRowInput(string? Code, string? Name, string? Formula, int? Level, bool? Bold, string? Format);
public sealed record MgmtReportInput(string? Code, string? Name, string? Description, List<MgmtRowInput>? Rows);
public sealed record MgmtCheckInput(List<MgmtRowInput>? Rows);
public sealed record MgmtSampleInput(string Key);

/// <summary>
/// Báo cáo quản trị tự thiết kế: danh mục mẫu (dòng chỉ tiêu + công thức), mẫu có sẵn, kiểm công thức, chạy báo cáo theo cách xem
/// một kỳ / so sánh kỳ trước / từng tháng / từng quý / theo vụ việc (mỗi vụ việc một cột).
/// </summary>
public static class MgmtReportEndpoints
{
    private static readonly Regex CodeRe = new(@"^[A-Za-z0-9_.\-]{1,30}$", RegexOptions.Compiled);

    private sealed record Head(int Id, string Code, string Name, string? Description);

    private static List<MgmtReportRules.Row> ToRows(List<MgmtRowInput>? input)
        => (input ?? []).Select(r => new MgmtReportRules.Row(
            string.IsNullOrWhiteSpace(r.Code) ? null : r.Code.Trim(), (r.Name ?? "").Trim(),
            string.IsNullOrWhiteSpace(r.Formula) ? null : r.Formula.Trim(), r.Level ?? 0, r.Bold ?? false,
            string.IsNullOrWhiteSpace(r.Format) ? "money" : r.Format.Trim())).ToList();

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/mgmt-reports").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.code, r.name, r.description, r.updated_at, (select count(*) from mgmt_report_rows x where x.report_id = r.id) as row_count
                from mgmt_reports r where r.company_id = @companyId order by r.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/samples", () => Results.Ok(MgmtReportRules.Samples.Select(s => new
        {
            key = s.Key, code = s.Code, name = s.Name, description = s.Description,
            rows = s.Rows.Select(r => new { code = r.Code, name = r.Name, formula = r.Formula, level = r.Level, bold = r.Bold, format = r.Format }),
        }))).RequirePerm(Perm.ReportView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await LoadAsync(conn, null, ctx.CompanyId(), id);
            var rows = await RowsAsync(conn, id);
            return Results.Ok(new
            {
                id = h.Id, code = h.Code, name = h.Name, description = h.Description,
                rows = rows.Select(r => new { code = r.Code, name = r.Name, formula = r.Formula, level = r.Level, bold = r.Bold, format = r.Format }),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/check", (MgmtCheckInput i) => Results.Ok(new { errors = MgmtReportRules.Validate(ToRows(i.Rows)) })).RequirePerm(Perm.ReportView);

        g.MapPost("", async (HttpContext ctx, Db db, MgmtReportInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.CatEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, MgmtReportInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.CatEdit);

        // Tạo mẫu của đơn vị từ mẫu có sẵn (mã trùng → thêm hậu tố -2, -3…).
        g.MapPost("/from-sample", async (HttpContext ctx, Db db, MgmtSampleInput i) =>
        {
            var s = MgmtReportRules.Samples.FirstOrDefault(x => x.Key == i.Key) ?? throw new ErpException("Không có mẫu này.");
            var code = s.Code;
            // Trả kết nối trước khi lưu (SaveAsync mở kết nối riêng) — không giữ hai kết nối cùng lúc.
            await using (var conn = await db.OpenAsync())
                for (var k = 2; await conn.ExecuteScalarAsync<bool>("select exists(select 1 from mgmt_reports where company_id = @companyId and code = @code)",
                         new { companyId = ctx.CompanyId(), code }); k++)
                    code = $"{s.Code}-{k}";
            var input = new MgmtReportInput(code, s.Name, s.Description,
                s.Rows.Select(r => new MgmtRowInput(r.Code, r.Name, r.Formula, r.Level, r.Bold, r.Format)).ToList());
            return Results.Ok(new { id = await SaveAsync(ctx, db, null, input), code });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await LoadAsync(conn, null, companyId, id);
            await conn.ExecuteAsync("delete from mgmt_reports where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "mgmt-report", id, $"{h.Code} {h.Name}");
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapGet("/{id:int}/run", async (HttpContext ctx, Db db, int id, DateTime from, DateTime to, string? mode, string? jobs) =>
        {
            var companyId = ctx.CompanyId();
            var m = string.IsNullOrWhiteSpace(mode) ? "single" : mode;
            var periods = MgmtReportRules.Periods(m, from.Date, to.Date);
            await using var conn = await db.OpenAsync();
            var h = await LoadAsync(conn, null, companyId, id);
            var rows = await RowsAsync(conn, id);
            var errors = MgmtReportRules.Validate(rows);
            if (errors.Count > 0) throw new ErpException("Mẫu báo cáo có lỗi công thức — mở Thiết kế để sửa: " + errors[0]);
            var src = new Source(conn, companyId);
            await src.LoadCatalogsAsync();

            // Cột: theo kỳ; "Theo vụ việc": mỗi vụ việc chọn (hoặc mọi vụ việc có phát sinh) một cột + chưa gắn vụ việc + cộng.
            var columns = new List<(string Key, string Label, MgmtReportRules.Period Period, int? Job)>();
            if (m == "jobs")
            {
                var p = periods[0];
                var ids = (jobs ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => int.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().ToList();
                if (ids.Count == 0) ids = await src.ActiveJobsAsync(p.From, p.To);
                if (ids.Count > 40) throw new ErpException("Theo vụ việc tối đa 40 cột — chọn bớt vụ việc.");
                foreach (var j in ids)
                    columns.Add(($"j{j}", src.JobLabel(j) ?? throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc."), p, j));
                columns.Add(("j0", "Chưa gắn vụ việc", p, 0));
                columns.Add(("all", "Cộng", p, null));
            }
            else columns.AddRange(periods.Select(p => (p.Key, p.Label, p, (int?)null)));

            var values = new Dictionary<string, decimal?[]>();
            foreach (var c in columns)
            {
                await src.PrepareAsync(rows, c.Period.From, c.Period.To);
                values[c.Key] = MgmtReportRules.Evaluate(rows, call => src.Value(call, c.Period.From, c.Period.To, c.Job));
            }
            var outCols = columns.Select(c => new { key = c.Key, label = c.Label, from = c.Period.From, to = c.Period.To }).ToList();
            if (m == "compare")
            {
                outCols.Add(new { key = "diff", label = "Chênh lệch", from = periods[0].From, to = periods[0].To });
                outCols.Add(new { key = "pct", label = "Tăng / giảm (%)", from = periods[0].From, to = periods[0].To });
            }
            return Results.Ok(new
            {
                report = new { id = h.Id, code = h.Code, name = h.Name, description = h.Description },
                mode = m, from = from.Date, to = to.Date, columns = outCols,
                rows = rows.Select((r, i) =>
                {
                    var v = columns.ToDictionary(c => c.Key, c => values[c.Key][i]);
                    if (m == "compare")
                    {
                        var cur = v["all"];
                        var prev = v["prev"];
                        v["diff"] = cur is decimal a && prev is decimal b ? a - b : null;
                        v["pct"] = r.Format == "percent" ? null : MgmtReportRules.ChangePct(cur, prev);
                    }
                    return new { line_no = i + 1, code = r.Code, name = r.Name, level = r.Level, bold = r.Bold, format = r.Format, has_formula = r.Formula is not null, values = v };
                }),
                warnings = src.Warnings.ToList(),
                note = "Số phát sinh đã loại bút toán kết chuyển cuối kỳ (KC); số dư gồm số dư đầu kỳ. Theo vụ việc: số dư đầu kỳ không có vụ việc nằm ở cột \"Chưa gắn vụ việc\".",
            });
        }).RequirePerm(Perm.ReportView);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, MgmtReportInput i)
    {
        var code = (i.Code ?? "").Trim();
        var name = (i.Name ?? "").Trim();
        if (!CodeRe.IsMatch(code)) throw new ErpException("Mã báo cáo bắt buộc, chỉ gồm chữ không dấu, số, _ . - (tối đa 30 ký tự).");
        if (name.Length is 0 or > 200) throw new ErpException("Tên báo cáo bắt buộc, tối đa 200 ký tự.");
        var rows = ToRows(i.Rows);
        var errors = MgmtReportRules.Validate(rows);
        if (errors.Count > 0) throw new ErpException(string.Join(" ", errors.Take(5)) + (errors.Count > 5 ? $" … và {errors.Count - 5} lỗi khác." : ""));
        var description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim();
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from mgmt_reports where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Đã có báo cáo mã {code}.", 409);
        int rid;
        if (id is int existing)
        {
            await LoadAsync(conn, tx, companyId, existing);
            await conn.ExecuteAsync("update mgmt_reports set code = @code, name = @name, description = @description, updated_at = now() where id = @existing",
                new { code, name, description, existing }, tx);
            await conn.ExecuteAsync("delete from mgmt_report_rows where report_id = @existing", new { existing }, tx);
            rid = existing;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into mgmt_reports(company_id, code, name, description, created_by) values (@companyId, @code, @name, @description, @userId) returning id
                """, new { companyId, code, name, description, userId = ctx.UserId() }, tx);
        for (var k = 0; k < rows.Count; k++)
        {
            var r = rows[k];
            await conn.ExecuteAsync("""
                insert into mgmt_report_rows(report_id, line_no, code, name, formula, level, bold, format)
                values (@rid, @lineNo, @Code, @Name, @Formula, @Level, @Bold, @Format)
                """, new { rid, lineNo = k + 1, r.Code, r.Name, r.Formula, Level = (short)r.Level, r.Bold, r.Format }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "mgmt-report", rid, $"{code} {name}: {rows.Count} dòng");
        await tx.CommitAsync();
        return rid;
    }

    private static async Task<Head> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", code as "Code", name as "Name", description as "Description" from mgmt_reports where id = @id and company_id = @companyId
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy báo cáo.", 404);

    private static async Task<List<MgmtReportRules.Row>> RowsAsync(NpgsqlConnection conn, int id)
        => (await conn.QueryAsync<(string? Code, string Name, string? Formula, short Level, bool Bold, string Format)>("""
            select code, name, formula, level, bold, format from mgmt_report_rows where report_id = @id order by line_no
            """, new { id })).Select(r => new MgmtReportRules.Row(r.Code, r.Name, r.Formula, r.Level, r.Bold, r.Format)).ToList();

    // ------------------------------------------------------------------ nguồn số liệu

    private sealed record Move(string Account, string Contra, int? PartnerId, int? JobId, decimal Debit, decimal Credit);
    private sealed record Bal(string Account, int? PartnerId, int? JobId, decimal Net);
    private sealed record Sale(string Type, int ItemId, int? PartnerId, int? JobId, decimal Qty, decimal Net, decimal Cost);

    /// <summary>Số liệu theo cột (kỳ × vụ việc), nạp một lần cho mỗi kỳ / ngày rồi lọc trong bộ nhớ.</summary>
    private sealed class Source(NpgsqlConnection conn, int companyId)
    {
        private Dictionary<string, int> _jobs = [], _partners = [], _items = [];
        private Dictionary<int, string> _jobLabels = [];
        private ILookup<string, int> _partnerGroups = Enumerable.Empty<int>().ToLookup(_ => "");
        private ILookup<string, int> _itemGroups = Enumerable.Empty<int>().ToLookup(_ => "");
        private readonly Dictionary<(DateTime, DateTime), List<Move>> _moves = [];
        private readonly Dictionary<DateTime, List<Bal>> _balances = [];
        private readonly Dictionary<(DateTime, DateTime), List<Sale>> _sales = [];
        public readonly SortedSet<string> Warnings = [];

        public async Task LoadCatalogsAsync()
        {
            _jobs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from jobs where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            _jobLabels = (await conn.QueryAsync<(int Id, string Label)>("select id, code || ' — ' || name from jobs where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Id, x => x.Label);
            _partners = (await conn.QueryAsync<(string Code, int Id)>("select code, id from partners where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            _partnerGroups = (await conn.QueryAsync<(string Code, int Id)>("""
                select g.code, p.id from partners p join partner_groups g on g.id = p.group_id where p.company_id = @companyId
                """, new { companyId })).ToLookup(x => x.Code.Trim().ToUpperInvariant(), x => x.Id);
            _items = (await conn.QueryAsync<(string Code, int Id)>("select code, id from items where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            _itemGroups = (await conn.QueryAsync<(string Code, int Id)>("""
                select g.code, i.id from items i join item_groups g on g.id = i.group_id where i.company_id = @companyId
                """, new { companyId })).ToLookup(x => x.Code.Trim().ToUpperInvariant(), x => x.Id);
        }

        public string? JobLabel(int id) => _jobLabels.GetValueOrDefault(id);

        public async Task<List<int>> ActiveJobsAsync(DateTime from, DateTime to)
            => (await conn.QueryAsync<int>("""
                select distinct job_id from ledger_entries where company_id = @companyId and job_id is not null and posting_date between @from::date and @to::date
                  and voucher_type <> 'KC'
                """, new { companyId, from, to })).OrderBy(j => _jobLabels.GetValueOrDefault(j)).ToList();

        /// <summary>Nạp số liệu cần cho kỳ (chỉ loại hàm mẫu báo cáo dùng).</summary>
        public async Task PrepareAsync(IReadOnlyList<MgmtReportRules.Row> rows, DateTime from, DateTime to)
        {
            var calls = rows.Where(r => r.Formula is not null).SelectMany(r => MgmtFormula.Calls(MgmtFormula.Parse(r.Formula!))).ToList();
            if (calls.Any(c => !c.IsTrade && !c.UsesBalance) && !_moves.ContainsKey((from, to)))
                _moves[(from, to)] = (await conn.QueryAsync<Move>("""
                    select account as "Account", coalesce(contra_account, '') as "Contra", partner_id as "PartnerId", job_id as "JobId",
                           sum(debit) as "Debit", sum(credit) as "Credit"
                    from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date and voucher_type <> 'KC'
                    group by 1, 2, 3, 4
                    """, new { companyId, from, to })).ToList();
            if (calls.Any(c => c.Fn.StartsWith("DK"))) await BalanceAsync(from.AddDays(-1));
            if (calls.Any(c => c.Fn.StartsWith("CK"))) await BalanceAsync(to);
            if (calls.Any(c => c.IsTrade) && !_sales.ContainsKey((from, to)))
                _sales[(from, to)] = (await conn.QueryAsync<Sale>("""
                    select v.voucher_type as "Type", l.item_id as "ItemId", v.partner_id as "PartnerId", l.job_id as "JobId",
                           sum(case when v.price_only then 0 else l.quantity end) as "Qty", sum(l.net_vnd) as "Net", sum(case when v.price_only then 0 else l.cost_amount end) as "Cost"
                    from trade_lines l join vouchers v on v.id = l.voucher_id
                    where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and v.posting_date between @from::date and @to::date
                    group by 1, 2, 3, 4
                    """, new { companyId, from, to })).ToList();
        }

        private async Task BalanceAsync(DateTime date)
        {
            if (_balances.ContainsKey(date)) return;
            _balances[date] = (await conn.QueryAsync<Bal>("""
                select account as "Account", partner_id as "PartnerId", job_id as "JobId", sum(d) as "Net" from (
                    select account, partner_id, job_id, debit - credit as d from opening_balances where company_id = @companyId
                    union all
                    select account, partner_id, job_id, debit - credit from ledger_entries where company_id = @companyId and posting_date <= @date::date
                ) x group by 1, 2, 3 having sum(d) <> 0
                """, new { companyId, date })).ToList();
        }

        private static bool Match(string account, string[] prefixes) => prefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal));

        private HashSet<int>? Ids(MgmtFormula.Call c, string key, Func<string, IEnumerable<int>> resolve, string label)
        {
            var codes = c.Filter(key);
            if (codes.Length == 0) return null;
            var set = new HashSet<int>();
            foreach (var code in codes)
            {
                var ids = resolve(code).ToList();
                if (ids.Count == 0) Warnings.Add($"{c.Fn}: không có {label} mã \"{code}\" — phần lọc này không lấy được số liệu.");
                set.UnionWith(ids);
            }
            return set;
        }

        /// <summary>Giá trị một hàm cho cột: kỳ [from, to], vụ việc của cột (null = mọi, 0 = chưa gắn vụ việc).</summary>
        public decimal Value(MgmtFormula.Call c, DateTime from, DateTime to, int? job)
        {
            var jobs = Ids(c, "vv", code => _jobs.TryGetValue(code, out var id) ? [id] : [], "vụ việc");
            var partners = Ids(c, "dt", code => _partners.TryGetValue(code, out var id) ? [id] : [], "đối tượng");
            var groups = Ids(c, "nhom", code => _partnerGroups[code.ToUpperInvariant()], "nhóm đối tượng");
            bool Keep(int? partnerId, int? jobId)
                => (job is null || (job == 0 ? jobId is null : jobId == job))
                   && (jobs is null || jobId is int j && jobs.Contains(j))
                   && (partners is null || partnerId is int p && partners.Contains(p))
                   && (groups is null || partnerId is int q && groups.Contains(q));

            if (c.IsTrade)
            {
                var items = Ids(c, "hang", code => _items.TryGetValue(code, out var id) ? [id] : [], "mặt hàng");
                var itemGroups = Ids(c, "nhomhang", code => _itemGroups[code.ToUpperInvariant()], "nhóm hàng");
                var rows = _sales[(from, to)].Where(s => Keep(s.PartnerId, s.JobId) && (items is null || items.Contains(s.ItemId))
                                                         && (itemGroups is null || itemGroups.Contains(s.ItemId)));
                decimal Sign(Sale s) => s.Type == "TL" ? -1 : 1;
                return c.Fn switch
                {
                    "DSB" => rows.Sum(s => Sign(s) * s.Net),
                    "GVB" => rows.Sum(s => Sign(s) * s.Cost),
                    _ => rows.Sum(s => Sign(s) * s.Qty),
                };
            }
            if (c.UsesBalance)
            {
                var bal = _balances[c.Fn.StartsWith("DK") ? from.AddDays(-1) : to].Where(b => Match(b.Account, c.Accounts) && Keep(b.PartnerId, b.JobId)).ToList();
                if (c.Fn.Length == 2) return bal.Sum(b => b.Net);
                // Dư Nợ / dư Có chi tiết: gộp theo (TK, đối tượng) rồi lấy phần dương / âm.
                var sides = bal.GroupBy(b => (b.Account, b.PartnerId)).Select(gp => gp.Sum(b => b.Net)).ToList();
                return c.Fn.EndsWith('N') ? sides.Where(x => x > 0).Sum() : -sides.Where(x => x < 0).Sum();
            }
            var moves = _moves[(from, to)].Where(mv => Match(mv.Account, c.Accounts) && (c.Contras.Length == 0 || Match(mv.Contra, c.Contras))
                                                       && Keep(mv.PartnerId, mv.JobId));
            return c.Fn switch
            {
                "PSN" => moves.Sum(mv => mv.Debit),
                "PSC" => moves.Sum(mv => mv.Credit),
                _ => moves.Sum(mv => mv.Debit - mv.Credit),
            };
        }
    }
}
