using System.Data;
using ClosedXML.Excel;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một cột của tệp nhập: khoá, tiêu đề cột trong tệp mẫu, tên khác được nhận, ghi chú cho người điền.</summary>
public sealed record ImportColumn(string Key, string Title, bool Required = false, string? Hint = null, string[]? Aliases = null);

public sealed record ImportRowResult(int Row, string Key, string Action, string? Message);

/// <summary>
/// Nhập dữ liệu ban đầu từ Excel: danh mục (đối tượng, kho, nhóm hàng, mặt hàng, tài khoản ngân hàng — ghép theo mã, cột không có trong
/// tệp giữ nguyên giá trị cũ), số dư đầu kỳ tài khoản, tồn kho đầu kỳ. Xem trước (apply=false) chạy đủ kiểm tra rồi huỷ giao dịch;
/// nhập thật (apply=true) chỉ ghi khi KHÔNG có dòng lỗi (tất cả hoặc không gì cả).
/// </summary>
public static class ImportEndpoints
{
    public const int MaxRows = 5000;

    private sealed record Kind(string Code, string Title, string Description, ImportColumn[] Columns, string KeyTitle, bool CanReplace = false);

    private static readonly Kind[] Kinds =
    [
        new("partners", "Khách hàng, nhà cung cấp, nhân viên", "Ghép theo mã đối tượng; vai trò ghi x ở cột Khách hàng / Nhà cung cấp / Nhân viên.",
        [
            new("code", "Mã đối tượng", true), new("name", "Tên đối tượng", true), new("tax_code", "Mã số thuế"),
            new("id_card_no", "Số CCCD / CMND", Hint: "người bán là cá nhân (bảng kê mua vào không có hoá đơn)"), new("address", "Địa chỉ"),
            new("phone", "Điện thoại"), new("email", "Email"), new("contact_person", "Người liên hệ"),
            new("is_customer", "Khách hàng", Hint: "x = là khách hàng"), new("is_supplier", "Nhà cung cấp", Hint: "x = là nhà cung cấp"),
            new("is_employee", "Nhân viên", Hint: "x = là nhân viên (tạm ứng, thanh toán)"),
            new("bank_account_no", "Số tài khoản"), new("bank_name", "Ngân hàng"),
            new("payment_terms_days", "Hạn thanh toán (ngày)"), new("credit_limit", "Hạn mức nợ"), new("note", "Ghi chú"),
            new("is_active", "Đang dùng", Hint: "để trống = đang dùng; ghi 0 / không để ngưng"),
        ], "Mã đối tượng"),
        new("warehouses", "Kho", "Ghép theo mã kho.",
        [
            new("code", "Mã kho", true), new("name", "Tên kho", true), new("address", "Địa chỉ"), new("keeper", "Thủ kho"),
            new("require_bin", "Bắt buộc ghi vị trí", Hint: "x = phiếu nhập / xuất / chuyển của kho phải ghi vị trí (ngăn / kệ); trống = giữ nguyên"),
            new("is_active", "Đang dùng"),
        ], "Mã kho"),
        new("warehouse-bins", "Vị trí trong kho (ngăn / kệ)", "Ghép theo mã kho + mã vị trí (mã viết hoa). Kho phải có sẵn.",
        [
            new("warehouse_code", "Mã kho", true), new("code", "Mã vị trí", true, "vd K1-T2-O3"), new("name", "Tên / mô tả"), new("note", "Ghi chú"),
            new("capacity", "Sức chứa", Hint: "tổng số lượng tối đa (mọi mặt hàng, đơn vị cơ bản); trống = không giới hạn"),
            new("capacity_block", "Chặn khi vượt sức chứa", Hint: "x = không cho chứng từ làm vị trí vượt sức chứa; trống = chỉ cảnh báo"),
            new("is_active", "Đang dùng", Hint: "để trống = đang dùng; ghi 0 / không để ngưng"),
        ], "Mã kho / vị trí"),
        new("bin-placements", "Xếp hàng vào vị trí",
            "Đưa hàng đang \"chưa xếp vị trí\" (tồn đầu kỳ, hàng nhập không ghi vị trí) lên ngăn / kệ: mỗi kho × ngày lập một phiếu điều chuyển vị trí. " +
            "Hàng chưa xếp vị trí của kho tại ngày phải đủ. Mỗi lần nhập lập phiếu mới (không ghép dòng cũ).",
        [
            new("warehouse_code", "Mã kho", true), new("bin_code", "Mã vị trí", true), new("item_code", "Mã hàng", true), new("quantity", "Số lượng", true),
            new("date", "Ngày", Hint: "trống = ngày bắt đầu dùng phần mềm (xếp tồn đầu kỳ)"), new("note", "Ghi chú"),
        ], "Kho / vị trí / mã hàng"),
        new("item-groups", "Nhóm hàng", "Ghép theo mã nhóm.",
        [new("code", "Mã nhóm", true), new("name", "Tên nhóm", true), new("is_active", "Đang dùng")], "Mã nhóm"),
        new("items", "Mặt hàng, vật tư, dịch vụ", "Ghép theo mã hàng. Mã nhóm chưa có sẽ tự tạo nhóm.",
        [
            new("code", "Mã hàng", true), new("name", "Tên hàng", true), new("unit", "Đơn vị tính", true),
            new("item_type", "Loại", true, "hàng hoá / nguyên vật liệu / thành phẩm / công cụ dụng cụ / dịch vụ"),
            new("group_code", "Mã nhóm hàng"), new("inventory_account", "TK kho", Hint: "trống = theo loại (1561, 152, 155, 153)"),
            new("revenue_account", "TK doanh thu"), new("cogs_account", "TK giá vốn"), new("expense_account", "TK chi phí"),
            new("vat_rate", "Thuế suất GTGT", Hint: "0, 5, 8, 10; trống = không chịu thuế"),
            new("excise_rate", "Thuế suất TTĐB", Hint: "% thuế tiêu thụ đặc biệt khi bán (rượu, bia, thuốc lá, ô tô…); trống = không chịu"),
            new("sale_price", "Giá bán"), new("purchase_price", "Giá mua"), new("min_stock", "Tồn tối thiểu"), new("max_stock", "Tồn tối đa"),
            new("cost_method", "Tính giá xuất", Hint: "bình quân (mặc định) / nhập trước xuất trước / đích danh"),
            new("track_expiry", "Theo dõi hạn dùng", Hint: "x = theo dõi hạn dùng theo lô (cần tính giá xuất đích danh); trống = giữ nguyên"),
            new("barcode", "Mã vạch"), new("note", "Ghi chú"), new("is_active", "Đang dùng"),
            new("track_lot", "Theo dõi lô", Hint: "x = mỗi lần nhập là một lô có số lô, mọi lần xuất phải chọn lô (truy xuất, thu hồi); "
                                                + "không đổi giá xuất kho; chỉ đổi được khi mặt hàng chưa phát sinh kho; trống = giữ nguyên"),
        ], "Mã hàng"),
        new("bank-accounts", "Tài khoản ngân hàng", "Ghép theo mã. TK kế toán là TK 112x chi tiết.",
        [
            new("code", "Mã", true), new("account_no", "Số tài khoản", true), new("bank_name", "Ngân hàng", true), new("branch", "Chi nhánh"),
            new("gl_account", "TK kế toán", true, "1121, 1122…"), new("currency", "Loại tiền", Hint: "trống = VND"), new("is_active", "Đang dùng"),
        ], "Mã"),
        new("opening-balances", "Số dư đầu kỳ tài khoản",
            "Số dư tại ngày bắt đầu dùng phần mềm. TK theo dõi đối tượng (131, 331, 141…) nhập từng dòng theo mã đối tượng. Chi tiết theo vụ việc, mã thống kê, khoản mục phí không bắt buộc. "
            + "Ghép theo TK + đối tượng + vụ việc + mã thống kê + khoản mục phí.",
        [
            new("account", "Tài khoản", true, "TK chi tiết, vd 1111, 1121, 131, 3331"), new("partner_code", "Mã đối tượng", Hint: "bắt buộc với TK theo dõi đối tượng"),
            new("debit", "Dư Nợ"), new("credit", "Dư Có"), new("currency", "Loại tiền", Hint: "trống = VND"),
            new("debit_fc", "Dư Nợ nguyên tệ"), new("credit_fc", "Dư Có nguyên tệ"),
            new("job_code", "Mã vụ việc"), new("stat_code", "Mã thống kê"), new("expense_item_code", "Mã khoản mục phí"),
        ], "Tài khoản / đối tượng", true),
        new("item-openings", "Tồn kho đầu kỳ",
            "Số lượng và giá trị tồn tại ngày bắt đầu dùng phần mềm, theo mặt hàng × kho (× lô nếu theo dõi lô). Ghép theo mã hàng + mã kho + số lô.",
        [
            new("item_code", "Mã hàng", true), new("warehouse_code", "Mã kho", true), new("quantity", "Số lượng", true),
            new("value", "Giá trị", Hint: "trống thì = số lượng × đơn giá"), new("unit_cost", "Đơn giá"),
            new("lot_no", "Số lô", Hint: "trống = một dòng gộp cho mặt hàng × kho; mặt hàng theo dõi lô: bắt buộc"),
            new("lot_date", "Ngày nhập lô", Hint: "nhập trước xuất trước lấy lô cũ trước; trống = ngày bắt đầu"),
            new("expiry_date", "Hạn dùng", Hint: "mặt hàng theo dõi hạn dùng: bắt buộc (hạn dùng của lô)"),
            new("serials", "Danh sách serial", Hint: "mặt hàng theo dõi serial: các số serial đang tồn của dòng, cách nhau bởi dấu phẩy / chấm phẩy / xuống dòng "
                                                    + "(không nhiều hơn số lượng); trống = giữ serial đã khai"),
        ], "Mã hàng / kho / lô", true),
        new("item-stock-levels", "Tồn tối thiểu theo kho", "Tồn tối thiểu, tối đa của mặt hàng ở từng kho. Ghép theo mã hàng + mã kho; ghi cả hai số bằng 0 là bỏ khai.",
        [
            new("item_code", "Mã hàng", true), new("warehouse_code", "Mã kho", true), new("min_stock", "Tồn tối thiểu", true), new("max_stock", "Tồn tối đa", Hint: "bù lên mức này; trống hoặc 0 = bù lên tồn tối thiểu"),
        ], "Mã hàng / kho", true),
        new("opening-invoices", "Công nợ đầu kỳ theo hoá đơn",
            "Hoá đơn còn nợ tại ngày bắt đầu dùng phần mềm (chi tiết số dư đầu kỳ TK 131, 331…) để theo dõi tuổi nợ, quá hạn. " +
            "Ghép theo TK + mã đối tượng + số hoá đơn. Không ghi sổ — số dư đầu kỳ vẫn nhập ở loại \"Số dư đầu kỳ tài khoản\".",
        [
            new("account", "Tài khoản", true, "131, 331, 141…"), new("partner_code", "Mã đối tượng", true), new("invoice_no", "Số hoá đơn", true),
            new("invoice_date", "Ngày hoá đơn", true, "trước hoặc bằng ngày bắt đầu dùng phần mềm"),
            new("due_date", "Hạn thanh toán", Hint: "trống = ngày hoá đơn + số ngày được nợ của đối tượng"),
            new("amount", "Số còn nợ", true, "số chưa thu / chưa trả tại ngày bắt đầu; 0 = bỏ hoá đơn đã nhập"), new("note", "Ghi chú"),
        ], "TK / đối tượng / hoá đơn", true),
        new("risky-taxpayers", "Danh sách NCC có rủi ro về thuế",
            "Doanh nghiệp rủi ro cao về thuế, bỏ địa chỉ kinh doanh, ngừng hoạt động, ngừng sử dụng hoá đơn… theo thông báo của cơ quan thuế. Ghép theo MST; " +
            "\"Thay toàn bộ\" xoá danh sách cũ trước khi nhập. Dùng để cảnh báo khi lập chứng từ mua và báo cáo hoá đơn mua vào của các NCC này.",
        [
            new("tax_code", "Mã số thuế", true, "10 số, 10 số-3 số hoặc 12 số; MST 10 số khớp cả đơn vị phụ thuộc", Aliases: ["MST"]),
            new("name", "Tên doanh nghiệp", Aliases: ["Tên người nộp thuế", "Tên NNT"]),
            new("risk_kind", "Loại rủi ro", Hint: "rủi ro cao / bỏ địa chỉ kinh doanh / ngừng hoạt động / ngừng sử dụng hoá đơn / khác; trống = rủi ro cao"),
            new("effective_date", "Ngày thông báo", Hint: "hoá đơn từ ngày này trở đi được đánh dấu; trống = mọi hoá đơn"),
            new("source", "Nguồn / số văn bản", Aliases: ["Số văn bản", "Nguồn"]), new("note", "Ghi chú"),
        ], "Mã số thuế", true),
        new("assets", "TSCĐ, CCDC đầu kỳ",
            "Tài sản cố định, công cụ dụng cụ / chi phí trả trước đang theo dõi (khai báo đầu kỳ, hoặc thêm nhiều tài sản một lúc). Ghép theo loại + mã. " +
            "Tài sản đã phát sinh nghiệp vụ (ghi tăng, khấu hao / phân bổ, đánh giá lại, điều chuyển…) không cập nhật được — sửa ở danh mục. " +
            "Không ghi sổ: nguyên giá, hao mòn đầu kỳ vẫn nhập ở \"Số dư đầu kỳ tài khoản\" (211, 214, 242); màn đối chiếu so hai bên.",
        [
            new("kind", "Loại", true, "TSCĐ hoặc CCDC (gồm chi phí trả trước)"), new("code", "Mã tài sản", true), new("name", "Tên tài sản", true),
            new("category", "Nhóm"), new("department", "Bộ phận sử dụng"),
            new("original_cost", "Nguyên giá", true, "CCDC: giá trị cần phân bổ"),
            new("start_date", "Ngày bắt đầu tính", true, "ngày bắt đầu khấu hao / phân bổ (có thể trước ngày bắt đầu dùng phần mềm)"),
            new("months", "Số tháng", true, "tổng thời gian khấu hao / số kỳ phân bổ, tính từ ngày bắt đầu"),
            new("accumulated_opening", "Hao mòn luỹ kế đầu kỳ", Hint: "đã khấu hao / phân bổ trước ngày bắt đầu dùng phần mềm; trống = 0",
                Aliases: ["Đã phân bổ đầu kỳ"]),
            new("asset_account", "TK nguyên giá", Hint: "trống: TSCĐ 2112, CCDC 242"), new("dep_account", "TK hao mòn", Hint: "TSCĐ; trống = 2141"),
            new("expense_account", "TK chi phí", Hint: "trống: TSCĐ 6424, CCDC 6423"),
            new("quantity", "Số lượng", Hint: "CCDC; trống = 1"), new("unit", "Đơn vị tính"),
            new("prorate_by_day", "Tính theo ngày", Hint: "x = tính theo số ngày sử dụng tháng đầu / tháng ghi giảm; trống: TSCĐ có, CCDC không"),
            new("note", "Ghi chú"),
        ], "Loại / mã tài sản"),
    ];

