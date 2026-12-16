using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record TaxFilingCreateInput(string Form, string PeriodKind, int Year, int Period);
public sealed record TaxFilingFileInput(DateTime FiledAt, string? TransactionNo, string? Note);
public sealed record TaxSettingsInput(string? TaxOfficeCode, string? TaxOfficeName, string? TaxAgentTaxCode, string? TaxAgentName, string? TaxAgentContract,
    string? TaxSigner);

/// <summary>
/// Khai thuế: lưu tờ khai đã lập theo kỳ (01/GTGT, 05/KK-TNCN) — lần đầu, bổ sung lần n (chỉ lập khi lần trước đã nộp), trạng thái chưa nộp / đã nộp,
/// ngày nộp, mã giao dịch điện tử. Số liệu chụp lại lúc lập / cập nhật (bản nháp); đã nộp thì khoá — số liệu sổ sách đổi sau đó được báo chênh lệch
/// để lập tờ khai bổ sung. Tờ khai 01/GTGT kỳ sau lấy [22] từ [43] của tờ khai kỳ trước đã nộp.
/// </summary>
public static class TaxFilingEndpoints
{
    private sealed record Row(int Id, string Form, string PeriodKind, int Year, int Period, int Version, string Values, string? Warnings, string Status,
        DateTime? FiledAt, string? TransactionNo, string? Note);

    private const string Cols = """
        id as "Id", form as "Form", period_kind as "PeriodKind", year as "Year", period as "Period", version as "Version", values::text as "Values",
        warnings::text as "Warnings", status as "Status", filed_at::timestamp as "FiledAt", transaction_no as "TransactionNo", note as "Note"
        """;

