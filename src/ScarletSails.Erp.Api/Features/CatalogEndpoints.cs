using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AccountInput(string? Code, string? Name, string? NameEn, string? ParentCode, string? Nature, bool TrackPartner, bool IsActive = true);
public sealed record RateInput(string Currency, DateTime RateDate, decimal Rate);
/// <summary>Loại tiền / loại vàng tiền tệ: kind = currency | gold; vàng cần đơn vị tính (chỉ, lượng, gram…), tỷ giá là giá VNĐ cho một đơn vị.</summary>
public sealed record CurrencyInput(string Code, string Name, int Decimals, string? Kind, string? Unit);
/// <param name="Id">Sửa dòng có sẵn (đổi được chi tiết vụ việc / mã thống kê / khoản mục phí); trống = thêm, trùng khoá thì thay số.</param>
public sealed record OpeningInput(string Account, int? PartnerId, decimal Debit, decimal Credit, decimal DebitFc, decimal CreditFc, string? Currency,
    int? JobId = null, int? StatCodeId = null, int? ExpenseItemId = null, int? Id = null);

public static class CatalogEndpoints
{
    private static CurrencyInput CleanCurrency(CurrencyInput i)
    {
        var code = (i.Code ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z][A-Z0-9]{2}$")) throw new ErpException("Mã loại tiền gồm 3 ký tự chữ / số, bắt đầu bằng chữ (USD, XAU…).");
        var name = (i.Name ?? "").Trim();
        if (name.Length == 0) throw new ErpException("Chưa nhập tên.");
        if (name.Length > 80) throw new ErpException("Tên tối đa 80 ký tự.");
        if (i.Decimals is < 0 or > 2) throw new ErpException("Số lẻ từ 0 đến 2.");
        var kind = string.IsNullOrWhiteSpace(i.Kind) ? "currency" : i.Kind.Trim();
        if (kind is not ("currency" or "gold")) throw new ErpException("Loại phải là tiền tệ hoặc vàng tiền tệ.");
        var unit = string.IsNullOrWhiteSpace(i.Unit) ? null : i.Unit.Trim();
        if (kind == "gold" && unit is null) throw new ErpException("Vàng tiền tệ cần đơn vị tính (chỉ, lượng, gram…).");
        if (unit is { Length: > 20 }) throw new ErpException("Đơn vị tính tối đa 20 ký tự.");
        return new(code, name, i.Decimals, kind, kind == "gold" ? unit : null);
    }