    /// <summary>Mã loại → tên (lịch sử nhập).</summary>
    public static readonly IReadOnlyDictionary<string, string> KindTitles = Kinds.ToDictionary(k => k.Code, k => k.Title);

    private static Kind KindOf(string code) => Kinds.FirstOrDefault(k => k.Code == code) ?? throw new ErpException($"Không có loại dữ liệu \"{code}\".", 404);

    private static Dictionary<string, string[]> Headers(Kind k)
        => k.Columns.ToDictionary(c => c.Key, c => (string[])[c.Title, c.Key, .. c.Aliases ?? []]);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/import").RequireAuthorization().CompanyScope();

        g.MapGet("/kinds", () => Results.Ok(Kinds.Select(k => new
        {
            code = k.Code, title = k.Title, description = k.Description, can_replace = k.CanReplace,
            columns = k.Columns.Select(c => new { title = c.Title, required = c.Required, hint = c.Hint }),
        }))).RequirePerm(Perm.CatView);

        g.MapGet("/{kind}/template", (string kind) =>
        {
            var k = KindOf(kind);
            return Results.File(Template(k), Excel.ContentType, $"Mau_nhap_{k.Code}.xlsx");
        }).RequirePerm(Perm.CatView);

        g.MapPost("/{kind}", async (HttpContext ctx, Db db, string kind, IFormFile file, bool? apply, bool? replace) =>
        {
            var k = KindOf(kind);
            // Xếp hàng vào vị trí lập phiếu điều chuyển vị trí — cần quyền sửa chứng từ như lập trên màn hình.
            if (k.Code == "bin-placements" && !ctx.User.HasPerm(Perm.VoucherEdit))
                throw new ErpException("Xếp hàng vào vị trí lập phiếu điều chuyển vị trí — cần thêm quyền sửa chứng từ.", 403);
            if (file.Length > 10 * 1024 * 1024) throw new ErpException("Tệp tối đa 10 MB.");
            await using var s = file.OpenReadStream();
            var (rows, columns) = Excel.ReadCells(s, Headers(k), MaxRows);
            var missing = k.Columns.Where(c => c.Required && !columns.Contains(c.Key)).Select(c => c.Title).ToList();
            if (missing.Count > 0) throw new ErpException($"Tệp thiếu cột: {string.Join(", ", missing)} — tải tệp mẫu để xem đúng tên cột.");
            if (rows.Count == 0) throw new ErpException("Tệp không có dòng dữ liệu nào.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('import:' || @companyId))", new { companyId }, tx);
            var doReplace = k.CanReplace && replace == true;
            var result = k.Code switch
            {
                "opening-balances" => await OpeningBalances(conn, tx, companyId, rows, doReplace),
                "item-openings" => await ItemOpenings(conn, tx, companyId, rows, doReplace),
                "item-stock-levels" => await StockLevels(conn, tx, companyId, rows, doReplace),
                "opening-invoices" => await OpeningInvoices(conn, tx, companyId, rows, doReplace),
                "assets" => await Assets(conn, tx, companyId, rows, columns),
                "risky-taxpayers" => await RiskyTaxpayers(conn, tx, companyId, rows, doReplace),
                "warehouse-bins" => await WarehouseBins(conn, tx, companyId, rows, columns),
                "bin-placements" => await BinPlacements(conn, tx, companyId, ctx.UserId(), rows),
                _ => await Catalog(conn, tx, companyId, k, rows, columns),
            };
            var errors = result.Count(r => r.Action == "error");
            var applied = apply == true && errors == 0;
            if (applied)
            {
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "import", k.Code, null,
                    $"{file.FileName}: {result.Count(r => r.Action == "create")} mới, {result.Count(r => r.Action == "update")} cập nhật{(doReplace ? ", thay toàn bộ" : "")}");
                await tx.CommitAsync();
            }
            else await tx.RollbackAsync();
            return Results.Ok(new
            {
                kind = k.Code, applied, replace = doReplace, total = result.Count,
                created = result.Count(r => r.Action == "create"), updated = result.Count(r => r.Action == "update"), errors,
                rows = result.Select(r => new { row = r.Row, key = r.Key, action = r.Action, message = r.Message }),
            });
        }).RequirePerm(Perm.CatEdit).DisableAntiforgery().RecordImport(null, ImportShape.Catalog);

        // Đối chiếu sau khi nhập số dư đầu kỳ: tổng dư Nợ = tổng dư Có; giá trị tồn kho = số dư TK hàng tồn kho.
        g.MapGet("/opening-check", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var totals = await conn.QuerySingleAsync<(decimal Debit, decimal Credit, int Rows)>(
                "select coalesce(sum(debit), 0), coalesce(sum(credit), 0), count(*)::int from opening_balances where company_id = @companyId", new { companyId });
            var stock = await conn.QueryAsync("""
                with s as (
                    select coalesce(nullif(trim(w.inventory_account), ''), nullif(trim(i.inventory_account), ''), case i.item_type when 'material' then '152' when 'tool' then '153' when 'finished' then '155' else '1561' end) as account, sum(o.value) as stock_value
                    from item_openings o join items i on i.id = o.item_id left join warehouses w on w.id = o.warehouse_id
                    where o.company_id = @companyId group by 1
                ), b as (
                    select account, sum(debit - credit) as gl_value from opening_balances where company_id = @companyId and account ~ '^15[1235678]' group by account
                )
                select coalesce(s.account, b.account) as account, a.name as account_name, coalesce(s.stock_value, 0) as stock_value,
                       coalesce(b.gl_value, 0) as gl_value, coalesce(s.stock_value, 0) = coalesce(b.gl_value, 0) as matched
                from s full join b on b.account = s.account left join accounts a on a.company_id = @companyId and a.code = coalesce(s.account, b.account)
                order by 1
                """, new { companyId });
            var counts = await conn.QuerySingleAsync<(int Partners, int Items, int Warehouses, int Banks, int Stock)>("""
                select (select count(*) from partners where company_id = @companyId)::int, (select count(*) from items where company_id = @companyId)::int,
                       (select count(*) from warehouses where company_id = @companyId)::int, (select count(*) from bank_accounts where company_id = @companyId)::int,
                       (select count(*) from item_openings where company_id = @companyId)::int
                """, new { companyId });
            var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
            // TSCĐ, CCDC đang theo dõi tại ngày bắt đầu: TK nguyên giá dư Nợ = nguyên giá, TK hao mòn dư Có = hao mòn đầu kỳ (CCDC: 242 = giá trị − đã phân bổ).
            var assets = await conn.QueryAsync("""
                with f as (
                    select a.asset_account, coalesce(a.dep_account, a.asset_account) as dep_account, a.accumulated_opening,
                           coalesce((select r.old_cost from asset_revaluations r where r.asset_id = a.id order by r.month, r.id limit 1), a.original_cost)
                             + coalesce((select sum(c.original_cost) from fixed_assets c where c.split_from_id = a.id and c.start_date = a.start_date), 0) as cost
                    from fixed_assets a
                    where a.company_id = @companyId and a.start_date < @start::date and (a.disposal_date is null or a.disposal_date >= @start::date)
                      and not (a.split_from_id is not null and a.start_date = (select p.start_date from fixed_assets p where p.id = a.split_from_id))
                ), s as (
                    select asset_account as account, sum(cost) as v, count(*) as n from f group by 1
                    union all select dep_account, -sum(accumulated_opening), 0 from f group by 1
                ), t as (select account, sum(v) as asset_value, sum(n)::int as assets from s group by account),
                b as (
                    select account, sum(debit - credit) as gl_value from opening_balances
                    where company_id = @companyId and (account ~ '^21[1-4]' or account like '242%') group by account
                )
                select coalesce(t.account, b.account) as account, a.name as account_name, coalesce(t.assets, 0) as assets,
                       coalesce(t.asset_value, 0) as asset_value, coalesce(b.gl_value, 0) as gl_value, coalesce(t.asset_value, 0) = coalesce(b.gl_value, 0) as matched
                from t full join b on b.account = t.account left join accounts a on a.company_id = @companyId and a.code = coalesce(t.account, b.account)
                where coalesce(t.asset_value, 0) <> 0 or coalesce(b.gl_value, 0) <> 0
                order by 1
                """, new { companyId, start });
            var wip = await WipOpeningEndpoints.CheckAsync(conn, companyId);
            return Results.Ok(new
            {
                assets, wip,
                start_date = start, debit = totals.Debit, credit = totals.Credit, balanced = totals.Debit == totals.Credit, opening_rows = totals.Rows,
                stock, partners = counts.Partners, items = counts.Items, warehouses = counts.Warehouses, bank_accounts = counts.Banks, stock_rows = counts.Stock,
            });
        }).RequirePerm(Perm.CatView);
    }

    // ================================================================ tệp mẫu

    private static byte[] Template(Kind k)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Du lieu");
        for (var c = 0; c < k.Columns.Length; c++)
        {
            var col = k.Columns[c];
            var cell = ws.Cell(1, c + 1);
            cell.SetValue(col.Title);
            cell.Style.Font.SetBold().Alignment.SetWrapText(true).Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Fill.SetBackgroundColor(XLColor.FromHtml(col.Required ? "#D9E4C7" : "#EEF2E6"));
            ws.Column(c + 1).Width = col.Title.Length > 14 ? 22 : 16;
            // Cột mã, số TK: định dạng chữ để Excel không bỏ số 0 đầu / đổi thành số.
            if (col.Key is "code" or "account" or "partner_code" or "invoice_no" or "lot_no" or "item_code" or "warehouse_code" or "group_code" or "tax_code" or "account_no"
                or "bank_account_no" or "gl_account" or "inventory_account" or "revenue_account" or "cogs_account" or "expense_account" or "barcode" or "phone")
                ws.Column(c + 1).Style.NumberFormat.Format = "@";
        }
        ws.Row(1).Height = 32;
        ws.SheetView.FreezeRows(1);

        var guide = wb.Worksheets.Add("Huong dan");
        guide.Cell(1, 1).SetValue(k.Title.ToUpperInvariant()).Style.Font.SetBold().Font.SetFontSize(13);
        guide.Cell(2, 1).SetValue(k.Description);
        guide.Cell(3, 1).SetValue("Điền dữ liệu ở trang \"Du lieu\" từ dòng 2. Cột tô đậm là bắt buộc. Có thể bỏ bớt cột không dùng; " +
                                  "khi cập nhật dữ liệu đã có, cột không có trong tệp giữ nguyên giá trị cũ.");
        guide.Cell(5, 1).SetValue("Cột").Style.Font.SetBold();
        guide.Cell(5, 2).SetValue("Bắt buộc").Style.Font.SetBold();
        guide.Cell(5, 3).SetValue("Ghi chú").Style.Font.SetBold();
        for (var i = 0; i < k.Columns.Length; i++)
        {
            guide.Cell(6 + i, 1).SetValue(k.Columns[i].Title);
            guide.Cell(6 + i, 2).SetValue(k.Columns[i].Required ? "x" : "");
            guide.Cell(6 + i, 3).SetValue(k.Columns[i].Hint ?? "");
        }
        guide.Column(1).Width = 26;
        guide.Column(2).Width = 10;
        guide.Column(3).Width = 70;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ================================================================ danh mục (ghép theo mã)

    private static CrudSpec SpecOf(string code) => code switch
    {
        "partners" => CatalogEndpoints.PartnerSpec,
        "bank-accounts" => CatalogEndpoints.BankAccountSpec,
        "warehouses" => TradeEndpoints.WarehouseSpec,
        "item-groups" => TradeEndpoints.ItemGroupSpec,
        "items" => TradeEndpoints.ItemSpec,
        _ => throw new ErpException("Loại dữ liệu không hợp lệ."),
    };

    private static async Task<List<ImportRowResult>> Catalog(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, Kind k,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, HashSet<string> columns)
    {
        var spec = SpecOf(k.Code);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var labels = k.Columns.ToDictionary(c => c.Key, c => c.Title);
        foreach (var (row, cells) in rows)
        {
            var code = cells.GetValueOrDefault("code")?.Text.Trim() ?? "";
            if (code.Length == 0) { result.Add(new(row, "", "error", $"Thiếu {labels["code"]}.")); continue; }
            if (seen.TryGetValue(code, out var first)) { result.Add(new(row, code, "error", $"Mã trùng với dòng {first} trong tệp.")); continue; }
            seen[code] = row;
            await tx.SaveAsync("r");
            try
            {
                var existing = (IDictionary<string, object?>?)await conn.QueryFirstOrDefaultAsync(
                    $"select * from {spec.Table} where company_id = @companyId and code = @code", new { companyId, code }, tx);
                var values = new Dictionary<string, object?>();
                foreach (var f in spec.Fields)
                {
                    object? v = existing?.TryGetValue(f.Name, out var ev) == true ? ev is DateOnly dd ? dd.ToDateTime(TimeOnly.MinValue) : ev : null;
                    // Ô có giá trị thì ghi; ô trống (hoặc không có cột) giữ nguyên giá trị đang có.
                    // Mặt hàng: loại, tính giá xuất ghi bằng tên tiếng Việt — đọc ở ItemExtras (đổi sang mã rồi mới kiểm).
                    var viaExtras = k.Code == "items" && f.Name is "item_type" or "cost_method";
                    if (!viaExtras && columns.Contains(f.Name) && !string.IsNullOrWhiteSpace(cells.GetValueOrDefault(f.Name)?.Text))
                        v = ReadField(f, cells.GetValueOrDefault(f.Name), labels.GetValueOrDefault(f.Name) ?? f.Label);
                    if (f.Type == FieldType.Bool && v is null) v = f.Name == "is_active";
                    values[f.Name] = v;
                }
                if (k.Code == "items") await ItemExtras(conn, tx, companyId, values, cells, columns, existing is null);
                if (k.Code == "bank-accounts") values["currency"] ??= "VND";
                foreach (var f in spec.Fields.Where(f => f.Required))
                    if (values[f.Name] is null or string { Length: 0 }) throw new ErpException($"Thiếu {labels.GetValueOrDefault(f.Name) ?? f.Label}.");
                if (existing is not null) values["id"] = (int)existing["id"]!;
                if (spec.Validate is not null) await spec.Validate(conn, companyId, values);
                values.Remove("id");
                var p = new DynamicParameters(values);
                p.Add("company_id", companyId);
                if (existing is null)
                    await conn.ExecuteAsync($"insert into {spec.Table}(company_id, {string.Join(", ", values.Keys)}) values (@company_id, {string.Join(", ", values.Keys.Select(c => "@" + c))})", p, tx);
                else
                {
                    p.Add("id", (int)existing["id"]!);
                    await conn.ExecuteAsync($"update {spec.Table} set {string.Join(", ", values.Keys.Select(c => $"{c} = @{c}"))} where id = @id and company_id = @company_id", p, tx);
                }
                await tx.ReleaseAsync("r");
                result.Add(new(row, code, existing is null ? "create" : "update", null));
            }
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("r");
                result.Add(new(row, code, "error", e is PostgresException pg ? Friendly(pg) : e.Message));
            }
        }
        return result;
    }

    /// <summary>Vị trí trong kho (148): ghép theo kho + mã vị trí; ô trống giữ nguyên giá trị cũ.</summary>
    private static async Task<List<ImportRowResult>> WarehouseBins(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, HashSet<string> columns)
    {
        var whs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from warehouses where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(w => w.Code.Trim(), w => w.Id, StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>();
        foreach (var (row, c) in rows)
        {
            var whCode = c.GetValueOrDefault("warehouse_code")?.Text.Trim() ?? "";
            var code = (c.GetValueOrDefault("code")?.Text.Trim() ?? "").ToUpperInvariant();
            var key = $"{whCode} / {code}";
            await tx.SaveAsync("r");
            try
            {
                if (whCode.Length == 0) throw new ErpException("Thiếu Mã kho.");
                if (code.Length == 0) throw new ErpException("Thiếu Mã vị trí.");
                if (code.Length > 30) throw new ErpException("Mã vị trí tối đa 30 ký tự.");
                if (!whs.TryGetValue(whCode, out var wh)) throw new ErpException($"Không có kho mã \"{whCode}\".");
                if (seen.TryGetValue(key.ToUpperInvariant(), out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[key.ToUpperInvariant()] = row;
                string? Txt(string k, int max)
                {
                    var t = c.GetValueOrDefault(k)?.Text.Trim();
                    if (string.IsNullOrEmpty(t)) return null;
                    return t.Length <= max ? t : throw new ErpException($"Cột {k} tối đa {max} ký tự.");
                }
                var name = Txt("name", 200);
                var note = Txt("note", 500);
                var active = columns.Contains("is_active") ? ImportRules.Flag(c.GetValueOrDefault("is_active"), "Đang dùng") : null;
                var capacity = ImportRules.Number(c.GetValueOrDefault("capacity"), "Sức chứa");
                if (capacity is decimal cp && (cp <= 0 || decimal.Round(cp, 3) != cp)) throw new ErpException("Sức chứa phải lớn hơn 0, tối đa 3 số lẻ.");
                var block = columns.Contains("capacity_block") ? ImportRules.Flag(c.GetValueOrDefault("capacity_block"), "Chặn khi vượt sức chứa") : null;
                var id = await conn.ExecuteScalarAsync<int?>("select id from warehouse_bins where warehouse_id = @wh and code = @code", new { wh, code }, tx);
                if (id is null)
                    await conn.ExecuteAsync("""
                        insert into warehouse_bins(company_id, warehouse_id, code, name, note, is_active, capacity, capacity_block)
                        values (@companyId, @wh, @code, @name, @note, coalesce(@active, true), @capacity, coalesce(@block, false))
                        """, new { companyId, wh, code, name, note, active, capacity, block }, tx);
                else
                    await conn.ExecuteAsync("""
                        update warehouse_bins set name = coalesce(@name, name), note = coalesce(@note, note), is_active = coalesce(@active, is_active),
                            capacity = coalesce(@capacity, capacity), capacity_block = coalesce(@block, capacity_block) where id = @id
                        """, new { id, name, note, active, capacity, block }, tx);
                if (await conn.ExecuteScalarAsync<bool>("select capacity_block and capacity is null from warehouse_bins where warehouse_id = @wh and code = @code", new { wh, code }, tx))
                    throw new ErpException("Chặn khi vượt sức chứa cần có Sức chứa.");
                await tx.ReleaseAsync("r");
                result.Add(new(row, key, id is null ? "create" : "update", null));
            }
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("r");
                result.Add(new(row, key, "error", e is PostgresException pg ? Friendly(pg) : e.Message));
            }
        }
        return result;
    }

    /// <summary>
    /// Xếp hàng chưa xếp vị trí lên vị trí: mỗi (kho, ngày) một phiếu điều chuyển vị trí; kiểm hàng chưa xếp vị trí tại ngày còn đủ và tồn vị trí không âm.
    /// </summary>
    private static async Task<List<ImportRowResult>> BinPlacements(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows)
    {
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        var whs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from warehouses where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(w => w.Code.Trim(), w => w.Id, StringComparer.OrdinalIgnoreCase);
        var bins = (await conn.QueryAsync<(int Wh, string Code, int Id)>("select warehouse_id, code, id from warehouse_bins where company_id = @companyId",
            new { companyId }, tx)).ToDictionary(b => (b.Wh, b.Code.Trim().ToUpperInvariant()), b => b.Id);
        var items = (await conn.QueryAsync<(string Code, int Id, string Type)>("select code, id, item_type from items where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(i => i.Code.Trim(), i => (i.Id, i.Type), StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportRowResult>();
        var ok = new List<(int Row, string Key, int Wh, DateTime Date, int Bin, int Item, string ItemCode, decimal Qty, string? Note)>();
        foreach (var (row, c) in rows)
        {
            var whCode = c.GetValueOrDefault("warehouse_code")?.Text.Trim() ?? "";
            var binCode = c.GetValueOrDefault("bin_code")?.Text.Trim() ?? "";
            var itemCode = c.GetValueOrDefault("item_code")?.Text.Trim() ?? "";
            if (c.GetValueOrDefault("item_code")?.Number is decimal num && num == decimal.Truncate(num)) itemCode = ((long)num).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var key = $"{whCode} / {binCode} / {itemCode}";
            try
            {
                if (!whs.TryGetValue(whCode, out var wh)) throw new ErpException(whCode.Length == 0 ? "Thiếu Mã kho." : $"Không có kho mã \"{whCode}\".");
                if (!bins.TryGetValue((wh, binCode.ToUpperInvariant()), out var bin))
                    throw new ErpException(binCode.Length == 0 ? "Thiếu Mã vị trí." : $"Kho {whCode} không có vị trí \"{binCode}\".");
                if (!items.TryGetValue(itemCode, out var it)) throw new ErpException(itemCode.Length == 0 ? "Thiếu Mã hàng." : $"Không có mặt hàng mã \"{itemCode}\".");
                if (it.Type == "service") throw new ErpException($"{itemCode} là dịch vụ — không theo dõi kho.");
                var q = ImportRules.Number(c.GetValueOrDefault("quantity"), "Số lượng") ?? throw new ErpException("Thiếu Số lượng.");
                if (q <= 0 || decimal.Round(q, 3) != q) throw new ErpException("Số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
                var d = (ImportRules.Date(c.GetValueOrDefault("date"), "Ngày") ?? start).Date;
                if (d < start) throw new ErpException("Ngày trước ngày bắt đầu dùng phần mềm.");
                var note = c.GetValueOrDefault("note")?.Text.Trim();
                ok.Add((row, key, wh, d, bin, it.Id, itemCode, q, string.IsNullOrEmpty(note) ? null : note.Length > 500 ? note[..500] : note));
            }
            catch (ErpException e) { result.Add(new(row, key, "error", e.Message)); }
        }
        foreach (var g in ok.GroupBy(x => (x.Wh, x.Date)))
        {
            await tx.SaveAsync("g");
            try
            {
                var no = await BinEndpoints.NextNoAsync(conn, tx, companyId, g.Key.Date);
                var moveId = await conn.ExecuteScalarAsync<int>("""
                    insert into bin_moves(company_id, move_no, move_date, warehouse_id, description, created_by)
                    values (@companyId, @no, @d::date, @wh, 'Xếp hàng vào vị trí (nhập Excel)', @userId) returning id
                    """, new { companyId, no, d = g.Key.Date, wh = g.Key.Wh, userId }, tx);
                var n = 0;
                foreach (var x in g)
                    await conn.ExecuteAsync("""
                        insert into bin_move_lines(move_id, line_no, item_id, from_bin_id, to_bin_id, quantity, note) values (@moveId, @n, @Item, null, @Bin, @Qty, @Note)
                        """, new { moveId, n = ++n, x.Item, x.Bin, x.Qty, x.Note }, tx);
                // Hàng chưa xếp vị trí tại ngày phải đủ (từng mặt hàng).
                foreach (var item in g.Select(x => x.Item).Distinct())
                    await BinEndpoints.EnsureUnbinnedAsync(conn, tx, companyId, item, g.Key.Wh, g.Key.Date, moveId);
                await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, g.Select(x => (x.Item, g.Key.Wh)));
                await tx.ReleaseAsync("g");
                result.AddRange(g.Select(x => new ImportRowResult(x.Row, x.Key, "create", $"phiếu {no}")));
            }
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("g");
                var msg = e is PostgresException pg ? Friendly(pg) : e.Message;
                result.AddRange(g.Select(x => new ImportRowResult(x.Row, x.Key, "error", msg)));
            }
        }
        return result.OrderBy(r => r.Row).ToList();
    }

    private static object? ReadField(FieldSpec f, Excel.Cell? c, string label)
    {
        switch (f.Type)
        {
            case FieldType.Bool: return ImportRules.Flag(c, label);
            case FieldType.Int:
                var n = ImportRules.Number(c, label);
                if (n is decimal d && d != decimal.Truncate(d)) throw new ErpException($"{label}: phải là số nguyên.");
                return n is null ? null : (int)n.Value;
            case FieldType.Decimal: return ImportRules.Number(c, label);
            case FieldType.Date: return ImportRules.Date(c, label);
            default:
                var text = c?.Text.Trim();
                if (string.IsNullOrEmpty(text)) return null;
                // Mã số đọc từ ô kiểu số (vd 1121.0) → bỏ phần thập phân thừa.
                if (c?.Number is decimal num && num == decimal.Truncate(num)) text = ((long)num).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (f.MaxLength > 0 && text.Length > f.MaxLength) throw new ErpException($"{label} tối đa {f.MaxLength} ký tự.");
                return text;
        }
    }

    /// <summary>Mặt hàng: loại / cách tính giá theo tên tiếng Việt, mã nhóm → nhóm (chưa có thì tạo).</summary>
    private static async Task ItemExtras(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, Dictionary<string, object?> v,
        Dictionary<string, Excel.Cell> cells, HashSet<string> columns, bool isNew)
    {
        // Ô trống giữ nguyên giá trị đang có (mặt hàng mới: tính giá bình quân, không nhóm).
        v["item_type"] = ImportRules.ItemType(cells.GetValueOrDefault("item_type")?.Text) ?? v["item_type"];
        v["cost_method"] = ImportRules.CostMethod(cells.GetValueOrDefault("cost_method")?.Text) ?? v["cost_method"] ?? (isNew ? "average" : null);
        if (columns.Contains("group_code"))
        {
            var gcode = cells.GetValueOrDefault("group_code")?.Text.Trim();
            if (!string.IsNullOrEmpty(gcode))
            {
                if (gcode.Length > 30) throw new ErpException("Mã nhóm hàng tối đa 30 ký tự.");
                v["group_id"] = await conn.ExecuteScalarAsync<int?>("select id from item_groups where company_id = @companyId and code = @gcode", new { companyId, gcode }, tx)
                    ?? await conn.ExecuteScalarAsync<int>("insert into item_groups(company_id, code, name, is_active) values (@companyId, @gcode, @gcode, true) returning id",
                        new { companyId, gcode }, tx);
            }
        }
    }

    // ================================================================ NCC có rủi ro về thuế

    /// <summary>Tồn tối thiểu, tối đa theo mặt hàng × kho.</summary>
    private static async Task<List<ImportRowResult>> StockLevels(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, bool replace)
    {
        if (replace) await conn.ExecuteAsync("delete from item_warehouse_levels where company_id = @companyId", new { companyId }, tx);
        var items = (await conn.QueryAsync<(string Code, int Id, string Type)>("select code, id, item_type from items where company_id = @companyId", new { companyId }, tx)).ToDictionary(i => i.Code, i => (i.Id, i.Type), StringComparer.OrdinalIgnoreCase);
        var whs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from warehouses where company_id = @companyId and not is_subcontract", new { companyId }, tx)).ToDictionary(w => w.Code, w => w.Id, StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, cells) in rows)
        {
            string Text(string k) => (cells.GetValueOrDefault(k)?.Number is decimal n && n == decimal.Truncate(n) ? ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture) : cells.GetValueOrDefault(k)?.Text ?? "").Trim();
            var (icode, wcode) = (Text("item_code"), Text("warehouse_code"));
            var key = $"{icode} / {wcode}";
            try
            {
                if (!items.TryGetValue(icode, out var item)) throw new ErpException(icode == "" ? "Thiếu mã hàng." : $"Chưa có mặt hàng mã {icode}.");
                if (item.Type == "service") throw new ErpException($"{icode} là dịch vụ — không có tồn kho.");
                if (!whs.TryGetValue(wcode, out var wh)) throw new ErpException(wcode == "" ? "Thiếu mã kho." : $"Không có kho mã \"{wcode}\".");
                if (seen.TryGetValue(key, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[key] = row;
                var min = ImportRules.Number(cells.GetValueOrDefault("min_stock"), "Tồn tối thiểu") ?? 0;
                var max = ImportRules.Number(cells.GetValueOrDefault("max_stock"), "Tồn tối đa") ?? 0;
                StockLevelEndpoints.Validate(wcode, min, max);
                var had = await conn.ExecuteAsync("delete from item_warehouse_levels where item_id = @Id and warehouse_id = @wh", new { item.Id, wh }, tx) > 0;
                if (min > 0 || max > 0) await conn.ExecuteAsync("insert into item_warehouse_levels(company_id, item_id, warehouse_id, min_stock, max_stock) values (@companyId, @Id, @wh, @min, @max)", new { companyId, item.Id, wh, min, max }, tx);
                result.Add(new ImportRowResult(row, key, had ? "update" : min > 0 || max > 0 ? "create" : "skip", null));
            }
            catch (ErpException e) { result.Add(new ImportRowResult(row, key, "error", e.Message)); }
        }
        return result;
    }

    private static async Task<List<ImportRowResult>> RiskyTaxpayers(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, bool replace)
    {
        if (replace) await conn.ExecuteAsync("delete from risky_taxpayers where company_id = @companyId", new { companyId }, tx);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>();
        foreach (var (row, cells) in rows)
        {
            var raw = cells.GetValueOrDefault("tax_code") is { } c ? (c.Number is decimal n && n == decimal.Truncate(n) ? ((long)n).ToString("0000000000") : c.Text) : "";
            var key = raw.Trim();
            try
            {
                var tc = Domain.RiskyTaxpayers.Normalize(raw);
                key = tc;
                if (seen.TryGetValue(tc, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[tc] = row;
                var kind = Domain.RiskyTaxpayers.Kind(cells.GetValueOrDefault("risk_kind")?.Text);
                var date = ImportRules.Date(cells.GetValueOrDefault("effective_date"), "Ngày thông báo");
                string? T(string k, int max)
                {
                    var t = cells.GetValueOrDefault(k)?.Text.Trim();
                    if (string.IsNullOrEmpty(t)) return null;
                    return t.Length > max ? throw new ErpException($"Cột {k} tối đa {max} ký tự.") : t;
                }
                var existed = await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from risky_taxpayers where company_id = @companyId and tax_code = @tc)", new { companyId, tc }, tx);
                await conn.ExecuteAsync("""
                    insert into risky_taxpayers(company_id, tax_code, name, risk_kind, effective_date, source, note)
                    values (@companyId, @tc, @name, @kind, @date::date, @source, @note)
                    on conflict (company_id, tax_code) do update set name = coalesce(excluded.name, risky_taxpayers.name), risk_kind = excluded.risk_kind,
                        effective_date = coalesce(excluded.effective_date, risky_taxpayers.effective_date),
                        source = coalesce(excluded.source, risky_taxpayers.source), note = coalesce(excluded.note, risky_taxpayers.note),
                        is_active = true, removed_date = null
                    """, new { companyId, tc, name = T("name", 300), kind, date, source = T("source", 200), note = T("note", 2000) }, tx);
                result.Add(new(row, tc, existed ? "update" : "create", null));
            }
            catch (ErpException e)
            {
                result.Add(new(row, key, "error", e.Message));
            }
        }
        return result;
    }

    // ================================================================ TSCĐ, CCDC đầu kỳ

    private static async Task<List<ImportRowResult>> Assets(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, HashSet<string> columns)
    {
        var labels = Kinds.First(k => k.Code == "assets").Columns.ToDictionary(c => c.Key, c => c.Title);
        string[] fields = ["name", "category", "department", "asset_account", "dep_account", "expense_account", "original_cost", "start_date", "months",
            "accumulated_opening", "quantity", "unit", "prorate_by_day", "note"];
        var specFields = PeriodEndEndpoints.AssetFields.ToDictionary(f => f.Name);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, cells) in rows)
        {
            var codeCell = cells.GetValueOrDefault("code");
            var code = (codeCell?.Number is decimal cn && cn == decimal.Truncate(cn) ? ((long)cn).ToString(System.Globalization.CultureInfo.InvariantCulture) : codeCell?.Text ?? "").Trim();
            var key = code;
            await tx.SaveAsync("r");
            try
            {
                var kind = ImportRules.AssetKind(cells.GetValueOrDefault("kind")?.Text) ?? throw new ErpException("Thiếu loại (TSCĐ / CCDC).");
                if (code.Length == 0) throw new ErpException("Thiếu mã tài sản.");
                key = $"{(kind == "fixed" ? "TSCĐ" : "CCDC")} {code}";
                if (seen.TryGetValue(key, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[key] = row;
                var existing = (IDictionary<string, object?>?)await conn.QueryFirstOrDefaultAsync("""
                    select a.*, a.increase_voucher_id is not null or a.disposal_voucher_id is not null or a.split_from_id is not null
                             or exists(select 1 from depreciation_lines d where d.asset_id = a.id) or exists(select 1 from asset_revaluations r where r.asset_id = a.id)
                             or exists(select 1 from asset_transfers t where t.asset_id = a.id) or exists(select 1 from fixed_assets c where c.split_from_id = a.id) as busy
                    from fixed_assets a where a.company_id = @companyId and a.kind = @kind and a.code = @code
                    """, new { companyId, kind, code }, tx);
                if (existing is not null && (bool)existing["busy"]!)
                    throw new ErpException("Tài sản đã phát sinh nghiệp vụ (ghi tăng, khấu hao / phân bổ, đánh giá lại, điều chuyển, tách…) — sửa ở danh mục.");
                var v = new Dictionary<string, object?> { ["kind"] = kind, ["code"] = code, ["job_id"] = existing?["job_id"], ["disposal_date"] = null };
                foreach (var f in fields)
                {
                    object? val = existing?.TryGetValue(f, out var ev) == true ? ev is DateOnly dd ? dd.ToDateTime(TimeOnly.MinValue) : ev : null;
                    if (columns.Contains(f) && !string.IsNullOrWhiteSpace(cells.GetValueOrDefault(f)?.Text))
                        val = ReadField(specFields[f], cells.GetValueOrDefault(f), labels[f]);
                    v[f] = val;
                }
                if (existing is null)
                {
                    v["asset_account"] ??= kind == "fixed" ? "2112" : "242";
                    v["dep_account"] ??= kind == "fixed" ? "2141" : null;
                    v["expense_account"] ??= kind == "fixed" ? "6424" : "6423";
                    if (!(columns.Contains("prorate_by_day") && !string.IsNullOrWhiteSpace(cells.GetValueOrDefault("prorate_by_day")?.Text)))
                        v["prorate_by_day"] = kind == "fixed";
                }
                foreach (var f in new[] { "name", "original_cost", "start_date", "months" })
                    if (v[f] is null or string { Length: 0 }) throw new ErpException($"Thiếu {labels[f]}.");
                if (v["quantity"] is decimal q && kind == "fixed" && q != 1) throw new ErpException("TSCĐ theo dõi từng tài sản (số lượng 1).");
                var id = existing is null ? (int?)null : (int)existing["id"]!;
                await PeriodEndEndpoints.ValidateAsset(conn, companyId, v, id);
                var p = new DynamicParameters(v);
                p.Add("company_id", companyId);
                if (id is null)
                    await conn.ExecuteAsync($"insert into fixed_assets(company_id, {string.Join(", ", v.Keys)}) values (@company_id, {string.Join(", ", v.Keys.Select(c => "@" + c))})", p, tx);
                else
                {
                    p.Add("id", id);
                    await conn.ExecuteAsync($"update fixed_assets set {string.Join(", ", v.Keys.Select(c => $"{c} = @{c}"))} where id = @id and company_id = @company_id", p, tx);
                }
                await tx.ReleaseAsync("r");
                result.Add(new(row, key, id is null ? "create" : "update", null));
            }
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("r");
                result.Add(new(row, key, "error", e is PostgresException pg ? Friendly(pg) : e.Message));
            }
        }
        return result;
    }

    private static string Friendly(PostgresException e) => e.SqlState switch
    {
        "23505" => "Trùng dữ liệu đã có (mã / khoá duy nhất).",
        "23503" => "Tham chiếu tới dữ liệu không tồn tại.",
        "22001" => "Giá trị quá dài.",
        _ => "Lỗi dữ liệu: " + e.MessageText,
    };

    // ================================================================ số dư đầu kỳ

    private static async Task EnsureStartOpen(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, start);
    }

    private static async Task<List<ImportRowResult>> OpeningBalances(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, bool replace)
    {
        await EnsureStartOpen(conn, tx, companyId);
        if (replace) await conn.ExecuteAsync("delete from opening_balances where company_id = @companyId", new { companyId }, tx);
        var accounts = (await conn.QueryAsync<(string Code, bool Detail, bool TrackPartner)>("""
            select a.code, not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code), a.track_partner
            from accounts a where a.company_id = @companyId
            """, new { companyId }, tx)).ToDictionary(a => a.Code, a => (a.Detail, a.TrackPartner));
        var partners = (await conn.QueryAsync<(string Code, int Id)>("select code, id from partners where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(p => p.Code, p => p.Id, StringComparer.OrdinalIgnoreCase);
        var currencies = (await conn.QueryAsync<(string Code, string Kind)>("select trim(code), kind from currencies", transaction: tx)).ToDictionary(c => c.Code, c => c.Kind);
        async Task<Dictionary<string, int>> Codes(string table) => (await conn.QueryAsync<(string Code, int Id)>($"select code, id from {table} where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Code, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var dims = new (string Column, string Label, Dictionary<string, int> Map)[] { ("job_code", "vụ việc", await Codes("jobs")), ("stat_code", "mã thống kê", await Codes("stat_codes")), ("expense_item_code", "khoản mục phí", await Codes("expense_items")) };
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>();
        foreach (var (row, cells) in rows)
        {
            string Text(string k) => (cells.GetValueOrDefault(k)?.Number is decimal n && n == decimal.Truncate(n)
                ? ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture) : cells.GetValueOrDefault(k)?.Text ?? "").Trim();
            var account = Text("account");
            var pcode = Text("partner_code");
            var key = string.Join(" / ", new[] { account, pcode }.Concat(dims.Select(d => Text(d.Column) is { Length: > 0 } c ? $"{d.Label} {c}" : "")).Where(x => x.Length > 0));
            try
            {
                if (account.Length == 0) throw new ErpException("Thiếu tài khoản.");
                if (!accounts.TryGetValue(account, out var acc)) throw new ErpException($"Tài khoản {account} không có trong hệ thống tài khoản.");
                if (!acc.Detail) throw new ErpException($"TK {account} có TK chi tiết — nhập số dư vào TK chi tiết.");
                int? pid = null;
                if (pcode.Length > 0) pid = partners.TryGetValue(pcode, out var p) ? p : throw new ErpException($"Chưa có đối tượng mã {pcode} — nhập danh mục đối tượng trước.");
                if (acc.TrackPartner && pid is null) throw new ErpException($"TK {account} theo dõi theo đối tượng — ghi mã đối tượng.");
                var ids = dims.Select(d => Text(d.Column) is { Length: > 0 } c ? d.Map.TryGetValue(c, out var x) ? x : throw new ErpException($"Chưa có {d.Label} mã {c} — nhập danh mục trước.") : (int?)null).ToArray();
                var (job, stat, item) = (ids[0], ids[1], ids[2]);
                if (seen.TryGetValue(key, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[key] = row;
                var debit = ImportRules.Number(cells.GetValueOrDefault("debit"), "Dư Nợ") ?? 0;
                var credit = ImportRules.Number(cells.GetValueOrDefault("credit"), "Dư Có") ?? 0;
                if (debit < 0 || credit < 0) throw new ErpException("Số dư không được âm — ghi vào cột bên kia.");
                if (debit > 0 && credit > 0) throw new ErpException("Mỗi dòng chỉ ghi dư Nợ hoặc dư Có.");
                if (decimal.Round(debit, 0) != debit || decimal.Round(credit, 0) != credit) throw new ErpException("Số dư VND không có số lẻ.");
                var currency = Text("currency").ToUpperInvariant();
                if (currency.Length == 0) currency = "VND";
                if (!currencies.TryGetValue(currency, out var curKind)) throw new ErpException($"Loại tiền {currency} chưa khai báo.");
                if (GoldRules.OpeningProblem(account, currency, curKind == "gold") is { } goldProblem) throw new ErpException(goldProblem);
                var dfc = ImportRules.Number(cells.GetValueOrDefault("debit_fc"), "Dư Nợ nguyên tệ") ?? 0;
                var cfc = ImportRules.Number(cells.GetValueOrDefault("credit_fc"), "Dư Có nguyên tệ") ?? 0;
                if (currency == "VND") { dfc = 0; cfc = 0; }
                else if ((dfc > 0) != (debit > 0) || (cfc > 0) != (credit > 0))
                    throw new ErpException("Số dư ngoại tệ: nhập cả nguyên tệ và quy đổi VND cùng bên Nợ / Có.");
                const string Same = "company_id = @companyId and account = @account and partner_id is not distinct from @pid::int and job_id is not distinct from @job::int "
                                    + "and stat_code_id is not distinct from @stat::int and expense_item_id is not distinct from @item::int";
                var existed = await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from opening_balances where {Same})", new { companyId, account, pid, job, stat, item }, tx);
                if (debit == 0 && credit == 0)
                {
                    await conn.ExecuteAsync($"delete from opening_balances where {Same}", new { companyId, account, pid, job, stat, item }, tx);
                    result.Add(new(row, key, existed ? "update" : "skip", existed ? "Số dư 0 — đã bỏ dòng cũ." : "Số dư 0 — bỏ qua."));
                    continue;
                }
                await conn.ExecuteAsync("""
                    insert into opening_balances(company_id, account, partner_id, debit, credit, debit_fc, credit_fc, currency, job_id, stat_code_id, expense_item_id)
                    values (@companyId, @account, @pid, @debit, @credit, @dfc, @cfc, @currency, @job, @stat, @item)
                    on conflict (company_id, account, coalesce(partner_id, 0), coalesce(job_id, 0), coalesce(stat_code_id, 0), coalesce(expense_item_id, 0))
                    do update set debit = excluded.debit, credit = excluded.credit, debit_fc = excluded.debit_fc, credit_fc = excluded.credit_fc, currency = excluded.currency
                    """, new { companyId, account, pid, debit, credit, dfc, cfc, currency, job, stat, item }, tx);
                result.Add(new(row, key, existed ? "update" : "create", null));
            }
            catch (ErpException e)
            {
                result.Add(new(row, key, "error", e.Message));
            }
        }
        return result;
    }

    // ================================================================ công nợ đầu kỳ theo hoá đơn

    private static async Task<List<ImportRowResult>> OpeningInvoices(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, bool replace)
    {
        if (replace)
        {
            var settled = await conn.ExecuteScalarAsync<int>("""
                select count(distinct oi.id) from opening_invoices oi join debt_settlements s on s.opening_invoice_id = oi.id where oi.company_id = @companyId
                """, new { companyId }, tx);
            if (settled > 0)
                throw new ErpException($"Có {settled} hoá đơn đầu kỳ đã đối trừ với chứng từ thu / trả tiền — nhập thay toàn bộ sẽ mất các đối trừ đó. " +
                                       "Nhập bổ sung (không thay), hoặc bỏ đối trừ ở màn Đối trừ chứng từ trước.");
            await conn.ExecuteAsync("delete from opening_invoices where company_id = @companyId", new { companyId }, tx);
        }
        var partners = (await conn.QueryAsync<(string Code, int Id)>("select code, id from partners where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(p => p.Code, p => p.Id, StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportRowResult>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastRow = new Dictionary<(string, int), int>();
        foreach (var (row, cells) in rows)
        {
            string Text(string k) => (cells.GetValueOrDefault(k)?.Number is decimal n && n == decimal.Truncate(n)
                ? ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture) : cells.GetValueOrDefault(k)?.Text ?? "").Trim();
            var account = Text("account");
            var pcode = Text("partner_code");
            var no = Text("invoice_no");
            var key = $"{account} / {pcode} / {no}";
            try
            {
                if (!partners.TryGetValue(pcode, out var pid))
                    throw new ErpException(pcode.Length == 0 ? "Thiếu mã đối tượng." : $"Chưa có đối tượng mã {pcode} — nhập danh mục đối tượng trước.");
                if (seen.TryGetValue(key, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp.");
                seen[key] = row;
                var invDate = ImportRules.Date(cells.GetValueOrDefault("invoice_date"), "Ngày hoá đơn") ?? throw new ErpException("Thiếu ngày hoá đơn.");
                var due = ImportRules.Date(cells.GetValueOrDefault("due_date"), "Hạn thanh toán");
                var amount = ImportRules.Number(cells.GetValueOrDefault("amount"), "Số còn nợ") ?? throw new ErpException("Thiếu số còn nợ.");
                var existingId = await conn.ExecuteScalarAsync<int?>(
                    "select id from opening_invoices where company_id = @companyId and account = @account and partner_id = @pid and invoice_no = @no",
                    new { companyId, account, pid, no }, tx);
                var existed = existingId is not null;
                if (existingId is int eid)
                    await DebtEndpoints.EnsureSettledKeptAsync(conn, tx, companyId, eid, amount == 0 ? null : account, pid, amount);
                if (amount == 0)
                {
                    await conn.ExecuteAsync("delete from opening_invoices where company_id = @companyId and account = @account and partner_id = @pid and invoice_no = @no",
                        new { companyId, account, pid, no }, tx);
                    result.Add(new(row, key, existed ? "update" : "skip", existed ? "Số còn nợ 0 — đã bỏ hoá đơn." : "Số còn nợ 0 — bỏ qua."));
                    continue;
                }
                var v = await DebtEndpoints.Validate(conn, tx, companyId, account, pid, no, invDate, due, amount);
                var note = Text("note") is { Length: > 0 } t ? t : null;
                if (note is { Length: > 250 }) throw new ErpException("Ghi chú tối đa 250 ký tự.");
                await conn.ExecuteAsync("""
                    insert into opening_invoices(company_id, account, partner_id, invoice_no, invoice_date, due_date, amount, note)
                    values (@companyId, @Account, @pid, @InvoiceNo, @invDate, @due, @amount, @note)
                    on conflict (company_id, account, partner_id, invoice_no)
                    do update set invoice_date = excluded.invoice_date, due_date = excluded.due_date, amount = excluded.amount,
                                  note = coalesce(excluded.note, opening_invoices.note)
                    """, new { companyId, v.Account, pid, v.InvoiceNo, invDate, due, amount, note }, tx);
                result.Add(new(row, key, existed ? "update" : "create", null));
                lastRow[(v.Account, pid)] = result.Count - 1;
            }
            catch (ErpException e)
            {
                result.Add(new(row, key, "error", e.Message));
            }
        }
        // Nhắc (không chặn): tổng hoá đơn khác số dư đầu kỳ của TK × đối tượng.
        foreach (var ((acc, pid), idx) in lastRow)
        {
            var (inv, bal) = await conn.QuerySingleAsync<(decimal, decimal)>("""
                select coalesce((select sum(amount) from opening_invoices where company_id = @companyId and account = @acc and partner_id = @pid), 0),
                       coalesce((select sum(case when @acc like '3%' then credit - debit else debit - credit end) from opening_balances
                                 where company_id = @companyId and account = @acc and partner_id = @pid), 0)
                """, new { companyId, acc, pid }, tx);
            if (inv != bal)
                result[idx] = result[idx] with
                {
                    Message = inv > bal
                        ? $"Tổng hoá đơn {Vnd(inv)} lớn hơn số dư đầu kỳ {Vnd(bal)} — phần thừa coi như đã thu / trả."
                        : $"Tổng hoá đơn {Vnd(inv)} nhỏ hơn số dư đầu kỳ {Vnd(bal)} — phần còn lại tính tuổi nợ từ ngày bắt đầu.",
                };
        }
        return result;
    }

    private static string Vnd(decimal v) => v.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));

    // ================================================================ tồn kho đầu kỳ

    private static async Task<List<ImportRowResult>> ItemOpenings(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId,
        List<(int Row, Dictionary<string, Excel.Cell> Cells)> rows, bool replace)
    {
        await EnsureStartOpen(conn, tx, companyId);
        var result = new List<ImportRowResult>();
        var touched = new HashSet<(int, int)>();
        if (replace)
        {
            if (await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from trade_lines t join item_openings o on o.id = t.source_opening_id where o.company_id = @companyId)", new { companyId }, tx))
                throw new ErpException("Đã có chứng từ xuất đích danh chọn lô tồn đầu kỳ — không thay toàn bộ được; bỏ chọn \"thay toàn bộ\" để chỉ cập nhật từng dòng.");
            if (await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from opening_serials x join item_openings o on o.id = x.opening_id where o.company_id = @companyId)", new { companyId }, tx))
                throw new ErpException("Đã khai serial cho tồn kho đầu kỳ — không thay toàn bộ được; bỏ chọn \"thay toàn bộ\" để chỉ cập nhật từng dòng.");
            if (await conn.ExecuteScalarAsync<bool>(
                    """
                    select exists(select 1 from lot_recall_lots rl join lot_recalls r on r.id = rl.recall_id
                                  join item_openings o on o.company_id = r.company_id
                                       and (rl.opening_id = o.id or (rl.lot_no is not null and o.item_id = rl.item_id and o.lot_no = rl.lot_no))
                                  where r.company_id = @companyId and r.status = 'open')
                    """, new { companyId }, tx))
                throw new ErpException("Có lô tồn đầu kỳ thuộc hồ sơ thu hồi đang mở — không thay toàn bộ được; bỏ chọn \"thay toàn bộ\" để chỉ cập nhật từng dòng.");
            foreach (var pr in await conn.QueryAsync<(int, int)>("delete from item_openings where company_id = @companyId returning item_id, warehouse_id", new { companyId }, tx))
                touched.Add(pr);
        }
        var items = (await conn.QueryAsync<(string Code, int Id, string Type, bool Track, bool Serial, bool Lot)>(
                "select code, id, item_type, track_expiry, track_serial, track_lot from items where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(i => i.Code, i => (i.Id, i.Type, i.Track, i.Serial, i.Lot), StringComparer.OrdinalIgnoreCase);
        var whs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from warehouses where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(w => w.Code, w => w.Id, StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, cells) in rows)
        {
            string Text(string k) => (cells.GetValueOrDefault(k)?.Number is decimal n && n == decimal.Truncate(n)
                ? ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture) : cells.GetValueOrDefault(k)?.Text ?? "").Trim();
            var icode = Text("item_code");
            var wcode = Text("warehouse_code");
            var lotNo = Text("lot_no") is { Length: > 0 } ln ? ln : null;
            var key = lotNo is null ? $"{icode} / {wcode}" : $"{icode} / {wcode} / {lotNo}";
            try
            {
                if (lotNo is { Length: > 60 }) throw new ErpException("Số lô tối đa 60 ký tự.");
                var lotDate = ImportRules.Date(cells.GetValueOrDefault("lot_date"), "Ngày nhập lô");
                if (lotDate is not null && lotNo is null) throw new ErpException("Có ngày nhập lô thì ghi số lô.");
                var expiry = ImportRules.Date(cells.GetValueOrDefault("expiry_date"), "Hạn dùng")?.Date;
                if (!items.TryGetValue(icode, out var item)) throw new ErpException(icode.Length == 0 ? "Thiếu mã hàng." : $"Chưa có mặt hàng mã {icode} — nhập danh mục mặt hàng trước.");
                if (item.Type == "service") throw new ErpException($"{icode} là dịch vụ — không có tồn kho.");
                if (item.Track && expiry is null) throw new ErpException($"{icode} theo dõi hạn dùng — ghi cột Hạn dùng của lô.");
                // Theo dõi lô (159): nhập lại tệp phải ghép đúng lô — không tự sinh số lô khi nhập từ Excel.
                if (item.Lot && lotNo is null) throw new ErpException($"{icode} theo dõi lô — ghi cột Số lô.");
                var oldId = await conn.ExecuteScalarAsync<int?>(
                    "select id from item_openings where company_id = @companyId and item_id = @iid and warehouse_id = @wid0 and coalesce(lot_no, '') = coalesce(@lotNo, '')",
                    new { companyId, iid = item.Id, wid0 = whs.GetValueOrDefault(wcode), lotNo }, tx);
                if (oldId is int oi) await LotStore.EnsureOpeningFreeAsync(conn, tx, companyId, item.Id, oi);
                var serials = SerialRules.Normalize("Danh sách serial", SerialRules.Split(Text("serials")));
                if (serials.Count > 0 && !item.Serial) throw new ErpException($"{icode} không theo dõi serial — bỏ trống cột Danh sách serial.");
                if (!whs.TryGetValue(wcode, out var wid)) throw new ErpException(wcode.Length == 0 ? "Thiếu mã kho." : $"Chưa có kho mã {wcode}.");
                if (seen.TryGetValue(key, out var first)) throw new ErpException($"Trùng với dòng {first} trong tệp — gộp thành một dòng.");
                seen[key] = row;
                var qty = ImportRules.Number(cells.GetValueOrDefault("quantity"), "Số lượng") ?? 0;
                if (qty < 0) throw new ErpException("Số lượng không được âm.");
                if (decimal.Round(qty, 3) != qty) throw new ErpException("Số lượng tối đa 3 số lẻ.");
                var value = ImportRules.Number(cells.GetValueOrDefault("value"), "Giá trị");
                var unit = ImportRules.Number(cells.GetValueOrDefault("unit_cost"), "Đơn giá");
                var val = value ?? (unit is decimal u ? decimal.Round(qty * u, 0, MidpointRounding.AwayFromZero) : throw new ErpException("Ghi Giá trị hoặc Đơn giá."));
                if (val < 0) throw new ErpException("Giá trị không được âm.");
                if (decimal.Round(val, 0) != val) throw new ErpException("Giá trị VND không có số lẻ.");
                if (qty == 0 && val != 0) throw new ErpException("Số lượng 0 thì giá trị phải 0.");
                var lotUsed = await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce(sum(t.quantity), 0) from trade_lines t join item_openings o on o.id = t.source_opening_id
                    where o.company_id = @companyId and o.item_id = @iid and o.warehouse_id = @wid and coalesce(o.lot_no, '') = coalesce(@lotNo, '')
                    """, new { companyId, iid = item.Id, wid, lotNo }, tx);
                if (qty < lotUsed) throw new ErpException($"Đã xuất đích danh {lotUsed:#,0.###} từ lô tồn đầu kỳ này — số lượng không được nhỏ hơn.");
                var existed = await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from item_openings where company_id = @companyId and item_id = @iid and warehouse_id = @wid and coalesce(lot_no, '') = coalesce(@lotNo, ''))",
                    new { companyId, iid = item.Id, wid, lotNo }, tx);
                if (qty == 0)
                {
                    if (lotUsed > 0) throw new ErpException("Lô tồn đầu kỳ đã được xuất đích danh — không bỏ được.");
                    if (serials.Count > 0) throw new ErpException("Số lượng 0 thì không ghi serial.");
                    var oldSerials = (await conn.QueryAsync<long>("""
                        select x.serial_id from opening_serials x join item_openings o on o.id = x.opening_id
                        where o.company_id = @companyId and o.item_id = @iid and o.warehouse_id = @wid and coalesce(o.lot_no, '') = coalesce(@lotNo, '')
                        """, new { companyId, iid = item.Id, wid, lotNo }, tx)).ToList();
                    await conn.ExecuteAsync("delete from item_openings where company_id = @companyId and item_id = @iid and warehouse_id = @wid and coalesce(lot_no, '') = coalesce(@lotNo, '')",
                        new { companyId, iid = item.Id, wid, lotNo }, tx);
                    await SerialStore.EnsureAsync(conn, tx, companyId, null, oldSerials);   // serial đầu kỳ đã xuất thì không bỏ được
                    result.Add(new(row, key, existed ? "update" : "skip", existed ? "Số lượng 0 — đã bỏ dòng cũ." : "Số lượng 0 — bỏ qua."));
                }
                else
                {
                    var oid = await conn.ExecuteScalarAsync<int>("""
                        insert into item_openings(company_id, item_id, warehouse_id, quantity, value, lot_no, lot_date, expiry_date)
                        values (@companyId, @iid, @wid, @qty, @val, @lotNo, @lotDate, @expiry)
                        on conflict (company_id, item_id, warehouse_id, (coalesce(lot_no, ''))) do update
                            set quantity = excluded.quantity, value = excluded.value, lot_date = excluded.lot_date, expiry_date = excluded.expiry_date
                        returning id
                        """, new { companyId, iid = item.Id, wid, qty, val, lotNo, lotDate, expiry }, tx);
                    if (serials.Count > 0) await SerialStore.SetOpeningAsync(conn, tx, companyId, oid, serials, "Danh sách serial");
                    else if (await conn.ExecuteScalarAsync<int>("select count(*)::int from opening_serials where opening_id = @oid", new { oid }, tx) is var kept && kept > qty)
                        throw new ErpException($"Đã khai {kept} serial cho dòng tồn này — số lượng không được nhỏ hơn (hoặc ghi lại cột Danh sách serial).");
                    result.Add(new(row, key, existed ? "update" : "create", serials.Count > 0 ? $"{serials.Count} serial" : null));
                }
                touched.Add((item.Id, wid));
            }
            catch (ErpException e)
            {
                result.Add(new(row, key, "error", e.Message));
            }
        }
        // Tồn kho không được âm ở bất kỳ ngày nào sau khi đổi tồn đầu kỳ (đã có chứng từ xuất).
        if (result.All(r => r.Action != "error"))
        {
            try { await TradeService.EnsureNoNegativeStock(conn, tx, companyId, touched); }
            catch (ErpException e) { result.Add(new(0, "", "error", e.Message)); }
        }
        return result;
    }
}