    /// <summary>Có giao dịch thì khoá dòng: cập nhật số liệu, đánh dấu nộp, huỷ, xoá lần lượt chờ nhau và xét trạng thái mới nhất.</summary>
    private static async Task<Row> LoadRow(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Row>($"select {Cols} from tax_filings where id = @id and company_id = @companyId{(tx is null ? "" : " for update")}", new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy tờ khai.", 404);

    private static Dictionary<string, decimal> Values(string json) => JsonSerializer.Deserialize<Dictionary<string, decimal>>(json) ?? [];

    /// <summary>Tính số liệu tờ khai của kỳ từ sổ sách (01/GTGT) hoặc bảng lương chi tiết nhân viên (05/KK-TNCN).</summary>
    internal static async Task<(Dictionary<string, decimal> Values, List<string> Warnings)> Compute(NpgsqlConnection conn, Db db, int companyId, string form,
        string kind, int year, int period)
    {
        var (from, to) = TaxFilingRules.Range(kind, year, period);
        if (form == "01/GTGT")
        {
            var full = await FinancialEndpoints.VatReturnFullAsync(conn, companyId, from, to);
            if (full.Allocation.Pending) throw new ErpException(VatAllocationEndpoints.PendingMessage, 409);
            var (v, w, carry) = (full.Values, full.Warnings, full.CarrySource);
            w.Insert(0, "Ghi chú: " + carry + ".");
            return (v, w);
        }
        var (rows, missing) = await PayrollEmployeeEndpoints.Load(db, companyId, year, from.Month, to.Month);
        if (rows.Count == 0)
            throw new ErpException($"{TaxFilingRules.Label(kind, year, period)} chưa có bảng lương chi tiết nhân viên — nhập bảng lương theo nhân viên trước (Tiền lương › Hạch toán tiền lương).");
        var d = PayrollEmployees.Declare(rows.Select(r => new PitRow(r.EmployeeCode, r.Residency, r.Taxable, r.Pit)).ToList());
        var values = new Dictionary<string, decimal>
        {
            ["employees"] = d.Employees, ["contract_employees"] = d.ContractEmployees, ["withheld"] = d.Withheld, ["withheld_resident"] = d.WithheldResident,
            ["withheld_nonresident"] = d.WithheldNonResident, ["taxable"] = d.Taxable, ["taxable_contract"] = d.TaxableContract,
            ["taxable_casual"] = d.TaxableCasual, ["taxable_nonresident"] = d.TaxableNonResident, ["taxable_withheld"] = d.TaxableWithheld,
            ["taxable_withheld_resident"] = d.TaxableWithheldResident, ["taxable_withheld_nonresident"] = d.TaxableWithheldNonResident,
            ["pit"] = d.Pit, ["pit_resident"] = d.PitResident, ["pit_nonresident"] = d.PitNonResident,
        };
        var warnings = new List<string>();
        if (missing.Count > 0) warnings.Add($"Tháng {string.Join(", ", missing)} chỉ có bảng lương theo bộ phận — không có trong tờ khai.");
        return (values, warnings);
    }

    /// <summary>Lập tờ khai nháp: lần đầu nếu kỳ chưa có; bổ sung lần n nếu lần khai sau cùng đã nộp (màn Khai thuế và agent Thuế dùng chung).</summary>
    internal static async Task<(int Id, int Version)> CreateAsync(NpgsqlConnection conn, Db db, int companyId, int userId, string form, string? periodKind, int year, int period)
    {
        if (!TaxFilingRules.Forms.Contains(form)) throw new ErpException("Mẫu tờ khai không hợp lệ (01/GTGT, 05/KK-TNCN).");
        var kind = periodKind?.Trim().ToUpperInvariant() ?? "";
        TaxFilingRules.Range(kind, year, period);
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('tax-filing:' || @companyId))", new { companyId }, tx);
        // Một loại kỳ cho mỗi năm của mỗi mẫu (khai tháng hoặc quý).
        var otherKind = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from tax_filings where company_id = @companyId and form = @form and year = @year and period_kind <> @kind)
            """, new { companyId, form, year, kind }, tx);
        if (otherKind) throw new ErpException($"Năm {year} đã khai {form} theo {(kind == "M" ? "quý" : "tháng")} — không lập theo {(kind == "M" ? "tháng" : "quý")}.");
        var last = await conn.QuerySingleOrDefaultAsync<(int Version, string Status)?>("""
            select version, status from tax_filings where company_id = @companyId and form = @form and period_kind = @kind and year = @year and period = @period
            order by version desc limit 1
            """, new { companyId, form, kind, year, period }, tx);
        if (last is { Status: "draft" })
            throw new ErpException($"{form} {TaxFilingRules.Label(kind, year, period)} đang có tờ khai {TaxFilingRules.VersionLabel(last.Value.Version).ToLowerInvariant()} chưa nộp — cập nhật số liệu tờ khai đó.", 409);
        var version = last is null ? 0 : last.Value.Version + 1;
        var (values, warnings) = await Compute(conn, db, companyId, form, kind, year, period);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into tax_filings(company_id, form, period_kind, year, period, version, values, warnings, created_by)
            values (@companyId, @form, @kind, @year, @period, @version, @values::jsonb, @warnings::jsonb, @u) returning id
            """, new { companyId, form, kind, year, period, version, values = JsonSerializer.Serialize(values), warnings = JsonSerializer.Serialize(warnings),
                u = userId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "tax_filings", id,
            $"{form} {TaxFilingRules.Label(kind, year, period)} {TaxFilingRules.VersionLabel(version)}");
        await tx.CommitAsync();
        return (id, version);
    }

    /// <summary>Lấy lại số liệu sổ sách cho tờ khai nháp.</summary>
    internal static async Task RefreshAsync(NpgsqlConnection conn, Db db, int companyId, int id)
    {
        await using var tx = await conn.BeginTransactionAsync();
        var r = await LoadRow(conn, tx, companyId, id);
        if (r.Status != "draft") throw new ErpException("Tờ khai đã nộp không cập nhật số liệu — lập tờ khai bổ sung.", 409);
        var (values, warnings) = await Compute(conn, db, companyId, r.Form, r.PeriodKind, r.Year, r.Period);
        await conn.ExecuteAsync("update tax_filings set values = @values::jsonb, warnings = @warnings::jsonb, values_at = now(), updated_at = now() where id = @id",
            new { id, values = JsonSerializer.Serialize(values), warnings = JsonSerializer.Serialize(warnings) }, tx);
        await tx.CommitAsync();
    }