    /// <summary>Khai báo danh mục dùng chung cho màn nhập tay và nhập Excel.</summary>
    internal static readonly CrudSpec BankAccountSpec = new CrudSpec("/bank-accounts", "bank_accounts", "tài khoản ngân hàng",
        [
            new("code", "Mã", Required: true, MaxLength: 30),
            new("account_no", "Số tài khoản", Required: true, MaxLength: 40),
            new("bank_name", "Ngân hàng", Required: true, MaxLength: 200),
            new("branch", "Chi nhánh", MaxLength: 200),
            new("gl_account", "TK kế toán", Required: true, MaxLength: 20),
            new("currency", "Loại tiền", Required: true, MaxLength: 3),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select b.id, b.code, b.account_no, b.bank_name, b.branch, b.gl_account, a.name as gl_account_name, b.currency, b.is_active
        from bank_accounts b left join accounts a on a.company_id = b.company_id and a.code = b.gl_account
        where b.company_id = @company_id order by b.code
        """,
        async (conn, companyId, v) =>
        {
            var gl = (string)v["gl_account"]!;
            if (!gl.StartsWith("112", StringComparison.Ordinal))
                throw new ErpException("TK kế toán của tài khoản ngân hàng phải là TK 112x.");
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @gl
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, gl });
            if (!ok) throw new ErpException($"TK {gl} không tồn tại hoặc không phải tài khoản chi tiết.");
            v["currency"] = ((string)v["currency"]!).Trim().ToUpperInvariant();
            var kind = await conn.ExecuteScalarAsync<string?>("select kind from currencies where code = @c", new { c = v["currency"] })
                       ?? throw new ErpException($"Loại tiền {v["currency"]} không có trong danh mục.");
            if (GoldRules.BankAccountProblem(gl, (string)v["currency"]!, kind == "gold") is { } p) throw new ErpException(p);
        });

    /// <summary>Khai báo danh mục dùng chung cho màn nhập tay và nhập Excel.</summary>
    internal static readonly CrudSpec PartnerSpec = new CrudSpec("/partners", "partners", "đối tượng",
        [
            new("code", "Mã đối tượng", Required: true, MaxLength: 30),
            new("name", "Tên đối tượng", Required: true, MaxLength: 250),
            new("tax_code", "Mã số thuế", MaxLength: 20),
            new("id_card_no", "Số CCCD / CMND", MaxLength: 20),
            new("address", "Địa chỉ", MaxLength: 500),
            new("phone", "Điện thoại", MaxLength: 50),
            new("email", "Email", MaxLength: 150),
            new("contact_person", "Người liên hệ", MaxLength: 150),
            new("is_customer", "Khách hàng", FieldType.Bool),
            new("is_supplier", "Nhà cung cấp", FieldType.Bool),
            new("is_employee", "Nhân viên", FieldType.Bool),
            new("qc_delivery", "Kiểm trước khi giao", FieldType.Bool),
            new("group_id", "Nhóm đối tượng", FieldType.Int),
            new("bank_account_no", "Số tài khoản", MaxLength: 40),
            new("bank_name", "Ngân hàng", MaxLength: 200),
            new("payment_terms_days", "Hạn thanh toán (ngày)", FieldType.Int),
            new("credit_limit", "Hạn mức nợ", FieldType.Decimal),
            new("note", "Ghi chú", MaxLength: 1000),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select p.id, p.code, p.name, p.tax_code, p.id_card_no, p.address, p.phone, p.email, p.contact_person, p.is_customer, p.is_supplier, p.is_employee,
               p.group_id, g.code as group_code, g.name as group_name, p.bank_account_no, p.bank_name, p.payment_terms_days, p.credit_limit, p.note, p.is_active, p.qc_delivery,
               (select count(*) from attachments f where f.partner_id = p.id)::int as file_count
        from partners p left join partner_groups g on g.id = p.group_id where p.company_id = @company_id order by p.code
        """,
        async (conn, companyId, v) =>
        {
            if (v["is_customer"] is false && v["is_supplier"] is false && v["is_employee"] is false)
                throw new ErpException("Chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên.");
            if (v.GetValueOrDefault("qc_delivery") is null) v["qc_delivery"] = false;
            if (v.GetValueOrDefault("credit_limit") is decimal cl && cl < 0) throw new ErpException("Hạn mức nợ không được âm.");
            if (v.GetValueOrDefault("payment_terms_days") is int td && td < 0) throw new ErpException("Hạn thanh toán (ngày) không được âm.");
            if (v.GetValueOrDefault("group_id") is int gid && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from partner_groups where id = @gid and company_id = @companyId)", new { gid, companyId }))
                throw new ErpException("Nhóm đối tượng không thuộc đơn vị đang làm việc.");
        });

    /// <summary>Nhóm đối tượng (nhóm khách hàng / nhà cung cấp) — lọc, tổng hợp công nợ theo nhóm.</summary>
    internal static readonly CrudSpec PartnerGroupSpec = new("/partner-groups", "partner_groups", "nhóm đối tượng",
        [new("code", "Mã nhóm", Required: true, MaxLength: 30), new("name", "Tên nhóm", Required: true, MaxLength: 200),
         new("credit_limit", "Hạn mức nợ mỗi khách", FieldType.Decimal), new("group_limit", "Hạn mức chung cả nhóm", FieldType.Decimal)],
        """
        select g.id, g.code, g.name, g.credit_limit, g.group_limit, (select count(*) from partners p where p.group_id = g.id)::int as partners
        from partner_groups g where g.company_id = @company_id order by g.code
        """, (_, _, v) =>
        {
            if (v.GetValueOrDefault("credit_limit") is decimal l && l < 0) throw new ErpException("Hạn mức nợ không được âm.");
            if (v.GetValueOrDefault("group_limit") is decimal gl && gl < 0) throw new ErpException("Hạn mức chung cả nhóm không được âm.");
            return Task.CompletedTask;
        });

    private sealed record AccountFlags(bool IsDetail, bool TrackPartner);

    public const string AccountListSql = """
        select a.id, a.code, a.name, a.name_en, a.parent_code, a.level, a.nature, a.track_partner, a.is_active,
               not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) as is_detail
        from accounts a where a.company_id = @companyId order by a.code
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // ---------------- Hệ thống tài khoản ----------------
        g.MapGet("/accounts", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(AccountListSql, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView).ScopeAware();

        g.MapPost("/accounts", async (HttpContext ctx, Db db, AccountInput input) =>
        {
            var companyId = ctx.CompanyId();
            var code = input.Code?.Trim() ?? "";
            if (code.Length is < 3 or > 20 || !code.All(char.IsLetterOrDigit))
                throw new ErpException("Số tài khoản gồm 3–20 chữ/số, không dấu cách.");
            if (string.IsNullOrWhiteSpace(input.Name)) throw new ErpException("Chưa nhập tên tài khoản.");
            var parent = string.IsNullOrWhiteSpace(input.ParentCode) ? null : input.ParentCode.Trim();

            await using var conn = await db.OpenAsync();
            var level = 1;
            if (parent != null)
            {
                var p = await conn.QuerySingleOrDefaultAsync<int?>(
                    "select level from accounts where company_id = @companyId and code = @parent", new { companyId, parent })
                    ?? throw new ErpException($"Tài khoản cấp trên {parent} không tồn tại.");
                if (!code.StartsWith(parent, StringComparison.Ordinal))
                    throw new ErpException($"Số tài khoản con phải bắt đầu bằng số tài khoản cấp trên ({parent}).");
                if (await AccountUsed(conn, companyId, parent))
                    throw new ErpException($"Tài khoản {parent} đã có số liệu, không thể mở thêm tài khoản con. Hãy chuyển số liệu sang tài khoản chi tiết trước.");
                level = p + 1;
            }
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into accounts(company_id, code, name, name_en, parent_code, level, nature, track_partner, is_active)
                values (@companyId, @code, @name, @nameEn, @parent, @level, @nature, @TrackPartner, @IsActive) returning id
                """, new { companyId, code, name = input.Name.Trim(), nameEn = input.NameEn?.Trim(), parent, level,
                    nature = NormalizeNature(input.Nature), input.TrackPartner, input.IsActive });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "account", code);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/accounts/{id:int}", async (HttpContext ctx, Db db, int id, AccountInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (string.IsNullOrWhiteSpace(input.Name)) throw new ErpException("Chưa nhập tên tài khoản.");
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                update accounts set name = @name, name_en = @nameEn, nature = @nature, track_partner = @TrackPartner, is_active = @IsActive
                where id = @id and company_id = @companyId
                """, new { id, companyId, name = input.Name.Trim(), nameEn = input.NameEn?.Trim(),
                    nature = NormalizeNature(input.Nature), input.TrackPartner, input.IsActive });
            if (n == 0) throw new ErpException("Không tìm thấy tài khoản.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "account", id);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/accounts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var code = await conn.ExecuteScalarAsync<string?>(
                "select code from accounts where id = @id and company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy tài khoản.", 404);
            if (await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from accounts where company_id = @companyId and parent_code = @code)", new { companyId, code }))
                throw new ErpException("Tài khoản đang có tài khoản con, không thể xoá.");
            if (await AccountUsed(conn, companyId, code) || await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from bank_accounts where company_id = @companyId and gl_account = @code)", new { companyId, code }))
                throw new ErpException("Tài khoản đã được sử dụng, chỉ có thể ngừng sử dụng.");
            await conn.ExecuteAsync("delete from accounts where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "account", code);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- Đối tượng (khách hàng / nhà cung cấp / nhân viên) ----------------
        SimpleCrud.Map(g, PartnerSpec, Perm.CatView, Perm.CatEdit);
        SimpleCrud.Map(g, PartnerGroupSpec, Perm.CatView, Perm.CatEdit);

        // ---------------- Tài khoản ngân hàng ----------------
        SimpleCrud.Map(g, BankAccountSpec, Perm.CatView, Perm.CatEdit);

        // ---------------- Vụ việc ----------------
        SimpleCrud.Map(g, new CrudSpec("/jobs", "jobs", "vụ việc",
        [
            new("code", "Mã vụ việc", Required: true, MaxLength: 30),
            new("name", "Tên vụ việc", Required: true, MaxLength: 250),
            new("start_date", "Ngày bắt đầu", FieldType.Date),
            new("end_date", "Ngày kết thúc", FieldType.Date),
            new("is_active", "Đang dùng", FieldType.Bool),
            new("partner_id", "Khách hàng", FieldType.Int),
            new("manager", "Người phụ trách", MaxLength: 150),
            new("contract_value", "Giá trị hợp đồng", FieldType.Decimal),
            new("status", "Trạng thái", MaxLength: 12),
            new("note", "Ghi chú", MaxLength: 2000),
        ],
        """
        select j.id, j.code, j.name, j.start_date, j.end_date, j.is_active, j.partner_id, p.code as partner_code, p.name as partner_name,
               j.manager, j.contract_value, j.status, j.note, (select count(*) from attachments f where f.job_id = j.id)::int as file_count
        from jobs j left join partners p on p.id = j.partner_id where j.company_id = @company_id order by j.code
        """, async (conn, companyId, v) =>
        {
            v["contract_value"] ??= 0m;
            v["status"] ??= "active";
            if (v["status"] is not ("planned" or "active" or "done" or "cancelled")) throw new ErpException("Trạng thái dự án không hợp lệ.");
            if ((decimal)v["contract_value"]! < 0) throw new ErpException("Giá trị hợp đồng không được âm.");
            if (v["start_date"] is DateTime s0 && v["end_date"] is DateTime e0 && e0 < s0) throw new ErpException("Ngày kết thúc phải sau ngày bắt đầu.");
            if (v["partner_id"] is int pid && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }))
                throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        }), Perm.CatView, Perm.CatEdit);

        // ---------------- Tiền tệ & tỷ giá (dùng chung mọi đơn vị) ----------------
        g.MapGet("/currencies", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.code, c.name, c.decimals, c.kind, c.unit,
                       (select r.rate from exchange_rates r where r.currency = c.code order by r.rate_date desc limit 1) as last_rate,
                       (select r.rate_date from exchange_rates r where r.currency = c.code order by r.rate_date desc limit 1) as last_rate_date
                from currencies c order by c.code = 'VND' desc, c.kind, c.code
                """));
        }).ScopeAware();

        // Thêm / sửa loại tiền, loại vàng tiền tệ (danh mục dùng chung mọi đơn vị). Đã có chứng từ / số dư thì không đổi số lẻ, loại.
        g.MapPost("/currencies", async (HttpContext ctx, Db db, CurrencyInput input) =>
        {
            var c = CleanCurrency(input);
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from currencies where code = @Code)", c))
                throw new ErpException($"Mã {c.Code} đã có trong danh mục.", 409);
            await conn.ExecuteAsync("insert into currencies(code, name, decimals, kind, unit) values (@Code, @Name, @Decimals, @Kind, @Unit)", c);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "create", "currency", c.Code, $"{c.Name} ({c.Kind})");
            return Results.Ok(new { code = c.Code });
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/currencies/{code}", async (HttpContext ctx, Db db, string code, CurrencyInput input) =>
        {
            var c = CleanCurrency(input with { Code = code });
            if (c.Code == "VND") throw new ErpException("Không sửa đồng tiền hạch toán VND.");
            await using var conn = await db.OpenAsync();
            var old = await conn.QuerySingleOrDefaultAsync<(short Decimals, string Kind)?>("select decimals, kind from currencies where code = @Code", c)
                      ?? throw new ErpException($"Không có loại tiền {c.Code}.", 404);
            if ((old.Decimals != c.Decimals || old.Kind != c.Kind) && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from vouchers where currency = @Code) or exists(select 1 from opening_balances where currency = @Code)
                        or exists(select 1 from ledger_entries where currency = @Code)
                    """, c))
                throw new ErpException($"{c.Code} đã có chứng từ / số dư — không đổi số lẻ hoặc loại (tiền tệ / vàng) được nữa.");
            await conn.ExecuteAsync("update currencies set name = @Name, decimals = @Decimals, kind = @Kind, unit = @Unit where code = @Code", c);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "currency", c.Code, $"{c.Name} ({c.Kind})");
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapGet("/exchange-rates", async (Db db, string? currency) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, currency, rate_date, rate from exchange_rates
                where (@currency::text is null or currency = @currency) order by rate_date desc, currency limit 2000
                """, new { currency }));
        });

        // Tỷ giá gần nhất tính đến ngày chứng từ — form chứng từ tự điền.
        g.MapGet("/exchange-rates/at", async (Db db, string currency, DateTime date) =>
        {
            await using var conn = await db.OpenAsync();
            var rate = currency == "VND" ? 1 : await conn.ExecuteScalarAsync<decimal?>("""
                select rate from exchange_rates where currency = @currency and rate_date <= @date::date
                order by rate_date desc limit 1
                """, new { currency, date });
            return Results.Ok(new { currency, rate });
        }).ScopeAware();

        g.MapPost("/exchange-rates", async (HttpContext ctx, Db db, RateInput input) =>
        {
            if (input.Rate <= 0) throw new ErpException("Tỷ giá phải lớn hơn 0.");
            if (input.Currency == "VND") throw new ErpException("Không cần khai tỷ giá cho VND.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into exchange_rates(currency, rate_date, rate) values (@Currency, @RateDate::date, @Rate)
                on conflict (currency, rate_date) do update set rate = excluded.rate
                """, input);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "upsert", "exchange_rate", $"{input.Currency} {input.RateDate:yyyy-MM-dd}", input.Rate.ToString());
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/exchange-rates/{id:int}", async (Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from exchange_rates where id = @id", new { id });
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- Số dư đầu kỳ ----------------
        g.MapGet("/opening-balances", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.account, a.name as account_name, o.partner_id, p.code as partner_code, p.name as partner_name,
                       o.debit, o.credit, o.debit_fc, o.credit_fc, o.currency, o.job_id, j.code as job_code, j.name as job_name,
                       o.stat_code_id, s.code as stat_code, o.expense_item_id, e.code as expense_item_code
                from opening_balances o
                left join jobs j on j.id = o.job_id left join stat_codes s on s.id = o.stat_code_id left join expense_items e on e.id = o.expense_item_id
                left join accounts a on a.company_id = o.company_id and a.code = o.account
                left join partners p on p.id = o.partner_id
                where o.company_id = @companyId order by o.account, p.code, j.code, s.code, e.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        g.MapPost("/opening-balances", async (HttpContext ctx, Db db, OpeningInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (input.Debit < 0 || input.Credit < 0) throw new ErpException("Số dư không được âm.");
            if (input.Debit > 0 && input.Credit > 0) throw new ErpException("Mỗi dòng chỉ nhập dư Nợ hoặc dư Có.");
            await using var conn = await db.OpenAsync();
            var acc = await conn.QuerySingleOrDefaultAsync<AccountFlags>("""
                select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) as "IsDetail",
                       a.track_partner as "TrackPartner"
                from accounts a where a.company_id = @companyId and a.code = @Account
                """, new { companyId, input.Account }) ?? throw new ErpException($"Tài khoản {input.Account} không tồn tại.");
            if (!acc.IsDetail) throw new ErpException("Chỉ nhập số dư cho tài khoản chi tiết.");
            if (acc.TrackPartner && input.PartnerId is null) throw new ErpException($"TK {input.Account} cần nhập số dư theo từng đối tượng.");
            if (input.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }))
                throw new ErpException("Đối tượng không thuộc đơn vị.");
            foreach (var (table, did, label) in new[] { ("jobs", input.JobId, "Vụ việc"), ("stat_codes", input.StatCodeId, "Mã thống kê"), ("expense_items", input.ExpenseItemId, "Khoản mục phí") })
                if (did is int x && !await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where id = @x and company_id = @companyId)", new { x, companyId }))
                    throw new ErpException($"{label} không thuộc đơn vị.");
            var cur = string.IsNullOrWhiteSpace(input.Currency) ? "VND" : input.Currency.Trim().ToUpperInvariant();
            var curKind = await conn.ExecuteScalarAsync<string?>("select kind from currencies where code = @cur", new { cur })
                          ?? throw new ErpException($"Loại tiền {cur} không có trong danh mục.");
            if (GoldRules.OpeningProblem(input.Account, cur, curKind == "gold") is { } goldProblem) throw new ErpException(goldProblem);
            if (curKind == "gold" && (input.Debit > 0 && input.DebitFc <= 0 || input.Credit > 0 && input.CreditFc <= 0))
                throw new ErpException("Số dư vàng: nhập cả khối lượng và giá trị VNĐ.");
            var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
            await VoucherService.EnsurePeriodOpen(conn, null, companyId, start);

            var prm = new { companyId, input.Id, input.Account, input.PartnerId, input.Debit, input.Credit, input.DebitFc, input.CreditFc, input.Currency, input.JobId, input.StatCodeId, input.ExpenseItemId };
            if (input.Id is not null)
            {
                if (await conn.ExecuteScalarAsync<bool>("""
                        select exists(select 1 from opening_balances where company_id = @companyId and account = @Account and id <> @Id and partner_id is not distinct from @PartnerId::int
                          and job_id is not distinct from @JobId::int and stat_code_id is not distinct from @StatCodeId::int and expense_item_id is not distinct from @ExpenseItemId::int)
                        """, prm))
                    throw new ErpException("Đã có dòng số dư cùng tài khoản, đối tượng và chi tiết — sửa dòng đó.", 409);
                if (await conn.ExecuteAsync("""
                        update opening_balances set debit = @Debit, credit = @Credit, debit_fc = @DebitFc, credit_fc = @CreditFc, currency = coalesce(@Currency, 'VND'),
                               job_id = @JobId, stat_code_id = @StatCodeId, expense_item_id = @ExpenseItemId
                        where id = @Id and company_id = @companyId and account = @Account and partner_id is not distinct from @PartnerId::int
                        """, prm) == 0)
                    throw new ErpException("Không tìm thấy dòng số dư (hoặc đã đổi tài khoản, đối tượng).", 404);
            }
            else await conn.ExecuteAsync("""
                insert into opening_balances(company_id, account, partner_id, debit, credit, debit_fc, credit_fc, currency, job_id, stat_code_id, expense_item_id)
                values (@companyId, @Account, @PartnerId, @Debit, @Credit, @DebitFc, @CreditFc, coalesce(@Currency, 'VND'), @JobId, @StatCodeId, @ExpenseItemId)
                on conflict (company_id, account, coalesce(partner_id, 0), coalesce(job_id, 0), coalesce(stat_code_id, 0), coalesce(expense_item_id, 0))
                do update set debit = excluded.debit, credit = excluded.credit, debit_fc = excluded.debit_fc,
                              credit_fc = excluded.credit_fc, currency = excluded.currency
                """, prm);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "upsert", "opening_balance", input.Account, $"{input.PartnerId} {input.Debit}/{input.Credit}");
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/opening-balances/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
            await VoucherService.EnsurePeriodOpen(conn, null, companyId, start);
            await conn.ExecuteAsync("delete from opening_balances where id = @id and company_id = @companyId", new { id, companyId });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "opening_balance", id);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    private static string NormalizeNature(string? n) => n?.Trim().ToUpperInvariant() switch
    {
        "D" => "D",
        "C" => "C",
        _ => "B",
    };

    private static Task<bool> AccountUsed(System.Data.IDbConnection conn, int companyId, string code)
        => conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from ledger_entries where company_id = @companyId and account = @code)
                or exists(select 1 from voucher_lines l join vouchers v on v.id = l.voucher_id
                          where v.company_id = @companyId and (l.debit_account = @code or l.credit_account = @code))
                or exists(select 1 from opening_balances where company_id = @companyId and account = @code)
                or exists(select 1 from vouchers where company_id = @companyId and header_account = @code)
            """, new { companyId, code });
}
