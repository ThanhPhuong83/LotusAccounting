using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.RelatedParty;

namespace ScarletSails.Erp.Api.Features;

public sealed record RptPartyInput(string Code, string Name, string? Country, string? TaxCode, string? NoTaxCodeReason, bool IsIndividual, List<string>? Forms,
    DateTime? ValidFrom, DateTime? ValidTo, decimal? CitRate, bool HasIncentive, string? Note, bool IsActive, List<int>? PartnerIds);

public sealed record RptMapInput(string Side, string Prefix, string? Category);

public sealed record RptSettingsInput(bool IsCreditOrInsurance, List<string>? InterestExpenseAccounts, List<string>? InterestExpenseContra,
    List<string>? InterestIncomeAccounts, List<string>? PurchaseContra, List<string>? SaleContra, decimal CapPercent, int CarryYears, decimal Ex2aRevenue,
    decimal Ex2aRpt, decimal Ex2cRevenue, decimal MarginDistribution, decimal MarginProduction, decimal MarginProcessing, List<RptMapInput>? Map);

public sealed record RptOpeningLine(int OriginYear, decimal Amount, string? Note);
public sealed record RptOpeningInput(List<RptOpeningLine>? Lines);

public sealed record RptRateInput(string Label, decimal? Hs, decimal? Apa, decimal? Actual);

public sealed record RptDossierInput(int PartyId, string Category, decimal? SaleArm, string? SaleMethod, decimal? PurchaseArm, string? PurchaseMethod,
    decimal? Collection, bool Apa);

public sealed record RptDeclarationInput(string? Sector, bool HasIntangible, bool CompanyIncentive, bool Apa, bool Ex1, bool Ex2a, bool Ex2b, bool Ex2c,
    bool IncludeB4, bool IncludeB6, bool IncludeB11, Dictionary<string, decimal?[]>? ProfitInputs, List<RptRateInput>? Rates, List<RptDossierInput>? Dossier);

/// <param name="Category">Dòng Mục III; null khi Exclude = true (không tính dòng này).</param>
public sealed record RptOverrideInput(string? Category, bool Exclude, string Reason);

public sealed record RptReasonInput(string Reason);

/// <summary>
/// Giao dịch liên kết theo Nghị định 255/2026/NĐ-CP (166): danh mục bên liên kết, thiết lập (ánh xạ TK, tham số), kê khai Phụ lục I theo năm,
/// khống chế chi phí lãi vay + chuyển kỳ, chốt → điều chỉnh 03/TNDN (B4 / B6 / B11).
/// </summary>
public static class RelatedPartyEndpoints
{
    private const int MinReason = 10;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/rpt").RequireAuthorization().CompanyScope();

        g.MapGet("/meta", () => Results.Ok(new
        {
            decree = Decree, first_year = FirstYear,
            forms = Forms.Select(f => new { letter = f.Letter, text = f.Text }),
            categories = Categories.Select(c => new { code = c.Code, name = c.Name }),
            methods = Methods.Select(m => new { code = m, name = MethodNames[m] }),
            sectors = Sectors.Select(s => new { code = s.Key, name = s.Value }),
            cap_exempt = CapExempt.Select(c => new { code = c.Key, name = c.Value }),
            profit_input_rows = InputRows,
        })).RequirePerm(Perm.ReportView);