    private static object Out(Row r) => new
    {
        id = r.Id, form = r.Form, period_kind = r.PeriodKind, year = r.Year, period = r.Period, version = r.Version,
        period_label = TaxFilingRules.Label(r.PeriodKind, r.Year, r.Period), version_label = TaxFilingRules.VersionLabel(r.Version),
        status = r.Status, filed_at = r.FiledAt, transaction_no = r.TransactionNo, note = r.Note,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/tax-filings").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<Row>($"""
                select {Cols} from tax_filings where company_id = @companyId and year = @year
                order by form, period_kind desc, period desc, version desc
                """, new { companyId = ctx.CompanyId(), year });
            return Results.Ok(rows.Select(r =>
            {
                var v = Values(r.Values);
                return new
                {
                    filing = Out(r),
                    // Số chính: GTGT còn phải nộp [40] / còn được khấu trừ chuyển kỳ sau [43]; TNCN đã khấu trừ.
                    payable = r.Form == "01/GTGT" ? v.GetValueOrDefault("40") : v.GetValueOrDefault("pit"),
                    carry = r.Form == "01/GTGT" ? v.GetValueOrDefault("43") : 0,
                };
            }));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadRow(conn, null, companyId, id);
            var values = Values(r.Values);
            // Bổ sung: so với lần khai ngay trước.
            List<TaxFilingDiff>? diff = null;
            if (r.Version > 0)
            {
                var prev = await conn.ExecuteScalarAsync<string?>("""
                    select values::text from tax_filings where company_id = @companyId and form = @Form and period_kind = @PeriodKind and year = @Year
                      and period = @Period and version = @v
                    """, new { companyId, r.Form, r.PeriodKind, r.Year, r.Period, v = r.Version - 1 });
                if (prev is not null) diff = TaxFilingRules.Diff(Values(prev), values);
            }
            // Số liệu sổ sách hiện tại khác số đã lập → nháp: cập nhật; đã nộp: lập tờ khai bổ sung.
            List<TaxFilingDiff>? live = null;
            string? liveError = null;
            try
            {
                var (now, _) = await Compute(conn, db, companyId, r.Form, r.PeriodKind, r.Year, r.Period);
                live = TaxFilingRules.Diff(values, now);
            }
            catch (ErpException e) { liveError = e.Message; }
            var latest = await conn.ExecuteScalarAsync<int>("""
                select max(version) from tax_filings where company_id = @companyId and form = @Form and period_kind = @PeriodKind and year = @Year and period = @Period
                """, new { companyId, r.Form, r.PeriodKind, r.Year, r.Period });
            return Results.Ok(new
            {
                filing = Out(r), values, warnings = r.Warnings is null ? [] : JsonSerializer.Deserialize<List<string>>(r.Warnings) ?? [],
                diff = diff?.Select(d => new { key = d.Key, declared = d.Declared, adjusted = d.Adjusted, difference = d.Difference }),
                live_diff = live?.Select(d => new { key = d.Key, declared = d.Declared, adjusted = d.Adjusted, difference = d.Difference }),
                live_error = liveError, is_latest = latest == r.Version,
            });
        }).RequirePerm(Perm.ReportView);

        // Lập tờ khai: lần đầu nếu kỳ chưa có; bổ sung lần n nếu lần khai sau cùng đã nộp.
        g.MapPost("", async (HttpContext ctx, Db db, TaxFilingCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (id, version) = await CreateAsync(conn, db, companyId, ctx.UserId(), i.Form, i.PeriodKind, i.Year, i.Period);
            return Results.Ok(new { id, version });
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/{id:int}/refresh", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await RefreshAsync(conn, db, companyId, id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/{id:int}/file", async (HttpContext ctx, Db db, int id, TaxFilingFileInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadRow(conn, tx, companyId, id);
            if (r.Status != "draft") throw new ErpException("Tờ khai đã đánh dấu nộp.", 409);
            var (_, to) = TaxFilingRules.Range(r.PeriodKind, r.Year, r.Period);
            var no = string.IsNullOrWhiteSpace(i.TransactionNo) ? null : i.TransactionNo.Trim();
            TaxFilingRules.EnsureFiling(i.FiledAt, to, no);
            await conn.ExecuteAsync("""
                update tax_filings set status = 'filed', filed_at = @d::date, transaction_no = @no, note = @note, updated_at = now() where id = @id
                """, new { id, d = i.FiledAt.Date, no, note = string.IsNullOrWhiteSpace(i.Note) ? r.Note : i.Note.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "file", "tax_filings", id, $"{r.Form} {TaxFilingRules.Label(r.PeriodKind, r.Year, r.Period)} {no}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Huỷ trạng thái đã nộp (đánh dấu nhầm): chỉ lần khai sau cùng.
        g.MapPost("/{id:int}/unfile", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadRow(conn, tx, companyId, id);
            if (r.Status != "filed") throw new ErpException("Tờ khai chưa nộp.", 409);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from tax_filings where company_id = @companyId and form = @Form and period_kind = @PeriodKind and year = @Year
                                  and period = @Period and version > @Version)
                    """, new { companyId, r.Form, r.PeriodKind, r.Year, r.Period, r.Version }, tx))
                throw new ErpException("Đã có tờ khai bổ sung sau lần này — không huỷ trạng thái đã nộp.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vat_adjustments where source_filing_id = @id)", new { id }, tx))
                throw new ErpException("Tờ khai bổ sung này đã khai điều chỉnh [37] / [38] ở kỳ sau — xoá dòng điều chỉnh đó trước.", 409);
            await conn.ExecuteAsync("update tax_filings set status = 'draft', filed_at = null, transaction_no = null, updated_at = now() where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "unfile", "tax_filings", id, $"{r.Form} {TaxFilingRules.Label(r.PeriodKind, r.Year, r.Period)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadRow(conn, tx, companyId, id);
            if (r.Status != "draft") throw new ErpException("Tờ khai đã nộp không xoá được.", 409);
            await conn.ExecuteAsync("delete from tax_filings where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "tax_filings", id, $"{r.Form} {TaxFilingRules.Label(r.PeriodKind, r.Year, r.Period)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadRow(conn, null, companyId, id);
            if (r.Form != "01/GTGT") throw new ErpException("Tệp XML hiện lập cho tờ khai 01/GTGT.");
            var c = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode, string? OfficeCode, string? OfficeName, string? AgentTax,
                string? AgentName, string? AgentContract, string? Signer)>("""
                select name, address, tax_code, tax_office_code, tax_office_name, tax_agent_tax_code, tax_agent_name, tax_agent_contract,
                       coalesce(tax_signer, director)
                from companies where id = @companyId
                """, new { companyId });
            var (from, to) = TaxFilingRules.Range(r.PeriodKind, r.Year, r.Period);
            var xml = VatReturnXml.Build(new VatTaxpayer(c.TaxCode ?? "", c.Name ?? "", c.Address), from, to, Values(r.Values), DateTime.Now, r.Version,
                new TaxOfficeInfo(c.OfficeCode, c.OfficeName, c.AgentTax, c.AgentName, c.AgentContract, c.Signer));
            var name = $"01GTGT-{c.TaxCode?.Trim()}-{(r.PeriodKind == "M" ? "T" : "Q")}{r.Period}-{r.Year}{(r.Version > 0 ? $"-BS{r.Version}" : "")}.xml";
            return Results.File(System.Text.Encoding.UTF8.GetBytes(xml), "application/xml", name);
        }).RequirePerm(Perm.ReportView);

        // Thông tin cơ quan thuế quản lý, đại lý thuế, người ký tờ khai (phần thông tin chung của tờ khai).
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QuerySingleAsync("""
                select tax_code, tax_office_code, tax_office_name, tax_agent_tax_code, tax_agent_name, tax_agent_contract, tax_signer, director
                from companies where id = @companyId
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, TaxSettingsInput i) =>
        {
            static string? T(string? s, int max, string label)
            {
                var t = s?.Trim();
                if (string.IsNullOrEmpty(t)) return null;
                return t.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : t;
            }
            var agentTax = T(i.TaxAgentTaxCode, 20, "MST đại lý thuế");
            if (agentTax is not null && !System.Text.RegularExpressions.Regex.IsMatch(agentTax, @"^\d{10}(-\d{3})?$"))
                throw new ErpException("MST đại lý thuế phải có 10 số (hoặc 10 số-3 số).");
            var code = T(i.TaxOfficeCode, 10, "Mã cơ quan thuế");
            if (code is not null && !System.Text.RegularExpressions.Regex.IsMatch(code, @"^\d{3,5}$")) throw new ErpException("Mã cơ quan thuế gồm 3–5 chữ số.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                update companies set tax_office_code = @code, tax_office_name = @name, tax_agent_tax_code = @agentTax, tax_agent_name = @agentName,
                       tax_agent_contract = @contract, tax_signer = @signer where id = @companyId
                """, new { companyId = ctx.CompanyId(), code, name = T(i.TaxOfficeName, 200, "Tên cơ quan thuế"), agentTax,
                    agentName = T(i.TaxAgentName, 200, "Tên đại lý thuế"), contract = T(i.TaxAgentContract, 100, "Số hợp đồng đại lý"),
                    signer = T(i.TaxSigner, 150, "Người ký tờ khai") });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "tax-settings", ctx.CompanyId());
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);
    }
}