        // ---------------------------------------------------------------- Bên liên kết
        g.MapGet("/parties", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var parties = await RelatedPartyService.PartiesAsync(conn, companyId);
            var links = (await conn.QueryAsync<(int PartyId, int PartnerId, string Code, string Name)>("""
                select pp.party_id, p.id, p.code, p.name from rpt_party_partners pp join partners p on p.id = pp.partner_id
                where pp.company_id = @companyId order by p.code
                """, new { companyId })).ToLookup(l => l.PartyId);
            return Results.Ok(parties.Select(p => new
            {
                p.Id, p.Code, p.Name, p.Country, p.TaxCode, p.NoTaxCodeReason, p.IsIndividual, p.Forms, p.ValidFrom, p.ValidTo, p.CitRate, p.HasIncentive, p.Note,
                p.IsActive, partners = links[p.Id].Select(l => new { id = l.PartnerId, code = l.Code, name = l.Name }),
            }));
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/parties", async (HttpContext ctx, Db db, RptPartyInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidatePartyAsync(conn, tx, companyId, null, i);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into rpt_parties(company_id, code, name, country, tax_code, no_tax_code_reason, is_individual, forms, valid_from, valid_to, cit_rate,
                    has_incentive, note, is_active, created_by)
                values (@companyId, @Code, @Name, @Country, @TaxCode, @Reason, @IsIndividual, @Forms, @ValidFrom, @ValidTo, @CitRate, @HasIncentive, @Note, @IsActive, @u)
                returning id
                """, new { companyId, v.Code, v.Name, v.Country, v.TaxCode, v.Reason, i.IsIndividual, v.Forms, i.ValidFrom, i.ValidTo, i.CitRate, i.HasIncentive,
                    v.Note, i.IsActive, u = ctx.UserId() }, tx);
            await LinkPartnersAsync(conn, tx, companyId, id, v.Partners);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "rpt-party", id, Describe(v, i));
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/parties/{id:int}", async (HttpContext ctx, Db db, int id, RptPartyInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidatePartyAsync(conn, tx, companyId, id, i);
            var n = await conn.ExecuteAsync("""
                update rpt_parties set code = @Code, name = @Name, country = @Country, tax_code = @TaxCode, no_tax_code_reason = @Reason, is_individual = @IsIndividual,
                    forms = @Forms, valid_from = @ValidFrom, valid_to = @ValidTo, cit_rate = @CitRate, has_incentive = @HasIncentive, note = @Note, is_active = @IsActive,
                    updated_by = @u, updated_at = now()
                where id = @id and company_id = @companyId
                """, new { id, companyId, v.Code, v.Name, v.Country, v.TaxCode, v.Reason, i.IsIndividual, v.Forms, i.ValidFrom, i.ValidTo, i.CitRate, i.HasIncentive,
                    v.Note, i.IsActive, u = ctx.UserId() }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy bên liên kết.", 404);
            await conn.ExecuteAsync("delete from rpt_party_partners where party_id = @id", new { id }, tx);
            await LinkPartnersAsync(conn, tx, companyId, id, v.Partners);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rpt-party", id, Describe(v, i));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/parties/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var snaps = await conn.QueryAsync<(int Year, string? Snapshot)>(
                "select year, snapshot::text from rpt_declarations where company_id = @companyId and status = 'confirmed'", new { companyId }, tx);
            var used = snaps.Where(s => RelatedPartyService.SnapshotParties(s.Snapshot).Contains(id)).Select(s => s.Year).ToList();
            if (used.Count > 0)
                throw new ErpException($"Bên liên kết có giao dịch trong kê khai đã chốt năm {string.Join(", ", used)} — bỏ chốt trước hoặc chuyển sang ngừng dùng.", 409);
            var name = await conn.ExecuteScalarAsync<string?>("delete from rpt_parties where id = @id and company_id = @companyId returning name", new { id, companyId }, tx)
                       ?? throw new ErpException("Không tìm thấy bên liên kết.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "rpt-party", id, name);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------------------------------------------------------- Thiết lập
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await RelatedPartyService.SettingsAsync(conn, companyId);
            var map = await RelatedPartyService.MapAsync(conn, companyId);
            var opening = await conn.QueryAsync("select origin_year, amount, note from rpt_interest_opening where company_id = @companyId order by origin_year",
                new { companyId });
            return Results.Ok(new { settings = s, map = map.Select(m => new { side = m.Side, prefix = m.Prefix, category = m.Category }), opening });
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, RptSettingsInput i) =>
        {
            string? err = ValidatePrefixes(i.InterestExpenseAccounts, "TK chi phí lãi vay") ?? ValidatePrefixes(i.InterestExpenseContra, "TK đối ứng lãi vay")
                ?? ValidatePrefixes(i.InterestIncomeAccounts, "TK lãi tiền gửi, lãi cho vay") ?? ValidatePrefixes(i.PurchaseContra, "TK đối ứng mua vào")
                ?? ValidatePrefixes(i.SaleContra, "TK đối ứng bán ra");
            if (err is not null) throw new ErpException(err);
            if (i.CapPercent is <= 0 or > 100) throw new ErpException("Tỷ lệ khống chế lãi vay phải trong (0; 100]%.");
            if (i.CarryYears is < 1 or > 20) throw new ErpException("Số năm chuyển lãi vay không được trừ phải từ 1 đến 20.");
            if (i.Ex2aRevenue <= 0 || i.Ex2aRpt <= 0 || i.Ex2cRevenue <= 0) throw new ErpException("Ngưỡng doanh thu / giá trị giao dịch phải lớn hơn 0.");
            if (new[] { i.MarginDistribution, i.MarginProduction, i.MarginProcessing }.Any(m => m is < 0 or > 100)) throw new ErpException("Tỷ suất theo lĩnh vực phải từ 0 đến 100%.");
            if (i.PurchaseContra is not { Count: > 0 } || i.SaleContra is not { Count: > 0 }) throw new ErpException("Phải khai TK đối ứng mua vào và bán ra (vd 331, 131, 111, 112).");
            var map = i.Map ?? [];
            foreach (var m in map)
            {
                if (m.Side is not ("sale" or "purchase")) throw new ErpException("Chiều ánh xạ phải là bán ra (sale) hoặc mua vào (purchase).");
                if (ValidatePrefixes([m.Prefix], "Ánh xạ TK") is { } e) throw new ErpException(e);
                if (m.Category is not null && !CategoryCodes.Contains(m.Category)) throw new ErpException($"Dòng Mục III '{m.Category}' không hợp lệ.");
            }
            if (map.GroupBy(m => (m.Side, m.Prefix)).FirstOrDefault(x => x.Count() > 1) is { } dup)
                throw new ErpException($"TK {dup.Key.Prefix} ({(dup.Key.Side == "sale" ? "bán ra" : "mua vào")}) khai hai lần.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await RelatedPartyService.SettingsAsync(conn, companyId, tx);
            static string[] Arr(List<string>? l) => (l ?? []).Select(x => x.Trim()).Distinct().ToArray();
            await conn.ExecuteAsync("""
                update rpt_settings set is_credit_or_insurance = @IsCreditOrInsurance, interest_expense_accounts = @ea, interest_expense_contra = @ec,
                    interest_income_accounts = @ia, purchase_contra = @pc, sale_contra = @sc, cap_percent = @CapPercent, carry_years = @CarryYears,
                    ex2a_revenue = @Ex2aRevenue, ex2a_rpt = @Ex2aRpt, ex2c_revenue = @Ex2cRevenue, margin_distribution = @MarginDistribution,
                    margin_production = @MarginProduction, margin_processing = @MarginProcessing, updated_by = @u, updated_at = now()
                where company_id = @companyId
                """, new { companyId, i.IsCreditOrInsurance, ea = Arr(i.InterestExpenseAccounts), ec = Arr(i.InterestExpenseContra), ia = Arr(i.InterestIncomeAccounts),
                    pc = Arr(i.PurchaseContra), sc = Arr(i.SaleContra), i.CapPercent, i.CarryYears, i.Ex2aRevenue, i.Ex2aRpt, i.Ex2cRevenue, i.MarginDistribution,
                    i.MarginProduction, i.MarginProcessing, u = ctx.UserId() }, tx);
            await conn.ExecuteAsync("delete from rpt_account_map where company_id = @companyId", new { companyId }, tx);
            foreach (var m in map)
                await conn.ExecuteAsync("insert into rpt_account_map(company_id, side, prefix, category) values (@companyId, @Side, @prefix, @Category)",
                    new { companyId, m.Side, prefix = m.Prefix.Trim(), m.Category }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rpt-settings", companyId,
                $"Khống chế {i.CapPercent:0.##}%, chuyển {i.CarryYears} năm; TCTD/BH: {i.IsCreditOrInsurance}; {map.Count} dòng ánh xạ TK");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/interest-opening", async (HttpContext ctx, Db db, RptOpeningInput i) =>
        {
            var lines = i.Lines ?? [];
            if (lines.Any(l => l.OriginYear is < 2000 or > 2100)) throw new ErpException("Năm phát sinh không hợp lệ.");
            if (lines.Any(l => l.Amount <= 0 || decimal.Round(l.Amount, 0) != l.Amount)) throw new ErpException("Số lãi vay không được trừ phải lớn hơn 0, không có số lẻ.");
            if (lines.Select(l => l.OriginYear).Distinct().Count() != lines.Count) throw new ErpException("Mỗi năm phát sinh chỉ một dòng.");
            if (lines.Any(l => l.Note?.Trim().Length > 250)) throw new ErpException("Ghi chú tối đa 250 ký tự.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var declared = (await conn.QueryAsync<int>("select year from rpt_declarations where company_id = @companyId and status = 'confirmed'", new { companyId }, tx)).ToList();
            if (lines.FirstOrDefault(l => declared.Contains(l.OriginYear)) is { } clash)
                throw new ErpException($"Năm {clash.OriginYear} đã chốt kê khai trên phần mềm — số không được trừ của năm đó lấy từ kê khai, không khai đầu kỳ.");
            if (declared.Count > 0 && lines.FirstOrDefault(l => l.OriginYear > declared.Min()) is { } late)
                throw new ErpException($"Năm {late.OriginYear} sau năm chốt kê khai đầu tiên ({declared.Min()}) — chỉ khai đầu kỳ các năm trước khi dùng phần mềm.");
            await conn.ExecuteAsync("delete from rpt_interest_opening where company_id = @companyId", new { companyId }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync("insert into rpt_interest_opening(company_id, origin_year, amount, note) values (@companyId, @OriginYear, @Amount, @note)",
                    new { companyId, l.OriginYear, l.Amount, note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rpt-opening", companyId, $"{lines.Count} năm, {lines.Sum(l => l.Amount):0}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------------------------------------------------------- Kê khai năm
        g.MapGet("/declaration", async (HttpContext ctx, Db db, int year) =>
        {
            var b = await RelatedPartyService.BuildAsync(ctx, db, year);
            await using var conn = await db.OpenAsync();
            var settlement = await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_no from cit_settlements s join vouchers v on v.id = s.voucher_id where s.company_id = @companyId and s.year = @year
                """, new { companyId = ctx.CompanyId(), year });
            var dossier = await conn.QueryAsync("""
                select party_id, category, sale_arm, sale_method, purchase_arm, purchase_method, collection, apa
                from rpt_dossier_values where company_id = @companyId and year = @year
                """, new { companyId = ctx.CompanyId(), year });
            return Results.Ok(Shape(b, settlement, dossier));
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/declaration/{year:int}", async (HttpContext ctx, Db db, int year, RptDeclarationInput i) =>
        {
            if (year < FirstYear || year > 2100) throw new ErpException($"Kê khai theo {Decree} áp dụng từ năm {FirstYear}.");
            if (i.Sector is not null && !Sectors.ContainsKey(i.Sector)) throw new ErpException("Lĩnh vực phải là phân phối, sản xuất hoặc gia công.");
            var inputs = i.ProfitInputs ?? [];
            if (inputs.Keys.FirstOrDefault(k => !InputRows.Contains(k)) is { } badRow) throw new ErpException($"Dòng Mục IV '{badRow}' không nhập cột (3)–(5).");
            if (inputs.Values.Any(v => v is null || v.Length != 3)) throw new ErpException("Mỗi dòng Mục IV nhập đủ 3 cột (3), (4), (5).");
            var rates = i.Rates ?? [];
            if (rates.Any(r => string.IsNullOrWhiteSpace(r.Label) || r.Label.Trim().Length > 200)) throw new ErpException("Tên tỷ suất (dòng 17.x) 1–200 ký tự.");
            var dossier = i.Dossier ?? [];
            foreach (var d in dossier)
            {
                if (!CategoryCodes.Contains(d.Category)) throw new ErpException($"Dòng Mục III '{d.Category}' không hợp lệ.");
                if (d.SaleMethod is not null && !Methods.Contains(d.SaleMethod) || d.PurchaseMethod is not null && !Methods.Contains(d.PurchaseMethod))
                    throw new ErpException("Phương pháp xác định giá phải là PP1, PP2-1, PP2-2, PP2-3 hoặc PP3.");
                if (d.SaleArm is not null && d.SaleMethod is null || d.PurchaseArm is not null && d.PurchaseMethod is null)
                    throw new ErpException($"{CategoryName(d.Category)}: nhập giá trị theo hồ sơ thì phải chọn phương pháp xác định giá (cột 6 / 10).");
            }
            if (dossier.GroupBy(d => (d.PartyId, d.Category)).Any(x => x.Count() > 1)) throw new ErpException("Một bên liên kết × dòng Mục III chỉ nhập một lần.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureEditableAsync(conn, tx, companyId, year);
            var partyIds = (await conn.QueryAsync<int>("select id from rpt_parties where company_id = @companyId", new { companyId }, tx)).ToHashSet();
            if (dossier.FirstOrDefault(d => !partyIds.Contains(d.PartyId)) is { } badParty) throw new ErpException($"Không tìm thấy bên liên kết #{badParty.PartyId}.");
            var profitJson = JsonSerializer.Serialize(inputs);
            var ratesJson = JsonSerializer.Serialize(rates.Select(r => new { label = r.Label.Trim(), hs = r.Hs, apa = r.Apa, actual = r.Actual }));
            await conn.ExecuteAsync("""
                insert into rpt_declarations(company_id, year, sector, has_intangible, company_incentive, apa, ex1, ex2a, ex2b, ex2c, include_b4, include_b6, include_b11,
                    profit_inputs, rates, updated_by, updated_at)
                values (@companyId, @year, @Sector, @HasIntangible, @CompanyIncentive, @Apa, @Ex1, @Ex2a, @Ex2b, @Ex2c, @IncludeB4, @IncludeB6, @IncludeB11,
                    @profitJson::jsonb, @ratesJson::jsonb, @u, now())
                on conflict (company_id, year) do update set sector = excluded.sector, has_intangible = excluded.has_intangible,
                    company_incentive = excluded.company_incentive, apa = excluded.apa, ex1 = excluded.ex1, ex2a = excluded.ex2a, ex2b = excluded.ex2b,
                    ex2c = excluded.ex2c, include_b4 = excluded.include_b4, include_b6 = excluded.include_b6, include_b11 = excluded.include_b11,
                    profit_inputs = excluded.profit_inputs, rates = excluded.rates, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, year, i.Sector, i.HasIntangible, i.CompanyIncentive, i.Apa, i.Ex1, i.Ex2a, i.Ex2b, i.Ex2c, i.IncludeB4, i.IncludeB6, i.IncludeB11,
                    profitJson, ratesJson, u = ctx.UserId() }, tx);
            await conn.ExecuteAsync("delete from rpt_dossier_values where company_id = @companyId and year = @year", new { companyId, year }, tx);
            foreach (var d in dossier.Where(d => d.SaleArm is not null || d.PurchaseArm is not null || d.Collection is not null || d.Apa))
                await conn.ExecuteAsync("""
                    insert into rpt_dossier_values(company_id, year, party_id, category, sale_arm, sale_method, purchase_arm, purchase_method, collection, apa)
                    values (@companyId, @year, @PartyId, @Category, @SaleArm, @SaleMethod, @PurchaseArm, @PurchaseMethod, @Collection, @Apa)
                    """, new { companyId, year, d.PartyId, d.Category, d.SaleArm, d.SaleMethod, d.PurchaseArm, d.PurchaseMethod, d.Collection, d.Apa }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rpt-declaration", year,
                $"Năm {year}: miễn trừ {string.Join(",", new[] { i.Ex1 ? "1" : null, i.Ex2a ? "2a" : null, i.Ex2b ? "2b" : null, i.Ex2c ? "2c" : null }.Where(x => x is not null))}; {dossier.Count} dòng hồ sơ");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/transactions", async (HttpContext ctx, Db db, int year, int? partyId, string? category, string? side) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await RelatedPartyService.SettingsAsync(conn, companyId);
            var map = await RelatedPartyService.MapAsync(conn, companyId);
            var names = (await RelatedPartyService.PartiesAsync(conn, companyId)).ToDictionary(p => p.Id, p => p.Name);
            var rows = (await RelatedPartyService.TransactionsAsync(conn, companyId, year, s, map, null, partyId))
                .Where(t => category is null || (category == "none" ? t.Category is null : t.Category == category))
                .Where(t => side is null || t.Side == side);
            return Results.Ok(rows.Select(t => new
            {
                line_id = t.LineId, voucher_id = t.VoucherId, voucher_type = t.VoucherType, voucher_no = t.VoucherNo, date = t.Date, account = t.Account, contra = t.Contra,
                party_id = t.PartyId, party_name = names.GetValueOrDefault(t.PartyId), side = t.Side, category = t.Category,
                category_name = t.Category is null ? "Không tính" : CategoryName(t.Category), map_category = t.MapCategory, overridden = t.Overridden,
                reason = t.Reason, amount = t.Amount, description = t.Description,
            }));
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/overrides/{lineId:long}", async (HttpContext ctx, Db db, long lineId, RptOverrideInput i) =>
        {
            if (!i.Exclude && (i.Category is null || !CategoryCodes.Contains(i.Category))) throw new ErpException("Chọn dòng Mục III hoặc đánh dấu không tính.");
            var reason = (i.Reason ?? "").Trim();
            if (reason.Length < MinReason || reason.Length > 500) throw new ErpException($"Lý do chỉnh phân loại {MinReason}–500 ký tự.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var year = await LineYearAsync(conn, tx, companyId, lineId);
            await EnsureEditableAsync(conn, tx, companyId, year);
            var category = i.Exclude ? null : i.Category;
            await conn.ExecuteAsync("""
                insert into rpt_line_overrides(company_id, line_id, category, reason, created_by) values (@companyId, @lineId, @category, @reason, @u)
                on conflict (company_id, line_id) do update set category = excluded.category, reason = excluded.reason, created_by = excluded.created_by, created_at = now()
                """, new { companyId, lineId, category, reason, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rpt-override", lineId,
                $"{(category is null ? "Không tính" : CategoryName(category))} — {reason}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/overrides/{lineId:long}", async (HttpContext ctx, Db db, long lineId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var year = await LineYearAsync(conn, tx, companyId, lineId);
            await EnsureEditableAsync(conn, tx, companyId, year);
            var n = await conn.ExecuteAsync("delete from rpt_line_overrides where company_id = @companyId and line_id = @lineId", new { companyId, lineId }, tx);
            if (n == 0) throw new ErpException("Dòng này chưa chỉnh phân loại.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "rpt-override", lineId, "Bỏ chỉnh tay — theo ánh xạ TK");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Chốt: ghi điều chỉnh 03/TNDN (quý 4) + số lãi vay không được trừ / đã trừ thêm của năm.
        g.MapPost("/declaration/{year:int}/confirm", async (HttpContext ctx, Db db, int year) =>
        {
            var companyId = ctx.CompanyId();
            var b = await RelatedPartyService.BuildAsync(ctx, db, year);
            if (!b.Exists) throw new ErpException("Lưu kê khai năm trước khi chốt.");
            if (b.Declaration.Status == "confirmed") throw new ErpException($"Kê khai năm {year} đã chốt.", 409);
            foreach (var e in b.Exemptions)
            {
                var ticked = e.Key switch { "ex1" => b.Declaration.Ex1, "ex2a" => b.Declaration.Ex2a, "ex2b" => b.Declaration.Ex2b, _ => b.Declaration.Ex2c };
                if (ticked && !e.Met)
                    throw new ErpException($"Chưa đủ điều kiện miễn trừ {RelatedPartyService.ExemptLabel(e.Key)}: {e.Reason} — bỏ đánh dấu hoặc sửa số liệu.", 409);
            }
            if (b.Declaration.Ex1 && (b.Declaration.Ex2a || b.Declaration.Ex2c))
                throw new ErpException("Đã miễn kê khai Mục III, IV (khoản 1 Điều 20) thì không đánh dấu thêm điểm a / c khoản 2.");
            var disallowed = b.Declaration.IncludeB4 ? b.Cap.Disallowed : 0;
            var used = b.Declaration.IncludeB11 ? b.Cap.Used : [];
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await GuardSequenceAsync(conn, tx, companyId, year, confirming: true);
            var desc = $"{Decree}";
            async Task Adj(string kind, string key, decimal amount, string text)
            {
                if (amount <= 0) return;
                await conn.ExecuteAsync("""
                    insert into cit_adjustments(company_id, year, quarter, kind, description, amount, source, created_by)
                    values (@companyId, @year, 4, @kind, @text, @amount, @source, @u)
                    """, new { companyId, year, kind, text, amount = decimal.Round(amount, 0, MidpointRounding.AwayFromZero), source = $"rpt:{year}:{key}", u = ctx.UserId() }, tx);
            }
            await Adj("nondeductible", "interest", disallowed, $"Chi phí lãi vay vượt mức khống chế (khoản 3 Điều 16 {desc}) — chuyển kỳ sau");
            await Adj("rpt_adjust", "arm", b.B6, $"Điều chỉnh tăng lợi nhuận do xác định giá giao dịch liên kết theo giá giao dịch độc lập ({desc})");
            await Adj("less_other", "carry", used.Sum(u => u.Amount), $"Chi phí lãi vay không được trừ các năm trước được trừ thêm năm {year} (điểm b khoản 3 Điều 16 {desc})");
            foreach (var u in used)
                await conn.ExecuteAsync("insert into rpt_interest_usage(company_id, year, origin_year, amount) values (@companyId, @year, @Origin, @Amount)",
                    new { companyId, year, u.Origin, Amount = decimal.Round(u.Amount, 0, MidpointRounding.AwayFromZero) }, tx);
            await conn.ExecuteAsync("""
                update rpt_declarations set status = 'confirmed', confirmed_by = @u, confirmed_at = now(), snapshot = @snap::jsonb, disallowed = @disallowed
                where company_id = @companyId and year = @year
                """, new { companyId, year, u = ctx.UserId(), snap = RelatedPartyService.SnapshotJson(b), disallowed = decimal.Round(disallowed, 0, MidpointRounding.AwayFromZero) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "confirm", "rpt-declaration", year,
                $"B4 {disallowed:0}; B6 {b.B6:0}; B11 {used.Sum(u => u.Amount):0}; GDLK {b.BookSale + b.BookPurchase:0}");
            await tx.CommitAsync();
            return Results.Ok(new { b4 = disallowed, b6 = b.B6, b11 = used.Sum(u => u.Amount) });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/declaration/{year:int}/unconfirm", async (HttpContext ctx, Db db, int year, RptReasonInput i) =>
        {
            var reason = (i.Reason ?? "").Trim();
            if (reason.Length < MinReason || reason.Length > 500) throw new ErpException($"Lý do bỏ chốt {MinReason}–500 ký tự.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var status = await conn.ExecuteScalarAsync<string?>("select status from rpt_declarations where company_id = @companyId and year = @year for update",
                new { companyId, year }, tx);
            if (status != "confirmed") throw new ErpException($"Kê khai năm {year} chưa chốt.", 409);
            await GuardSequenceAsync(conn, tx, companyId, year, confirming: false);
            await conn.ExecuteAsync("delete from cit_adjustments where company_id = @companyId and source like @src", new { companyId, src = $"rpt:{year}:%" }, tx);
            await conn.ExecuteAsync("delete from rpt_interest_usage where company_id = @companyId and year = @year", new { companyId, year }, tx);
            await conn.ExecuteAsync("""
                update rpt_declarations set status = 'draft', confirmed_by = null, confirmed_at = null, snapshot = null, disallowed = 0
                where company_id = @companyId and year = @year
                """, new { companyId, year }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "unconfirm", "rpt-declaration", year, reason);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/declaration/{year:int}/export", async (HttpContext ctx, Db db, int year, string? format) =>
        {
            var kind = (format ?? "xlsx").ToLowerInvariant();
            if (kind is not ("xlsx" or "pdf")) throw new ErpException("Định dạng phải là xlsx hoặc pdf.");
            var b = await RelatedPartyService.BuildAsync(ctx, db, year);
            var d = await RelatedPartyPrint.DataAsync(ctx, db, b);
            var name = $"Phu luc I GDLK {year}";
            return kind == "pdf"
                ? Results.File(RelatedPartyPrint.Pdf(d), Pdf.ContentType, name + ".pdf")
                : Results.File(RelatedPartyPrint.Excel(d), Excel.ContentType, name + ".xlsx");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Form);
    }

    private sealed record PartyValues(string Code, string Name, string Country, string? TaxCode, string? Reason, string[] Forms, string? Note, List<int> Partners);

    private static async Task<PartyValues> ValidatePartyAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int? id, RptPartyInput i)
    {
        var code = (i.Code ?? "").Trim();
        var name = (i.Name ?? "").Trim();
        if (code.Length is < 1 or > 30) throw new ErpException("Mã bên liên kết 1–30 ký tự.");
        if (name.Length is < 1 or > 250) throw new ErpException("Tên bên liên kết 1–250 ký tự.");
        var country = string.IsNullOrWhiteSpace(i.Country) ? "Việt Nam" : i.Country.Trim();
        if (country.Length > 100) throw new ErpException("Quốc gia tối đa 100 ký tự.");
        var forms = (i.Forms ?? []).Select(f => f.Trim().ToLowerInvariant()).Distinct().ToArray();
        if (forms.Length == 0) throw new ErpException("Chọn ít nhất một hình thức quan hệ liên kết (A–M, khoản 2 Điều 5).");
        if (forms.FirstOrDefault(f => !FormLetters.Contains(f)) is { } bad) throw new ErpException($"Hình thức quan hệ liên kết '{bad}' không hợp lệ.");
        forms = Forms.Select(f => f.Letter).Where(forms.Contains).ToArray();
        var tax = string.IsNullOrWhiteSpace(i.TaxCode) ? null : i.TaxCode.Trim();
        var reason = string.IsNullOrWhiteSpace(i.NoTaxCodeReason) ? null : i.NoTaxCodeReason.Trim();
        if (tax is null && reason is null) throw new ErpException("Nhập mã số thuế / mã định danh của bên liên kết, nếu không có thì ghi rõ lý do.");
        if (tax?.Length > 50 || reason?.Length > 250) throw new ErpException("Mã số thuế tối đa 50, lý do tối đa 250 ký tự.");
        if (i.ValidFrom is { } f0 && i.ValidTo is { } t0 && t0 < f0) throw new ErpException("Ngày hết hiệu lực phải sau ngày bắt đầu.");
        if (i.CitRate is < 0 or > 100) throw new ErpException("Thuế suất TNDN của bên liên kết phải từ 0 đến 100%.");
        if (i.Note?.Length > 500) throw new ErpException("Ghi chú tối đa 500 ký tự.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from rpt_parties where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Mã bên liên kết {code} đã có.", 409);
        var partners = (i.PartnerIds ?? []).Distinct().ToList();
        if (partners.Count > 0)
        {
            var found = (await conn.QueryAsync<int>("select id from partners where company_id = @companyId and id = any(@partners)", new { companyId, partners }, tx)).ToHashSet();
            if (partners.FirstOrDefault(p => !found.Contains(p)) is var miss && miss != 0) throw new ErpException($"Không tìm thấy đối tượng #{miss}.");
            var taken = await conn.QueryFirstOrDefaultAsync<(string PartnerCode, string PartyName)?>("""
                select p.code, r.name from rpt_party_partners pp join partners p on p.id = pp.partner_id join rpt_parties r on r.id = pp.party_id
                where pp.company_id = @companyId and pp.partner_id = any(@partners) and pp.party_id <> coalesce(@id, 0)
                """, new { companyId, partners, id }, tx);
            if (taken is { } t) throw new ErpException($"Đối tượng {t.PartnerCode} đã gắn với bên liên kết {t.PartyName} — một đối tượng chỉ thuộc một bên liên kết.", 409);
        }
        return new PartyValues(code, name, country, tax, tax is null ? reason : null, forms, string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim(), partners);
    }

    private static async Task LinkPartnersAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int partyId, List<int> partners)
    {
        foreach (var p in partners)
            await conn.ExecuteAsync("insert into rpt_party_partners(company_id, party_id, partner_id) values (@companyId, @partyId, @p)", new { companyId, partyId, p }, tx);
    }

    private static string Describe(PartyValues v, RptPartyInput i) =>
        $"{v.Code} {v.Name} ({v.Country}); hình thức {string.Join(",", v.Forms).ToUpperInvariant()}; {v.Partners.Count} đối tượng"
        + (i.CitRate is { } r ? $"; thuế suất {r:0.##}%" : "") + (i.HasIncentive ? "; có ưu đãi" : "") + (i.IsActive ? "" : "; ngừng dùng");

    private static async Task<int> LineYearAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, long lineId) =>
        await conn.ExecuteScalarAsync<int?>("""
            select extract(year from v.posting_date)::int from voucher_lines l join vouchers v on v.id = l.voucher_id
            where l.id = @lineId and v.company_id = @companyId
            """, new { lineId, companyId }, tx) ?? throw new ErpException("Không tìm thấy dòng chứng từ.", 404);

    private static async Task EnsureEditableAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int year)
    {
        if (await conn.ExecuteScalarAsync<string?>("select status from rpt_declarations where company_id = @companyId and year = @year", new { companyId, year }, tx) == "confirmed")
            throw new ErpException($"Kê khai giao dịch liên kết năm {year} đã chốt — bỏ chốt trước khi sửa.", 409);
    }

    /// <summary>
    /// Chốt / bỏ chốt theo thứ tự năm (số lãi vay chuyển kỳ phụ thuộc năm trước): không có năm sau đã chốt; chốt thì năm trước (nếu đã lập kê khai) phải chốt;
    /// chưa lập bút toán chênh lệch quyết toán TNDN của năm (số đã tính theo điều chỉnh cũ).
    /// </summary>
    private static async Task GuardSequenceAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int year, bool confirming)
    {
        if (await conn.ExecuteScalarAsync<int?>("select min(year) from rpt_declarations where company_id = @companyId and year > @year and status = 'confirmed'",
                new { companyId, year }, tx) is { } later)
            throw new ErpException($"Năm {later} đã chốt kê khai — bỏ chốt năm {later} trước (số lãi vay chuyển kỳ phụ thuộc năm {year}).", 409);
        if (confirming && await conn.ExecuteScalarAsync<string?>("select status from rpt_declarations where company_id = @companyId and year = @prev",
                new { companyId, prev = year - 1 }, tx) == "draft")
            throw new ErpException($"Kê khai năm {year - 1} chưa chốt — chốt năm {year - 1} trước.", 409);
        if (await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_no from cit_settlements s join vouchers v on v.id = s.voucher_id where s.company_id = @companyId and s.year = @year
                """, new { companyId, year }, tx) is { } no)
            throw new ErpException($"Đã lập bút toán chênh lệch quyết toán thuế TNDN năm {year} ({no}) theo số cũ — xoá phiếu đó trước khi {(confirming ? "chốt" : "bỏ chốt")}.", 409);
    }

    private static object Shape(RptBuild b, string? settlement, IEnumerable<dynamic> dossier) => new
    {
        year = b.Year, decree = Decree, exists = b.Exists, settlement_voucher = settlement,
        declaration = new
        {
            b.Declaration.Sector, b.Declaration.HasIntangible, b.Declaration.CompanyIncentive, b.Declaration.Apa, b.Declaration.Ex1, b.Declaration.Ex2a,
            b.Declaration.Ex2b, b.Declaration.Ex2c, b.Declaration.IncludeB4, b.Declaration.IncludeB6, b.Declaration.IncludeB11, b.Declaration.Status,
            b.Declaration.ConfirmedAt, b.Declaration.ConfirmedByName,
            profit_inputs = RelatedPartyService.ParseInputs(b.Declaration.ProfitInputs), rates = RelatedPartyService.ParseRates(b.Declaration.Rates)
                .Select(r => new { label = r.Label, hs = r.Hs, apa = r.Apa, actual = r.Actual }),
        },
        parties = b.Parties.Where(p => b.PartiesWithTx.Contains(p.Id) || (p.IsActive && RelatedPartyService.Overlaps(p, b.Year))).Select(p => new
        {
            p.Id, p.Code, p.Name, p.Country, p.TaxCode, p.NoTaxCodeReason, p.Forms, p.CitRate, p.HasIncentive, has_tx = b.PartiesWithTx.Contains(p.Id),
        }),
        cells = b.Cells.Select(c => new
        {
            party_id = c.PartyId, party_name = c.PartyName, category = c.Category, category_name = CategoryName(c.Category), sale = c.Sale, sale_arm = c.SaleArm,
            sale_diff = c.SaleDiff, sale_method = c.SaleMethod, purchase = c.Purchase, purchase_arm = c.PurchaseArm, purchase_diff = c.PurchaseDiff,
            purchase_method = c.PurchaseMethod, profit = c.Profit, collection = c.Collection, apa = c.Apa,
        }),
        dossier,
        totals = new { book_sale = b.BookSale, book_purchase = b.BookPurchase, rpt_total = b.BookSale + b.BookPurchase, total_revenue = b.TotalRevenue, total_cost = b.TotalCost },
        interest = new
        {
            applies = b.CapApplies, note = b.CapNote, interest = b.Interest.Interest, interest_exempt = b.Interest.InterestExempt, interest_income = b.Interest.InterestIncome,
            depreciation = b.Interest.Depreciation, ebitda = b.Cap.Ebitda, net_subject = b.Cap.NetSubject, cap = b.Cap.Cap, cap_percent = b.Settings.CapPercent,
            disallowed = b.Cap.Disallowed, deductible = b.Cap.Deductible, room = b.Cap.Room, carry_in = b.Cap.CarryIn,
            carry = b.CarryIn.Select(c => new
            {
                origin = c.Origin, amount = c.Amount, used_before = c.UsedBefore, remaining = c.Remaining, last_year = c.LastYear,
                used_now = b.Cap.Used.Where(u => u.Origin == c.Origin).Sum(u => u.Amount),
            }),
            used_total = b.Cap.UsedTotal, ratio14 = b.Cap.Ratio14, ratio16 = b.Cap.Ratio16,
        },
        exemptions = b.Exemptions.Select(e => new { key = e.Key, met = e.Met, reason = e.Reason, label = RelatedPartyService.ExemptLabel(e.Key) }),
        margin = b.Margin, company_rate = b.CompanyRate,
        profit = b.Profit.Select(r => new { code = r.Code, name = r.Name, c3 = r.C3, c4 = r.C4, c5 = r.C5, c6 = r.C6, bold = r.Bold, is_rate = r.IsRate }),
        cit = new { b4 = b.B4, b6 = b.B6, b11 = b.B11, arm_adjust = b.ArmAdjust, disallowed = b.Cap.Disallowed, carry_used = b.Cap.UsedTotal },
        warnings = b.Warnings, drift = b.Drift,
    };
}
