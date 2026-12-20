using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="CreateOnly">Thêm mới từ màn hình: đã có dòng cùng mặt hàng, kho, lô thì báo lỗi thay vì ghi đè.</param>
public sealed record OpeningStockInput(int ItemId, int WarehouseId, decimal Quantity, decimal Value, string? LotNo = null, DateTime? LotDate = null,
    DateTime? ExpiryDate = null, bool CreateOnly = false);
public sealed record RecalcInput(DateTime From, DateTime To);
/// <param name="Uom">Đơn vị quy đổi (140); Quantity / UnitPrice khi đó là UomQuantity / UomPrice theo đơn vị này.</param>
/// <param name="WarehouseId">Kho nhận của dòng đề nghị mua, đơn mua; kho xuất của dòng đơn bán (258); báo giá bỏ qua.</param>
public sealed record OrderLineInput(int ItemId, string? Description, decimal Quantity, decimal? UnitPrice,
    decimal? DiscountRate, decimal? DiscountAmount, decimal? VatRate, int? PromotionId = null, int? StatCodeId = null,
    string? Uom = null, decimal? UomQuantity = null, decimal? UomPrice = null, long? RequestLineId = null, int? JobId = null, int? ExpenseItemId = null, int? WarehouseId = null);
public sealed record OrderInput(string Kind, string? OrderNo, DateTime OrderDate, DateTime? DeliveryDate, int PartnerId,
    string? Description, string? Status, List<OrderLineInput> Lines, string? Currency = null, decimal? ExchangeRate = null, bool CreditOverride = false,
    DateTime? ValidUntil = null, int? SalespersonId = null, int? SourceOrderId = null, int? ContractId = null, int? RequestId = null,
    string? BudgetOverrideReason = null, bool PromoOverride = false);
public sealed record OrderStatusInput(string Status, string? BudgetOverrideReason = null, bool CreditOverride = false, bool PromoOverride = false);

/// <summary>Bán hàng, mua hàng, kho: danh mục hàng/kho, tồn đầu kỳ, chứng từ hàng hoá, đơn hàng, báo cáo kho.</summary>
public static class TradeEndpoints
{
    /// <summary>Khai báo danh mục dùng chung cho màn nhập tay và nhập Excel.</summary>
    internal static readonly CrudSpec ItemSpec = new CrudSpec("/items", "items", "mặt hàng",
        [
            new("code", "Mã hàng", Required: true, MaxLength: 40),
            new("name", "Tên hàng", Required: true, MaxLength: 300),
            new("unit", "Đơn vị tính", Required: true, MaxLength: 30),
            new("item_type", "Loại", Required: true, MaxLength: 10),
            new("group_id", "Nhóm hàng", FieldType.Int),
            new("inventory_account", "TK kho", MaxLength: 20),
            new("revenue_account", "TK doanh thu", MaxLength: 20),
            new("cogs_account", "TK giá vốn", MaxLength: 20),
            new("expense_account", "TK chi phí", MaxLength: 20),
            new("vat_rate", "Thuế suất GTGT", FieldType.Decimal),
            new("excise_rate", "Thuế suất TTĐB", FieldType.Decimal),
            new("sale_price", "Giá bán", FieldType.Decimal),
            new("purchase_price", "Giá mua", FieldType.Decimal),
            new("min_stock", "Tồn tối thiểu", FieldType.Decimal),
            new("max_stock", "Tồn tối đa", FieldType.Decimal),
            new("supplier_id", "Nhà cung cấp thường mua", FieldType.Int),
            new("cost_method", "Tính giá xuất", MaxLength: 10),
            new("track_expiry", "Theo dõi hạn dùng theo lô", FieldType.Bool),
            new("track_serial", "Theo dõi serial", FieldType.Bool),
            new("track_lot", "Theo dõi lô", FieldType.Bool),
            new("warranty_months", "Bảo hành (tháng)", FieldType.Int),
            new("qc_required", "Kiểm tra chất lượng khi nhập", FieldType.Bool),
            new("qc_delivery", "Kiểm trước khi giao", FieldType.Bool),
            new("lead_time_days", "Thời gian mua / sản xuất (ngày)", FieldType.Int),
            new("fence_days", "Số ngày giữ nguyên kế hoạch", FieldType.Int),
            new("min_order_qty", "SL đặt tối thiểu", FieldType.Decimal),
            new("order_multiple", "Bội số đặt", FieldType.Decimal),
            new("supply_type", "Cách cung ứng (MRP)", MaxLength: 4),
            new("barcode", "Mã vạch", MaxLength: 60),
            new("no_promotion", "Không được khuyến mại", FieldType.Bool),
            new("note", "Ghi chú", MaxLength: 1000),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select i.id, i.code, i.name, i.unit, i.item_type, i.group_id, g.code as group_code, g.name as group_name,
               i.inventory_account, i.revenue_account, i.cogs_account, i.expense_account, i.vat_rate, i.excise_rate,
               i.sale_price, i.purchase_price, i.min_stock, i.cost_method, i.barcode, i.note, i.is_active,
               i.max_stock, i.supplier_id, sp.code as supplier_code, sp.name as supplier_name, i.track_expiry, i.track_serial, i.warranty_months,
               i.qc_required, i.qc_delivery, i.lead_time_days, i.fence_days, i.min_order_qty, i.order_multiple, i.supply_type, i.track_lot, i.no_promotion
        from items i left join item_groups g on g.id = i.group_id left join partners sp on sp.id = i.supplier_id
        where i.company_id = @company_id order by i.code
        """, ValidateItem);

    /// <summary>Khai báo danh mục dùng chung cho màn nhập tay và nhập Excel.</summary>
    internal static readonly CrudSpec WarehouseSpec = new CrudSpec("/warehouses", "warehouses", "kho",
        [
            new("code", "Mã kho", Required: true, MaxLength: 30),
            new("name", "Tên kho", Required: true, MaxLength: 200),
            new("address", "Địa chỉ", MaxLength: 500),
            new("keeper", "Thủ kho", MaxLength: 150),
            new("inventory_account", "TK kho riêng (hàng gửi bán 157…)", MaxLength: 20),
            new("partner_id", "Đối tượng (đại lý nhận bán / bên gia công)", FieldType.Int),
            new("require_bin", "Bắt buộc ghi vị trí", FieldType.Bool),
            new("is_subcontract", "Kho tại bên gia công", FieldType.Bool),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select w.id, w.code, w.name, w.address, w.keeper, w.is_active, w.inventory_account, w.partner_id, p.code as partner_code, p.name as partner_name,
               w.require_bin, (select count(*) from warehouse_bins b where b.warehouse_id = w.id)::int as bin_count, w.is_subcontract, w.is_transit, w.plant_id, pl.code as plant_code
        from warehouses w left join partners p on p.id = w.partner_id left join plants pl on pl.id = w.plant_id where w.company_id = @company_id order by w.code
        """, ValidateWarehouse);

    /// <summary>Khai báo danh mục dùng chung cho màn nhập tay và nhập Excel.</summary>
    internal static readonly CrudSpec ItemGroupSpec = new CrudSpec("/item-groups", "item_groups", "nhóm hàng",
        [
            new("code", "Mã nhóm", Required: true, MaxLength: 30),
            new("name", "Tên nhóm", Required: true, MaxLength: 200),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select g.id, g.code, g.name, g.is_active, (select count(*) from items i where i.group_id = g.id) as item_count
        from item_groups g where g.company_id = @company_id order by g.code
        """);

    private static readonly string[] ItemTypes = ["goods", "material", "finished", "tool", "service"];

    public static void Map(RouteGroupBuilder api)
    {
        MapCatalogs(api.MapGroup("").RequireAuthorization().CompanyScope());
        MapVouchers(api.MapGroup("/trade-vouchers").RequireAuthorization().CompanyScope());
        MapOrders(api.MapGroup("/orders").RequireAuthorization().CompanyScope());
        MapInventory(api.MapGroup("/inventory").RequireAuthorization().CompanyScope());
    }

    // ================================================================ danh mục

    private static void MapCatalogs(RouteGroupBuilder g)
    {
        SimpleCrud.Map(g, ItemGroupSpec, Perm.CatView, Perm.CatEdit);

        SimpleCrud.Map(g, WarehouseSpec,
        Perm.CatView, Perm.CatEdit);

        SimpleCrud.Map(g, ItemSpec, Perm.CatView, Perm.CatEdit);

        // ---- Tồn kho đầu kỳ ----
        g.MapGet("/item-openings", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select o.id, o.item_id, i.code as item_code, i.name as item_name, i.unit, o.warehouse_id, w.code as warehouse_code,
                       w.name as warehouse_name, o.lot_no, o.lot_date, o.expiry_date, i.track_expiry, o.quantity, o.value,
                       i.track_serial, (select count(*) from opening_serials x where x.opening_id = o.id)::int as serial_count,
                       case when o.quantity > 0 then round(o.value / o.quantity, 2) else 0 end as unit_cost,
                       coalesce(nullif(trim(w.inventory_account), ''), nullif(trim(i.inventory_account), ''), case i.item_type when 'material' then '152' when 'tool' then '153' when 'finished' then '155' else '1561' end) as account
                from item_openings o join items i on i.id = o.item_id join warehouses w on w.id = o.warehouse_id
                where o.company_id = @companyId order by w.code, i.code, o.lot_date nulls first, o.lot_no nulls first
                """, new { companyId });
            // Đối chiếu giá trị tồn kho đầu kỳ với số dư đầu kỳ của TK hàng trên sổ.
            var check = await conn.QueryAsync("""
                with s as (
                    select coalesce(nullif(trim(w.inventory_account), ''), nullif(trim(i.inventory_account), ''), case i.item_type when 'material' then '152' when 'tool' then '153' when 'finished' then '155' else '1561' end) as account, sum(o.value) as stock_value
                    from item_openings o join items i on i.id = o.item_id left join warehouses w on w.id = o.warehouse_id
                    where o.company_id = @companyId group by 1
                ), b as (
                    select account, sum(debit - credit) as gl_value from opening_balances
                    where company_id = @companyId and (account like '15%') group by account
                )
                select coalesce(s.account, b.account) as account, a.name as account_name,
                       coalesce(s.stock_value, 0) as stock_value, coalesce(b.gl_value, 0) as gl_value
                from s full join b on b.account = s.account
                left join accounts a on a.company_id = @companyId and a.code = coalesce(s.account, b.account)
                where coalesce(s.account, b.account) ~ '^(152|153|155|156)'
                order by 1
                """, new { companyId });
            return Results.Ok(new { rows, check });
        }).RequirePerm(Perm.CatView);

        g.MapPost("/item-openings", async (HttpContext ctx, Db db, OpeningStockInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (input.Quantity < 0 || input.Value < 0) throw new ErpException("Số lượng và giá trị không được âm.");
            if (decimal.Round(input.Quantity, 3) != input.Quantity) throw new ErpException("Số lượng tối đa 3 số lẻ.");
            if (decimal.Round(input.Value, 0) != input.Value) throw new ErpException("Giá trị VND không có số lẻ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureStartPeriodOpen(conn, tx, companyId);
            var items = await TradeService.LoadItems(conn, tx, companyId, [input.ItemId]);
            if (!items[input.ItemId].IsStock) throw new ErpException("Dịch vụ không có tồn kho.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)",
                    new { w = input.WarehouseId, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            var lotNo = string.IsNullOrWhiteSpace(input.LotNo) ? null : input.LotNo.Trim();
            if (lotNo is { Length: > 60 }) throw new ErpException("Số lô tối đa 60 ký tự.");
            var lotDate = lotNo is null ? null : input.LotDate?.Date;
            var expiry = input.ExpiryDate?.Date;
            if (items[input.ItemId].TrackExpiry && input.Quantity > 0 && expiry is null)
                throw new ErpException($"{items[input.ItemId].Code} theo dõi hạn dùng — nhập hạn dùng của lô tồn đầu kỳ.");
            // Theo dõi lô (159): tồn đầu kỳ cũng là một lô — để trống thì tự sinh số lô theo mẫu của đơn vị (theo ngày bắt đầu sử dụng).
            if (items[input.ItemId].TrackLot && lotNo is null)
            {
                var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
                lotNo = await LotStore.NextLotNoAsync(conn, tx, companyId, start);
                lotDate = start;
            }
            var existing = await conn.ExecuteScalarAsync<int?>("""
                select id from item_openings where company_id = @companyId and item_id = @ItemId and warehouse_id = @WarehouseId and coalesce(lot_no, '') = coalesce(@lotNo, '')
                """, new { companyId, input.ItemId, input.WarehouseId, lotNo }, tx);
            if (input.CreateOnly && existing is not null)
                throw new ErpException($"Đã có tồn đầu kỳ của {items[input.ItemId].Code} ở kho này{(lotNo is null ? "" : $", lô {lotNo}")} — chọn dòng đó rồi bấm Sửa.", 409);
            if (existing is int ex) await LotStore.EnsureOpeningFreeAsync(conn, tx, companyId, input.ItemId, ex);
            var lotUsed = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(t.quantity), 0) from trade_lines t join item_openings o on o.id = t.source_opening_id
                where o.company_id = @companyId and o.item_id = @ItemId and o.warehouse_id = @WarehouseId
                  and coalesce(o.lot_no, '') = coalesce(@lotNo, '')
                """, new { companyId, input.ItemId, input.WarehouseId, lotNo }, tx);
            if (input.Quantity < lotUsed)
                throw new ErpException($"Đã xuất đích danh {lotUsed:#,0.###} từ lô tồn đầu kỳ này — số lượng không được nhỏ hơn.");
            var serialCount = await conn.ExecuteScalarAsync<int>("""
                select count(*)::int from opening_serials x join item_openings o on o.id = x.opening_id
                where o.company_id = @companyId and o.item_id = @ItemId and o.warehouse_id = @WarehouseId and coalesce(o.lot_no, '') = coalesce(@lotNo, '')
                """, new { companyId, input.ItemId, input.WarehouseId, lotNo }, tx);
            if (input.Quantity < serialCount)
                throw new ErpException($"Đã khai {serialCount} serial cho dòng tồn đầu kỳ này — số lượng không được nhỏ hơn (bớt serial trước).");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into item_openings(company_id, item_id, warehouse_id, quantity, value, lot_no, lot_date, expiry_date)
                values (@companyId, @ItemId, @WarehouseId, @Quantity, @Value, @lotNo, @lotDate, @expiry)
                on conflict (company_id, item_id, warehouse_id, (coalesce(lot_no, ''))) do update
                    set quantity = excluded.quantity, value = excluded.value, lot_date = excluded.lot_date, expiry_date = excluded.expiry_date
                returning id
                """, new { companyId, input.ItemId, input.WarehouseId, input.Quantity, input.Value, lotNo, lotDate, expiry }, tx);
            await TradeService.EnsureNoNegativeStock(conn, tx, companyId, [(input.ItemId, input.WarehouseId)]);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "upsert", "item_openings", id,
                $"{input.Quantity} / {input.Value}{(lotNo is null ? "" : $" / lô {lotNo}")}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/item-openings/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureStartPeriodOpen(conn, tx, companyId);
            await OwnRecord.EnsureAsync(conn, tx, "item_openings", id, companyId, "Không tìm thấy dòng tồn đầu kỳ.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from trade_lines where source_opening_id = @id)", new { id }, tx))
                throw new ErpException("Lô tồn đầu kỳ này đã được chọn khi xuất đích danh — hãy bỏ ở các chứng từ xuất trước.");
            var openingItem = await conn.ExecuteScalarAsync<int?>("select item_id from item_openings where id = @id and company_id = @companyId", new { id, companyId }, tx);
            if (openingItem is int oi) await LotStore.EnsureOpeningFreeAsync(conn, tx, companyId, oi, id);
            var openingSerials = (await conn.QueryAsync<long>("select serial_id from opening_serials where opening_id = @id", new { id }, tx)).ToList();
            var pairs = (await conn.QueryAsync<(int, int)>(
                "delete from item_openings where id = @id and company_id = @companyId returning item_id, warehouse_id", new { id, companyId }, tx)).ToList();
            if (pairs.Count == 0) throw new ErpException("Không tìm thấy dòng tồn đầu kỳ.", 404);
            await TradeService.EnsureNoNegativeStock(conn, tx, companyId, pairs);
            await SerialStore.EnsureAsync(conn, tx, companyId, null, openingSerials);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "item_openings", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    /// <summary>
    /// Kho có TK kho riêng (113): TK chi tiết đầu 15 (151 hàng đi đường, 157 hàng gửi bán…); đơn vị phải tính giá xuất theo từng kho (giá trị hàng ở kho này
    /// khớp TK riêng); đã có phát sinh kho thì không đổi TK được (bút toán cũ đã ghi theo TK cũ). Đại lý phải là đối tượng của đơn vị.
    /// </summary>
    private static async Task ValidateWarehouse(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        var acc = (v["inventory_account"] as string)?.Trim();
        v["inventory_account"] = string.IsNullOrEmpty(acc) ? null : acc;
        if (acc is { Length: > 0 })
        {
            if (!acc.StartsWith("15", StringComparison.Ordinal)) throw new ErpException("TK kho riêng phải là TK hàng tồn kho (đầu 15, vd 157 hàng gửi đi bán).");
            var ok = await conn.QuerySingleOrDefaultAsync<(bool Exists, bool Detail)>("""
                select true, not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code)
                from accounts a where a.company_id = @companyId and a.code = @acc
                """, new { companyId, acc });
            if (!ok.Exists) throw new ErpException($"TK {acc} không có trong hệ thống tài khoản.");
            if (!ok.Detail) throw new ErpException($"TK {acc} có TK chi tiết — hãy chọn TK chi tiết.");
            if (!await conn.ExecuteScalarAsync<bool>("select cost_by_warehouse from companies where id = @companyId", new { companyId }))
                throw new ErpException("Kho có TK kho riêng cần bật \"Tính giá xuất theo từng kho\" ở thông tin đơn vị — để giá trị hàng ở kho này khớp TK riêng.");
        }
        if (v.TryGetValue("id", out var tv) && tv is int tid && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @tid and is_transit)", new { tid }))
            throw new ErpException("Kho hàng đi đường do phần mềm lập cho lệnh điều chuyển, không sửa.");
        if (v.TryGetValue("id", out var idv) && idv is int id)
        {
            var old = await conn.ExecuteScalarAsync<string?>("select nullif(trim(inventory_account), '') from warehouses where id = @id and company_id = @companyId", new { id, companyId });
            if (old != (string.IsNullOrEmpty(acc) ? null : acc) && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from stock_entries where warehouse_id = @id) or exists(select 1 from item_openings where warehouse_id = @id)", new { id }))
                throw new ErpException("Kho đã có phát sinh / tồn đầu kỳ — không đổi TK kho riêng được (bút toán cũ đã ghi theo TK cũ). Hãy lập kho mới.");
        }
        if (v["partner_id"] is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }))
            throw new ErpException("Đối tượng của kho không thuộc đơn vị đang làm việc.");
        // Kho tại bên gia công (161): gắn đúng bên gia công (nhà cung cấp); lệnh gia công đã dùng kho thì không bỏ cờ / đổi bên gia công.
        v["is_subcontract"] ??= false;
        if (v["is_subcontract"] is true)
        {
            if (v["partner_id"] is not int sp) throw new ErpException("Kho tại bên gia công phải chọn đối tượng là bên nhận gia công.");
            if (!await conn.ExecuteScalarAsync<bool>("select is_supplier from partners where id = @sp", new { sp }))
                throw new ErpException("Bên gia công của kho phải là nhà cung cấp.");
        }
        if (v.TryGetValue("id", out var widv) && widv is int wid && await conn.ExecuteScalarAsync<string?>("""
                select order_no from subcontract_orders where warehouse_id = @wid and (not @sub or partner_id is distinct from @p) limit 1
                """, new { wid, sub = v["is_subcontract"] is true, p = v["partner_id"] as int? }) is { } sno)
            throw new ErpException($"Kho đang dùng cho lệnh gia công {sno} — không bỏ đánh dấu kho tại bên gia công / đổi bên gia công được.");
    }

    private static async Task ValidateItem(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        var type = (string)v["item_type"]!;
        if (!ItemTypes.Contains(type)) throw new ErpException("Loại mặt hàng không hợp lệ.");
        if (v["vat_rate"] is decimal r && (r < 0 || r > 100)) throw new ErpException("Thuế suất phải từ 0 đến 100%.");
        if (v["excise_rate"] is decimal xr && (xr < 0 || xr > 999 || decimal.Round(xr, 2) != xr)) throw new ErpException("Thuế suất TTĐB phải từ 0 đến 999%, tối đa 2 số lẻ.");
        var method = v["cost_method"] as string ?? "average";
        if (method is not ("average" or "fifo" or "specific"))
            throw new ErpException("Tính giá xuất phải là bình quân, nhập trước xuất trước hoặc đích danh.");
        v["cost_method"] = type == "service" ? "average" : method;
        if (type == "service") v["track_expiry"] = false;
        // Hàng không được khuyến mại (312): không đánh dấu khi còn chương trình khuyến mại chưa hết hạn khai cho mặt hàng (hàng mua / hàng tặng).
        if (v.GetValueOrDefault("no_promotion") is null) v["no_promotion"] = false;
        if ((bool)v["no_promotion"]! && v.TryGetValue("id", out var npv) && npv is int npItem
            && await conn.ExecuteScalarAsync<string?>("""
                select string_agg(code, ', ' order by code) from promotions
                where company_id = @companyId and is_active and valid_to >= current_date and (item_id = @npItem or gift_item_id = @npItem)
                """, new { companyId, npItem }) is { } npc)
            throw new ErpException($"Mặt hàng đang có trong chương trình khuyến mại chưa hết hạn ({npc}) — kết thúc / bỏ áp dụng chương trình trước khi đánh dấu không được khuyến mại.");
        // Đổi sang đích danh khi đã xuất không chỉ ra lô: tính lại giá xuất không biết lấy giá lô nào → cả đơn vị không tính giá được.
        if ((string)v["cost_method"]! == "specific" && v.TryGetValue("id", out var cmv) && cmv is int cmItem
            && await conn.ExecuteScalarAsync<string?>("select cost_method from items where id = @cmItem and company_id = @companyId", new { cmItem, companyId }) is { } oldMethod
            && oldMethod != "specific"
            && await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_type || ' ' || v.voucher_no from trade_lines t join vouchers v on v.id = t.voucher_id
                where t.item_id = @cmItem and v.status = 'posted' and v.voucher_type = any(@types) and not v.price_only
                  and t.source_line_id is null and t.source_opening_id is null and t.delivery_line_id is null
                order by v.posting_date, v.id limit 1
                """, new { cmItem, types = (string[])[.. TradeTypes.ConsumeTypes, "CK"] }) is { } noLot)
            throw new ErpException($"Mặt hàng đã xuất / chuyển kho không chọn lô (chứng từ {noLot}) — không đổi sang giá đích danh được. Hãy lập mã hàng mới tính giá đích danh.");
        // Serial, bảo hành (144): dịch vụ không theo dõi serial; bật theo dõi khi mặt hàng đã có phát sinh kho thì hàng đang tồn không có serial → không bán được.
        if (type == "service") v["track_serial"] = false;
        // Kiểm tra chất lượng khi nhập (158): chỉ hàng tồn kho; bật / tắt áp cho phiếu nhập ghi sổ từ nay.
        if (type == "service" || v["qc_required"] is null) v["qc_required"] = false;
        if (type == "service" || v["qc_delivery"] is null) v["qc_delivery"] = false;
        // Theo dõi lô (159): chỉ hàng tồn kho; bật / tắt khi mặt hàng chưa có phát sinh kho (phiếu xuất cũ không chỉ ra lô, lô nhập cũ không có số lô).
        if (type == "service" || v["track_lot"] is null) v["track_lot"] = false;
        {
            var lotOn = v["track_lot"] is true;
            var lotItem = v.TryGetValue("id", out var lidv) && lidv is int li ? li : (int?)null;
            var wasLot = lotItem is int was0
                ? await conn.ExecuteScalarAsync<bool?>("select track_lot from items where id = @was0 and company_id = @companyId", new { was0, companyId })
                : null;
            if (wasLot is bool was && was != lotOn && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from stock_entries where item_id = @lotItem) or exists(select 1 from item_openings where item_id = @lotItem and quantity <> 0)
                    """, new { lotItem }))
                throw new ErpException(lotOn
                    ? "Mặt hàng đã có phát sinh nhập / xuất kho — hàng đang tồn chưa có số lô, phiếu xuất cũ không chỉ ra lô. Hãy lập mã hàng mới để theo dõi lô."
                    : "Mặt hàng theo dõi lô đã có phát sinh kho — không tắt được (mất dấu truy xuất lô của hàng đã nhập / xuất).");
        }
        v["warranty_months"] ??= 0;
        if (v["warranty_months"] is int wm && (wm < 0 || wm > 240)) throw new ErpException("Bảo hành từ 0 đến 240 tháng.");
        if (v["track_serial"] is true && v.TryGetValue("id", out var sidv) && sidv is int itemId
            && !await conn.ExecuteScalarAsync<bool>("select track_serial from items where id = @itemId and company_id = @companyId", new { itemId, companyId })
            && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stock_entries where item_id = @itemId)", new { itemId }))
            throw new ErpException("Mặt hàng đã có phát sinh nhập / xuất kho — hàng đang tồn không có serial. Hãy lập mã hàng mới để theo dõi serial.");
        if (v["track_serial"] is false && v.TryGetValue("id", out var offv) && offv is int offItem
            && await conn.ExecuteScalarAsync<bool>("select track_serial from items where id = @offItem and company_id = @companyId", new { offItem, companyId })
            && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from stock_entries where item_id = @offItem)
                    or exists(select 1 from opening_serials x join item_openings o on o.id = x.opening_id where o.item_id = @offItem)
                """, new { offItem }))
            throw new ErpException("Mặt hàng theo dõi serial đã có phát sinh kho hoặc đã khai serial đầu kỳ — không tắt được (mất dấu serial đang tồn, đã bán, bảo hành).");
        // Thông số hoạch định nhu cầu vật tư (147).
        v["lead_time_days"] ??= 0;
        if (v["lead_time_days"] is int lt && (lt < 0 || lt > 365)) throw new ErpException("Thời gian mua / sản xuất từ 0 đến 365 ngày.");
        if (v["fence_days"] is int fd && (fd < 0 || fd > 365)) throw new ErpException("Số ngày giữ nguyên từ 0 đến 365; để trống là theo đơn vị.");
        foreach (var k in new[] { "min_order_qty", "order_multiple" })
        {
            if (v[k] is decimal mq && (mq < 0 || decimal.Round(mq, 3) != mq)) throw new ErpException("SL đặt tối thiểu, bội số đặt không âm, tối đa 3 số lẻ.");
            v[k] ??= 0m;
        }
        v["supply_type"] = v["supply_type"] as string ?? "auto";
        if (v["supply_type"] is not ("auto" or "buy" or "make")) throw new ErpException("Cách cung ứng phải là tự động, mua hoặc sản xuất.");
        foreach (var k in new[] { "sale_price", "purchase_price", "min_stock", "max_stock" })
        {
            if (v[k] is decimal d && d < 0) throw new ErpException("Giá, tồn tối thiểu, tồn tối đa không được âm.");
            v[k] ??= 0m;
        }
        if ((decimal)v["max_stock"]! > 0 && (decimal)v["max_stock"]! < (decimal)v["min_stock"]!)
            throw new ErpException("Tồn tối đa phải lớn hơn hoặc bằng tồn tối thiểu.");
        if (v["supplier_id"] is int sid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @sid and company_id = @companyId and is_supplier)", new { sid, companyId }))
            throw new ErpException("Nhà cung cấp thường mua phải là đối tượng nhà cung cấp của đơn vị.");
        if (v["group_id"] is int gid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from item_groups where id = @gid and company_id = @companyId)", new { gid, companyId }))
            throw new ErpException("Nhóm hàng không thuộc đơn vị đang làm việc.");
        foreach (var (k, label) in new[] { ("inventory_account", "TK kho"), ("revenue_account", "TK doanh thu"), ("cogs_account", "TK giá vốn"), ("expense_account", "TK chi phí") })
        {
            if (v[k] is not string code) continue;
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @code and a.is_active
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, code });
            if (!ok) throw new ErpException($"{label} {code} không có hoặc không phải tài khoản chi tiết.");
        }
        if (type == "service" && v.TryGetValue("id", out var idObj) && idObj is int id && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from stock_entries where item_id = @id) or exists(select 1 from item_openings where item_id = @id)
                """, new { id }))
            throw new ErpException("Mặt hàng đã có tồn kho/phát sinh nhập xuất, không chuyển thành dịch vụ được.");
    }

    /// <summary>Mã mặt hàng tự sinh (tiền tố + 5 chữ số): bắt đầu từ số mặt hàng hiện có + 1, bỏ qua mã đã dùng (đã xoá bớt mặt hàng, mã gõ tay).</summary>
    internal static async Task<string> NextItemCodeAsync(IDbConnection conn, IDbTransaction tx, int companyId, string prefix)
        => await conn.ExecuteScalarAsync<string?>("""
            with c as (select count(*) as n from items where company_id = @companyId)
            select x.code from c, lateral (select @prefix || case when k < 100000 then lpad(k::text, 5, '0') else k::text end as code
                                           from generate_series(c.n + 1, 2 * c.n + 2) k) x
            where not exists (select 1 from items i where i.company_id = @companyId and i.code = x.code) limit 1
            """, new { companyId, prefix }, tx) ?? throw new ErpException("Không sinh được mã mặt hàng.");

    private static async Task EnsureStartPeriodOpen(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, start);
    }

    // ================================================================ chứng từ hàng hoá

    private static void MapVouchers(RouteGroupBuilder g)
    {
        g.MapGet("/types", () => Results.Ok(TradeTypes.All.Select(t => new
        {
            code = t.Code, name = t.Name, kind = t.Kind.ToString(), move = t.Move.ToString(), header_default = t.HeaderDefault,
            has_price = t.HasPrice, has_vat = t.HasVat, allow_service = t.AllowService,
        }))).ScopeAware();

        g.MapGet("", async (HttpContext ctx, Db db, string? type, DateTime? from, DateTime? to, string? status, long? focus, bool? priceOnly, bool? delivery) =>
        {
            var types = ParseTypes(type);
            var (fromDate, toDate) = Range(from, to);
            await using var conn = await db.OpenAsync();
            var q = GridQuery.From(ctx.Request);
            var limit = q is null ? 10000 : 300_000;
            var sql = """
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.partner_id, p.code as partner_code,
                       coalesce(v.partner_name, p.name) as partner_name, v.description, v.header_account,
                       v.invoice_series, v.invoice_no, v.invoice_date, v.due_date, o.order_no, v.order_id,
                       -- Cột tiền của danh sách luôn là VND (chứng từ ngoại tệ quy đổi) để cộng dồn được;
                       -- nguyên tệ ở total_amount. Tiền hàng = tổng VND − thuế + chiết khấu cho khớp tổng.
                       -- Hàng nhập khẩu: thuế GTGT nộp hải quan (không trong tổng phải trả người bán) → cột thuế của danh sách = 0.
                       v.total_amount_vnd - fx.vat + fx.disc as total_goods, fx.disc as total_discount, fx.vat as total_vat,
                       v.total_cost, v.total_amount_vnd, v.status,
                       v.currency, v.exchange_rate, v.total_amount, v.price_only, v.invoice_later, v.is_delivery,
                       (v.match_issues is not null and v.payment_released_at is null) as payment_blocked,
                       cu.username as created_by_name, v.created_at,
                       (select string_agg(distinct w.code, ', ') from trade_lines t join warehouses w on w.id = t.warehouse_id where t.voucher_id = v.id) as warehouses,
                       (select count(*) from attachments a where a.voucher_id = v.id)::int as file_count
                from vouchers v
                cross join lateral (
                    select case when v.is_import then 0
                                when v.currency = 'VND' then v.total_vat
                                else coalesce((select sum(t.vat_vnd) from trade_lines t where t.voucher_id = v.id), 0) end as vat,
                           case when v.currency = 'VND' then v.total_discount
                                else round(v.total_discount * v.exchange_rate) end as disc
                ) fx
                left join partners p on p.id = v.partner_id
                left join orders o on o.id = v.order_id
                left join users cu on cu.id = v.created_by
                where v.company_id = @companyId and v.voucher_type = any(@types)
                  and v.voucher_date between @fromDate::date and @toDate::date
                  and (@status::text is null or v.status = @status)
                  and (@priceOnly::bool is null or v.price_only = @priceOnly)
                  and (@delivery::bool is null or v.is_delivery = @delivery)
                """ + DataScopeGuard.VoucherFilter;
            var prm = new { companyId = ctx.CompanyId(), types, fromDate, toDate, status, limit, priceOnly, delivery, scoped = ctx.Scoped(), scopeUser = ctx.UserId() };
            // Lật trang không lọc / sắp xếp / focus (thường gặp nhất): CSDL đếm, cộng tổng và chỉ lấy đúng trang (hoá đơn bán cả năm vài chục nghìn chứng từ).
            if (q is { Sort: null, Filters.Count: 0 } && focus is null)
            {
                var agg = (IDictionary<string, object?>)await conn.QuerySingleAsync($"select count(*)::int as n, coalesce(sum(x.total_goods), 0) as total_goods, coalesce(sum(x.total_discount), 0) as total_discount, coalesce(sum(x.total_vat), 0) as total_vat, coalesce(sum(x.total_cost), 0) as total_cost, coalesce(sum(x.total_amount_vnd), 0) as total_amount_vnd from ({sql}) x", prm);
                var dp = new DynamicParameters(prm);
                dp.Add("off", (long)q.Page * q.Size);
                dp.Add("size", q.Size);
                var pageRows = await conn.QueryAsync(sql + " order by v.voucher_date desc, v.voucher_no desc offset @off limit @size", dp);
                return Results.Ok(new { rows = pageRows, total = (int)agg["n"]!, page = q.Page,
                    totals = new[] { "total_goods", "total_discount", "total_vat", "total_cost", "total_amount_vnd" }.ToDictionary(c => c, c => Convert.ToDecimal(agg[c] ?? 0m)) });
            }
            var rows = await conn.QueryAsync(sql + " order by v.voucher_date desc, v.voucher_no desc limit @limit", prm);
            if (q is null) return RowLimit.Ok(ctx, rows, limit);
            // Lọc / sắp xếp / focus: như lưới web trên cả tập (giới hạn 300.000 dòng).
            var list = rows.Cast<IDictionary<string, object?>>().ToList();
            if (list.Count >= limit) ctx.Response.Headers[RowLimit.Header] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var pg = q.Apply(list, GridQuery.DictColumns(list, ["total_goods", "total_discount", "total_vat", "total_cost", "total_amount_vnd"],
                ["voucher_date", "posting_date", "invoice_date", "due_date", "created_at"], ["exchange_rate", "total_amount", "file_count"],
                new Dictionary<string, IReadOnlyDictionary<string, string>> { ["status"] = GridQuery.VoucherStatus }),
                focus is long fid ? r => Convert.ToInt64(r["id"], System.Globalization.CultureInfo.InvariantCulture) == fid : null);
            return Results.Ok(new { rows = pg.Rows, total = pg.Total, totals = pg.Totals, page = pg.Page });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select v.*, p.code as partner_code, p.tax_code as partner_tax_code, o.order_no,
                       (select c.claim_no from warranty_claims c where c.id = v.service_ticket_id) as service_ticket_no,
                       cu.full_name as created_by_name, pu.full_name as posted_by_name,
                       (select r.full_name from users r where r.id = v.payment_released_by) as payment_released_by_name
                from vouchers v
                left join partners p on p.id = v.partner_id
                left join orders o on o.id = v.order_id
                left join users cu on cu.id = v.created_by
                left join users pu on pu.id = v.posted_by
                where v.id = @id and v.company_id = @companyId and v.voucher_type = any(@types)
                """, new { id, companyId, types = TradeTypes.All.Select(t => t.Code).ToArray() })
                ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            await DataScopeGuard.VoucherAsync(ctx, conn, id);
            var lines = await conn.QueryAsync("""
                select t.id, t.line_no, t.item_id, i.code as item_code, i.name as item_name, i.unit, i.item_type,
                       t.warehouse_id, w.code as warehouse_code, t.to_warehouse_id, w2.code as to_warehouse_code,
                       t.description, t.quantity, t.unit_price, t.amount, t.discount_rate, t.discount_amount, t.vat_rate, t.vat_amount,
                       t.unit_cost, t.cost_amount, t.account, t.job_id, j.code as job_code, t.order_line_id,
                       t.stat_code_id, (select sc.code from stat_codes sc where sc.id = t.stat_code_id) as stat_code_code,
                       t.expense_item_id, (select ei.code from expense_items ei where ei.id = t.expense_item_id) as expense_item_code,
                       t.uom, t.uom_factor, t.uom_qty, t.uom_price, t.delivery_line_id,
                       t.bin_id, (select b.code from warehouse_bins b where b.id = t.bin_id) as bin_code,
                       t.to_bin_id, (select b.code from warehouse_bins b where b.id = t.to_bin_id) as to_bin_code,
                       (select dv.voucher_no from trade_lines dl join vouchers dv on dv.id = dl.voucher_id where dl.id = t.delivery_line_id) as delivery_voucher_no,
                       t.net_vnd, t.vat_vnd, t.extra_cost, t.sold_qty, t.returned_qty, t.expensed_cost, i.cost_method, t.source_line_id, t.source_opening_id,
                       t.lot_no, t.expiry_date, i.track_expiry, i.track_serial,
                       array(select s.serial_no from trade_line_serials m join serials s on s.id = m.serial_id where m.trade_line_id = t.id order by s.serial_no) as serials,
                       t.promotion_id, (select pr.code from promotions pr where pr.id = t.promotion_id) as promotion_code,
                       coalesce(st.expiry_date, (select so.expiry_date from item_openings so where so.id = t.source_opening_id)) as source_expiry_date,
                       t.customs_value, t.import_rate, t.import_tax, t.excise_rate, t.excise_tax, t.env_tax, t.import_vat, t.export_rate, t.export_tax,
                       sv.voucher_no as source_voucher_no, sv.voucher_type as source_voucher_type, st.quantity as source_quantity,
                       case when t.source_opening_id is not null then 'Tồn đầu kỳ' ||
                           coalesce((select ' — lô ' || so.lot_no from item_openings so where so.id = t.source_opening_id), '') end as source_opening_label
                from trade_lines t
                join items i on i.id = t.item_id
                left join trade_lines st on st.id = t.source_line_id
                left join vouchers sv on sv.id = st.voucher_id
                left join warehouses w on w.id = t.warehouse_id
                left join warehouses w2 on w2.id = t.to_warehouse_id
                left join jobs j on j.id = t.job_id
                where t.voucher_id = @id order by t.line_no
                """, new { id });
            var postings = await conn.QueryAsync("""
                select l.line_no, l.debit_account, da.name as debit_account_name, l.credit_account, ca.name as credit_account_name,
                       l.amount_vnd as amount, l.description, p.code as partner_code, j.code as job_code
                from voucher_lines l
                join vouchers v on v.id = l.voucher_id
                left join accounts da on da.company_id = v.company_id and da.code = l.debit_account
                left join accounts ca on ca.company_id = v.company_id and ca.code = l.credit_account
                left join partners p on p.id = l.partner_id
                left join jobs j on j.id = l.job_id
                where l.voucher_id = @id order by l.line_no
                """, new { id });
            var costs = await conn.QueryAsync("""
                select c.line_no, c.description, c.account, c.partner_id, p.code as partner_code, p.name as partner_name, c.amount,
                       c.vat_rate, c.vat_amount, c.amount_fc, c.vat_amount_fc
                from trade_costs c left join partners p on p.id = c.partner_id
                where c.voucher_id = @id order by c.line_no
                """, new { id });
            return Results.Ok(new { header, lines, postings, costs });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Dòng có thể chọn làm dòng nguồn: hàng trả lại (TL ← HD, TM ← MH, cùng đối tượng, còn số lượng chưa trả)
        // hoặc chi phí mua về sau (CP ← dòng hàng của MH / NK đã ghi sổ). Trả lại hàng mua: thêm available = số còn trả lại được
        // tại ngày ghi sổ của phiếu (date; mặc định đến ngày) theo giá nhập thực tế — hàng nhập trước xuất trước / đích danh đã xuất
        // khỏi lô thì không trả theo dòng gốc được nữa (cùng quy tắc lúc lưu).
        g.MapGet("/source-lines", async (HttpContext ctx, Db db, string type, int? partnerId, DateTime? from, DateTime? to, long? voucherId, DateTime? date) =>
        {
            var def = TradeTypes.Get(type);
            var srcTypes = TradeTypes.SourceTypes(def.Kind);
            if (srcTypes.Length == 0) throw new ErpException("Loại chứng từ này không lấy dòng từ chứng từ khác.");
            var isCost = def.Kind == TradeKind.PurchaseCost;
            if (!isCost && partnerId is null) throw new ErpException(def.Kind == TradeKind.SaleReturn ? "Hãy chọn khách hàng trước." : "Hãy chọn nhà cung cấp trước.");
            var (fromDate, toDate) = Range(from, to);
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select t.id as source_line_id, v.id as voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.invoice_no,
                       v.partner_id, coalesce(v.partner_name, p.name) as partner_name, v.currency, v.exchange_rate,
                       t.item_id, i.code as item_code, i.name as item_name, i.unit, i.item_type, t.warehouse_id, w.code as warehouse_code,
                       t.quantity, t.unit_price, t.discount_rate, t.discount_amount, t.vat_rate, t.account, t.job_id,
                       t.unit_cost, t.cost_amount,
                       t.quantity - coalesce(u.used, 0) as remaining
                from trade_lines t
                join vouchers v on v.id = t.voucher_id
                join items i on i.id = t.item_id
                left join partners p on p.id = v.partner_id
                left join warehouses w on w.id = t.warehouse_id
                left join lateral (
                    select sum(r.quantity) as used from trade_lines r join vouchers rv on rv.id = r.voucher_id
                    where r.source_line_id = t.id and rv.voucher_type = @type and r.voucher_id <> coalesce(@voucherId, 0)
                ) u on true
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = any(@srcTypes)
                  and v.posting_date between @fromDate::date and @toDate::date
                  and (@partnerId::int is null or v.partner_id = @partnerId)
                  and (not @isCost or i.item_type <> 'service')
                  and (@isCost or t.quantity - coalesce(u.used, 0) > 0)
                  and (not @scoped or voucher_in_user_scope(v.id, @scopeUser))
                order by v.voucher_date desc, v.voucher_no desc, t.line_no
                limit 2000
                """, new { companyId = ctx.CompanyId(), type = def.Code, srcTypes, fromDate, toDate, partnerId, voucherId, isCost, scoped = ctx.Scoped(), scopeUser = ctx.UserId() }))
                .Select(r => (IDictionary<string, object?>)r).ToList();
            if (def.Kind != TradeKind.PurchaseReturn || rows.Count == 0) return RowLimit.Ok(ctx, rows, 2000);
            await using var tx = await conn.BeginTransactionAsync();
            var ret = await TradeService.ReturnableAsync(conn, tx, ctx.CompanyId(), rows.Select(r => (long)r["source_line_id"]!).ToArray(),
                (date ?? toDate).Date, voucherId);
            foreach (var r in rows)
            {
                var remaining = (decimal)r["remaining"]!;
                r["available"] = Math.Max(0, ret.TryGetValue((long)r["source_line_id"]!, out var a) ? Math.Min(remaining, a) : remaining);
            }
            return RowLimit.Ok(ctx, rows, 2000);
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/next-number", async (HttpContext ctx, TradeService svc, string type, DateTime? date)
            => Results.Ok(new { voucher_no = await svc.PeekNextNumberAsync(ctx.CompanyId(), type, (date ?? DateTime.Today).Date) }))
            .RequirePerm(Perm.VoucherView).ScopeAware();

        // Lưu có ghi sổ mà chứng từ cần duyệt: quy trình bật tự gửi duyệt (116) → lưu nháp + gửi duyệt, trả approval.
        g.MapPost("", async (HttpContext ctx, Db db, TradeService svc, ILoggerFactory logs, TradeInput input) =>
        {
            RequirePostPerm(ctx, input.Post);
            DataScopeGuard.Input(ctx, input);
            var r = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, ctx.CompanyId(), ctx.UserId(), input.Post,
                post => svc.SaveAsync(ctx.CompanyId(), ctx.UserId(), null, input with { Post = post }, CreditCheck(ctx, input), enforceBins: true, PromoOk(ctx, input.PromoOverride)),
                id => svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, true, CreditCheck(ctx, input)), logs.CreateLogger("Approval"));
            return Results.Ok(new { id = r.Id, approval = r.RequestId is null ? null : new { request_id = r.RequestId, status = r.Status, posted = r.Posted, message = r.Message } });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPut("/{id:long}", async (HttpContext ctx, Db db, TradeService svc, ILoggerFactory logs, long id, TradeInput input) =>
        {
            RequirePostPerm(ctx, input.Post);
            DataScopeGuard.Input(ctx, input);
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            var r = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, ctx.CompanyId(), ctx.UserId(), input.Post,
                post => svc.SaveAsync(ctx.CompanyId(), ctx.UserId(), id, input with { Post = post }, CreditCheck(ctx, input), enforceBins: true, PromoOk(ctx, input.PromoOverride)),
                vid => svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), vid, true, CreditCheck(ctx, input)), logs.CreateLogger("Approval"));
            return Results.Ok(new { id = r.Id, approval = r.RequestId is null ? null : new { request_id = r.RequestId, status = r.Status, posted = r.Posted, message = r.Message } });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapDelete("/{id:long}", async (HttpContext ctx, Db db, TradeService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            await svc.DeleteAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPost("/{id:long}/post", async (HttpContext ctx, Db db, TradeService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            // Ghi sổ từ lưới: hoá đơn bán (HD) kiểm hạn mức nợ (không có tuỳ chọn duyệt vượt ở đây — mở chứng từ để duyệt vượt).
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, true,
                (c, t, vid) => CreditEndpoints.EnforceInvoiceAsync(c, t, ctx.CompanyId(), ctx.UserId(), ctx.User.HasPerm(Perm.CreditOverride), false, vid));
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost).ScopeAware();

        g.MapPost("/{id:long}/unpost", async (HttpContext ctx, Db db, TradeService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, false);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost).ScopeAware();

        // Bảng kê chi tiết dòng hàng (bảng kê hoá đơn bán ra / mua vào, sổ chi tiết bán hàng).
        g.MapGet("/lines", async (HttpContext ctx, Db db, string? type, DateTime? from, DateTime? to, bool? postedOnly) =>
        {
            var types = ParseTypes(type);
            var (fromDate, toDate) = Range(from, to);
            await using var conn = await db.OpenAsync();
            return RowLimit.Ok(ctx, await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.invoice_series, v.invoice_no,
                       v.invoice_date, v.partner_id, p.code as partner_code, coalesce(v.partner_name, p.name) as partner_name,
                       p.tax_code as partner_tax_code, v.status,
                       t.line_no, t.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name,
                       w.code as warehouse_code, case when v.price_only then 0 else t.quantity end as quantity,
                       -- Chứng từ ngoại tệ: đơn giá, tiền hàng, chiết khấu quy ra VND (tiền hàng − chiết khấu = giá trị ghi sổ); số nguyên tệ ở cột riêng.
                       case when v.currency = 'VND' then t.unit_price else round(t.unit_price * v.exchange_rate, 2) end as unit_price,
                       case when v.currency = 'VND' then t.amount else t.net_vnd + round(t.discount_amount * v.exchange_rate, 0) end as amount,
                       case when v.currency = 'VND' then t.discount_amount else round(t.discount_amount * v.exchange_rate, 0) end as discount_amount,
                       case when v.currency <> 'VND' then t.unit_price end as unit_price_fc, case when v.currency <> 'VND' then t.amount - t.discount_amount end as net_fc,
                       v.currency, v.exchange_rate, v.price_only,
                       -- Hàng nhập khẩu: thuế GTGT nộp hải quan tách cột riêng — Thuế GTGT + Giá trị = Tổng thanh toán cho người bán.
                       t.net_vnd as net_amount, t.vat_rate, case when v.is_import then 0 else t.vat_vnd end as vat_amount,
                       case when v.is_import then t.vat_vnd else 0 end as import_vat,
                       t.net_vnd + case when v.is_import then 0 else t.vat_vnd end as total_amount,
                       -- Chứng từ chỉ giảm giá (114): không giá vốn — giảm thẳng lãi gộp.
                       case when v.price_only then 0 else t.cost_amount end as cost_amount, t.extra_cost,
                       case when v.voucher_type in ('HD','TL') then t.net_vnd - t.excise_tax - t.export_tax - case when v.price_only then 0 else t.cost_amount end end as gross_profit,
                       case when v.voucher_type in ('HD','TL') then t.excise_tax end as excise_tax,
                       case when v.voucher_type in ('HD','TL') then t.export_tax end as export_tax,
                       v.salesperson_id, sp.code as salesperson_code, sp.name as salesperson_name,
                       od.id as order_id, od.order_no, od.order_date
                from trade_lines t
                join vouchers v on v.id = t.voucher_id
                left join partners sp on sp.id = v.salesperson_id
                -- Đơn đặt hàng của dòng: dòng đơn → đơn của chứng từ; hàng trả lại theo dòng hoá đơn gốc (lãi lỗ theo đơn hàng).
                left join order_lines ol on ol.id = t.order_line_id
                left join trade_lines st on st.id = t.source_line_id
                left join vouchers sv on sv.id = st.voucher_id
                left join order_lines sol on sol.id = st.order_line_id
                left join orders od on od.id = coalesce(ol.order_id, v.order_id, sol.order_id, sv.order_id)
                join items i on i.id = t.item_id
                left join item_groups g on g.id = i.group_id
                left join partners p on p.id = v.partner_id
                left join warehouses w on w.id = t.warehouse_id
                where v.company_id = @companyId and v.voucher_type = any(@types)
                  and v.voucher_date between @fromDate::date and @toDate::date
                  and (not @postedOnly or v.status = 'posted')
                order by v.voucher_date, v.voucher_no, t.line_no
                limit 50000
                """, new { companyId = ctx.CompanyId(), types, fromDate, toDate, postedOnly = postedOnly ?? true }), 50000);
        }).RequirePerm(Perm.ReportView);
    }

    private static void RequirePostPerm(HttpContext ctx, bool post)
    {
        if (post && !ctx.User.HasPerm(Perm.VoucherPost))
            throw new ErpException("Bạn không có quyền ghi sổ chứng từ. Hãy lưu nháp.", 403);
    }

    private static string[] ParseTypes(string? type)
    {
        var all = TradeTypes.All.Select(t => t.Code).ToArray();
        if (string.IsNullOrWhiteSpace(type)) return all;
        return type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToUpperInvariant()).Where(all.Contains).ToArray();
    }

    private static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to)
    {
        var toDate = (to ?? DateTime.Today).Date;
        return ((from ?? new DateTime(toDate.Year, 1, 1)).Date, toDate);
    }

    // ================================================================ đơn hàng

    private static readonly TradeTypeDef OrderPricing = new("SO", "Đơn hàng", TradeKind.Sale, StockMove.None, "", true, true, true);

    private static void MapOrders(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db, string kind, DateTime? from, DateTime? to, string? status, int? partnerId) =>
        {
            var (fromDate, toDate) = Range(from, to);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                select o.id, o.kind, o.order_no, o.order_date, o.delivery_date, o.partner_id, p.code as partner_code, p.name as partner_name,
                       o.description, o.status, o.auto_done, o.total_goods, o.total_discount, o.total_vat, o.total_amount, o.currency, o.exchange_rate,
                       coalesce(q.ordered, 0) as ordered_qty, coalesce(q.invoiced, 0) as invoiced_qty, coalesce(q.draft_invoiced, 0) as draft_invoiced_qty,
                       coalesce(q.delivered, 0) as delivered_qty, coalesce(q.draft_delivered, 0) as draft_delivered_qty,
                       (select string_agg(v.voucher_no, ', ' order by v.voucher_no) from vouchers v where v.order_id = o.id) as vouchers,
                       o.valid_until, o.salesperson_id, sp.code as salesperson_code, sp.name as salesperson_name,
                       src.order_no as source_order_no, (select d.order_no from orders d where d.source_order_id = o.id) as converted_order_no,
                       (select count(*) from attachments a where a.order_id = o.id)::int as file_count,
                       o.emailed_at, o.emailed_to, o.job_id, jb.code as job_code, jb.name as job_name,
                       o.request_id, rq.order_no as request_no, coalesce(q.purchased, 0) as purchased_qty,
                       (select count(*) from orders x where x.request_id = o.id and x.kind = 'RQ')::int as quote_count, (select count(*) from quote_requests x where x.request_id = o.id)::int as asked_count,
                       (select string_agg(x.order_no, ', ' order by x.order_no) from orders x where x.request_id = o.id and x.kind = 'PO') as purchase_orders
                from orders o
                join partners p on p.id = o.partner_id
                left join orders rq on rq.id = o.request_id
                left join jobs jb on jb.id = o.job_id
                left join partners sp on sp.id = o.salesperson_id
                left join orders src on src.id = o.source_order_id
                left join lateral (
                    -- Đã lập hoá đơn: dòng của chứng từ đã ghi sổ không phải phiếu giao (hoá đơn nháp không tính — riêng draft_invoiced);
                    -- đã giao: dòng chứng từ đã ghi sổ trừ dòng hoá đơn lập từ phiếu giao (141); chứng từ nháp không tính — riêng draft_delivered.
                    select sum(ol.quantity) as ordered,
                           sum((select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                                where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted')) as invoiced,
                           sum((select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                                where t.order_line_id = ol.id and not v.is_delivery and v.status <> 'posted')) as draft_invoiced,
                           sum((select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                                where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted')) as delivered,
                           sum((select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                                where t.order_line_id = ol.id and t.delivery_line_id is null and v.status <> 'posted')) as draft_delivered,
                           -- Đề nghị mua (142): đã đặt mua = dòng đơn mua (chưa huỷ) theo dòng đề nghị.
                           sum((select coalesce(sum(x.quantity), 0) from order_lines x join orders xo on xo.id = x.order_id
                                where x.request_line_id = ol.id and xo.kind = 'PO' and xo.status <> 'cancelled')) as purchased
                    from order_lines ol where ol.order_id = o.id
                ) q on true
                where o.company_id = @companyId and o.kind = @kind and o.order_date between @fromDate::date and @toDate::date
                  and (@status::text is null or o.status = @status) and (@partnerId::int is null or o.partner_id = @partnerId){DataScopeGuard.OrderFilter}
                order by o.order_date desc, o.order_no desc
                """, new { companyId = ctx.CompanyId(), kind = kind.ToUpperInvariant(), fromDate, toDate, status, partnerId, scoped = ctx.Scoped(), scopeUser = ctx.UserId() }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select o.*, p.code as partner_code, p.name as partner_name, p.address as partner_address,
                       src.order_no as source_order_no, (select d.order_no from orders d where d.source_order_id = o.id) as converted_order_no,
                       (select count(*) from attachments a where a.order_id = o.id)::int as file_count,
                       jb.code as job_code, jb.name as job_name, rq.order_no as request_no
                from orders o join partners p on p.id = o.partner_id left join orders src on src.id = o.source_order_id
                left join orders rq on rq.id = o.request_id
                left join jobs jb on jb.id = o.job_id
                where o.id = @id and o.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy đơn hàng.", 404);
            await DataScopeGuard.OrderAsync(ctx, conn, id);
            var lines = await conn.QueryAsync("""
                select ol.*, i.code as item_code, i.name as item_name, i.unit, i.item_type, (select w.code from warehouses w where w.id = ol.warehouse_id) as warehouse_code, (select pr.code from promotions pr where pr.id = ol.promotion_id) as promotion_code,
                       (select sc.code from stat_codes sc where sc.id = ol.stat_code_id) as stat_code_code,
                       (select j.code from jobs j where j.id = ol.job_id) as job_code,
                       (select ei.code from expense_items ei where ei.id = ol.expense_item_id) as expense_item_code,
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted') as invoiced_qty,
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and not v.is_delivery and v.status <> 'posted') as draft_invoiced_qty,
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted') as delivered_qty,
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and t.delivery_line_id is null and v.status <> 'posted') as draft_delivered_qty,
                       (select coalesce(sum(x.quantity), 0) from order_lines x join orders xo on xo.id = x.order_id
                        where x.request_line_id = ol.id and xo.kind = 'PO' and xo.status <> 'cancelled') as purchased_qty,
                       (select count(*) from order_lines x join orders xo on xo.id = x.order_id where x.request_line_id = ol.id and xo.kind = 'RQ')::int as quote_count
                from order_lines ol join items i on i.id = ol.item_id where ol.order_id = @id order by ol.line_no
                """, new { id });
            return Results.Ok(new { header, lines });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/next-number", async (HttpContext ctx, Db db, string kind, DateTime? date) =>
        {
            var k = NormalizeKind(kind);
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var last = await conn.ExecuteScalarAsync<int?>(
                "select last_no from voucher_sequences where company_id = @companyId and voucher_type = @k and period = @p",
                new { companyId = ctx.CompanyId(), k, p = d.ToString("yyMM") }) ?? 0;
            return Results.Ok(new { order_no = VoucherRules.FormatNumber(k, d, last + 1) });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapPost("", async (HttpContext ctx, Db db, OrderInput input) =>
        {
            await DataScopeGuard.OrderInputAsync(ctx, db, null, input);
            return Results.Ok(new { id = await SaveOrder(db, ctx.CompanyId(), ctx.UserId(), null, input, ctx.User.HasPerm(Perm.CreditOverride),
                BudgetOverride.Of(ctx, input.BudgetOverrideReason), PromoOk(ctx, input.PromoOverride)) });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, OrderInput input) =>
        {
            await DataScopeGuard.OrderInputAsync(ctx, db, id, input);
            return Results.Ok(new { id = await SaveOrder(db, ctx.CompanyId(), ctx.UserId(), id, input, ctx.User.HasPerm(Perm.CreditOverride),
                BudgetOverride.Of(ctx, input.BudgetOverrideReason), PromoOk(ctx, input.PromoOverride)) });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPut("/{id:int}/status", async (HttpContext ctx, Db db, int id, OrderStatusInput input) =>
        {
            var status = NormalizeStatus(input.Status);
            await using var conn = await db.OpenAsync();
            await DataScopeGuard.OrderAsync(ctx, conn, id);
            await using var tx = await conn.BeginTransactionAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(string Kind, string Status, int PartnerId, string OrderNo)>(
                "select kind, status, partner_id, order_no from orders where id = @id and company_id = @c for update",
                new { id, c = ctx.CompanyId() }, tx);
            var kind = cur.Kind ?? throw new ErpException("Không tìm thấy đơn hàng.", 404);
            // Kiểm soát ngân sách (165): mở lại / chuyển nháp sang đang thực hiện đề nghị mua, đơn mua làm phát sinh cam kết.
            var gate = kind is "PR" or "PO" ? await BudgetControlService.BeginAsync(conn, tx, ctx.CompanyId()) : null;
            // Ngân sách khuyến mại: mở lại đơn bán đã huỷ thì khuyến mại trên đơn tính lại vào số đã dùng.
            var promoIds = kind == "SO" && cur.Status == "cancelled" && status != "cancelled"
                ? (await conn.QueryAsync<int?>("select promotion_id from order_lines where order_id = @id", new { id }, tx)).ToList() : [];
            var promoGate = await PromotionBudgetGate.BeginAsync(conn, tx, ctx.CompanyId(), promoIds);
            // Đổi tay: không còn là đơn tự hoàn thành (303) — chứng từ sau đó không tự đổi trạng thái đơn này nữa, trừ khi mở lại rồi đủ.
            await conn.ExecuteAsync("update orders set status = @status, auto_done = false, updated_by = @u, updated_at = now() where id = @id", new { status, id, u = ctx.UserId() }, tx);
            // Huỷ / mở lại đơn mua theo đề nghị → đề nghị tính lại đã đặt mua đủ hay chưa (142).
            await RefreshRequestAsync(conn, tx, await conn.ExecuteScalarAsync<int?>("select request_id from orders where id = @id and kind = 'PO'", new { id }, tx));
            if (promoGate is not null)
                await promoGate.EnforceAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), PromoOk(ctx, input.PromoOverride), $"đơn bán {cur.OrderNo}", promoIds.Count);
            // Hạn mức nợ: đơn bán chuyển sang Đang thực hiện (nháp / huỷ / xong → mở) làm tăng nợ dự kiến — kiểm như khi lưu đơn.
            // Chỉ tính phần chưa lập hoá đơn (phần đã lập nằm trong dư nợ 131, cộng cả đơn là tính hai lần).
            if (kind == "SO" && status == "open" && cur.Status != "open")
            {
                var rest = (await CreditEndpoints.OpenOrdersAsync(conn, ctx.CompanyId(), cur.PartnerId, null, id, tx)).GetValueOrDefault(cur.PartnerId);
                await CreditEndpoints.EnforceAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), ctx.User.HasPerm(Perm.CreditOverride), input.CreditOverride,
                    cur.PartnerId, rest, null, $"đơn bán {cur.OrderNo}", id, rest);
            }
            if (gate is not null)
                await gate.EnforceAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), new BudgetDocRef(kind, id), BudgetOverride.Of(ctx, input.BudgetOverrideReason));
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "status", "order", id, status);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await DataScopeGuard.OrderAsync(ctx, conn, id);
            await OwnRecord.EnsureAsync(conn, null, "orders", id, ctx.CompanyId(), "Không tìm thấy đơn hàng.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where order_id = @id)", new { id }))
                throw new ErpException("Đơn đã lập hoá đơn, không xoá được. Hãy chuyển trạng thái Huỷ.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where request_id = @id)", new { id }))
                throw new ErpException("Đề nghị mua hàng đã có báo giá nhà cung cấp / đơn mua, không xoá được. Hãy chuyển trạng thái Huỷ.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from quote_requests where request_id = @id)", new { id }))
                throw new ErpException("Đề nghị mua hàng đã gửi yêu cầu báo giá cho nhà cung cấp, không xoá được. Hãy chuyển trạng thái Huỷ.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where source_order_id = @id and kind = 'PO')", new { id }))
                throw new ErpException("Báo giá nhà cung cấp đã lập đơn mua, không xoá được.", 409);
            var (request, quote) = await conn.QuerySingleOrDefaultAsync<(int?, int?)>(
                "select request_id, source_order_id from orders where id = @id and kind in ('PO', 'SO')", new { id });
            var n = await conn.ExecuteAsync("delete from orders where id = @id and company_id = @c", new { id, c = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy đơn hàng.", 404);
            await RefreshRequestAsync(conn, null, request);
            // Xoá đơn lập từ báo giá (đơn bán ← báo giá, đơn mua ← báo giá NCC) → báo giá chọn lại được.
            if (quote is int q)
                await conn.ExecuteAsync("update orders set status = 'open' where id = @q and kind in ('RQ', 'QT') and status = 'done'", new { q });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "order", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();
    }

    private static string NormalizeKind(string? kind)
    {
        var k = kind?.Trim().ToUpperInvariant();
        return k is "SO" or "PO" or "QT" or "PR" or "RQ" ? k
            : throw new ErpException("Loại đơn phải là SO (đơn bán), PO (đơn mua), QT (báo giá), PR (đề nghị mua hàng) hoặc RQ (báo giá nhà cung cấp).");
    }

    /// <summary>Đề nghị mua hàng (142): đặt mua đủ mọi dòng (đơn mua chưa huỷ) → Hoàn thành, chưa đủ → Đang thực hiện. Nháp / huỷ giữ nguyên.</summary>
    internal static async Task RefreshRequestAsync(IDbConnection conn, IDbTransaction? tx, int? requestId)
    {
        if (requestId is not int rid) return;
        await conn.ExecuteAsync("""
            update orders r set status = case when exists(
                    select 1 from order_lines l where l.order_id = r.id and l.quantity > (
                        select coalesce(sum(x.quantity), 0) from order_lines x join orders xo on xo.id = x.order_id
                        where x.request_line_id = l.id and xo.kind = 'PO' and xo.status <> 'cancelled')) then 'open' else 'done' end
            where r.id = @rid and r.kind = 'PR' and r.status in ('open', 'done')
            """, new { rid }, tx);
    }

    private static string NormalizeStatus(string? status)
    {
        var s = string.IsNullOrWhiteSpace(status) ? "open" : status.Trim().ToLowerInvariant();
        return s is "draft" or "open" or "done" or "cancelled" ? s : throw new ErpException("Trạng thái đơn không hợp lệ.");
    }

    /// <summary>Hạn mức nợ khi ghi sổ hoá đơn bán (chỉ HD đã ghi sổ — CreditEndpoints.EnforceInvoiceAsync tự bỏ qua loại khác).</summary>
    private static Func<Npgsql.NpgsqlConnection, Npgsql.NpgsqlTransaction, long, Task>? CreditCheck(HttpContext ctx, TradeInput input)
        => input.Post && string.Equals(input.VoucherType, "HD", StringComparison.OrdinalIgnoreCase)
            ? (c, t, vid) => CreditEndpoints.EnforceInvoiceAsync(c, t, ctx.CompanyId(), ctx.UserId(), ctx.User.HasPerm(Perm.CreditOverride), input.CreditOverride, vid)
            : null;

    /// <summary>Lưu vượt ngân sách khuyến mại: người dùng đã chọn duyệt vượt và có quyền.</summary>
    private static bool PromoOk(HttpContext ctx, bool requested) => requested && ctx.User.HasPerm(Perm.PromoOverride);

    private static async Task<int> SaveOrder(Db db, int companyId, int userId, int? id, OrderInput input, bool canOverride = false, BudgetOverride? budget = null,
        bool promoOverride = false)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var orderId = await SaveOrderInTx(conn, tx, companyId, userId, id, input, canOverride, budget, promoOverride);
        await tx.CommitAsync();
        return orderId;
    }

    /// <summary>Lưu đơn hàng / báo giá trong giao dịch của bên gọi (không commit).</summary>
    // Kiểm phân hệ ngay ở đây: agent, hoạch định, so sánh báo giá cũng lập đơn qua hàm này.
    internal static async Task<int> SaveOrderInTx(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int userId, int? id,
        OrderInput input, bool canOverride = false, BudgetOverride? budget = null, bool promoOverride = false)
    {
        var kind = NormalizeKind(input.Kind);
        await ModuleEndpoints.EnsureOnAsync(conn, companyId, AppModules.Orders, tx);
        // Kiểm soát ngân sách khi phát sinh (165): cam kết của đề nghị mua / đơn mua trước khi lưu.
        var gate = kind is "PR" or "PO" ? await BudgetControlService.BeginAsync(conn, tx, companyId) : null;
        input = await PurchaseDimensionsAsync(conn, tx, companyId, kind, input);
        var status = NormalizeStatus(input.Status);
        if (input.Lines is null || input.Lines.Count == 0) throw new ErpException("Đơn hàng phải có ít nhất một dòng hàng.");
        if (input.DeliveryDate is DateTime dd && dd.Date < input.OrderDate.Date) throw new ErpException("Ngày giao không được trước ngày đặt.");
        var validUntil = kind is "QT" or "RQ" ? input.ValidUntil?.Date : null;
        if (validUntil is DateTime vu && vu < input.OrderDate.Date) throw new ErpException("Hạn hiệu lực báo giá không được trước ngày báo giá.");
        // Ngân sách khuyến mại: khoá chương trình trước khi ghi, kiểm sau khi ghi dòng đơn.
        var promoGate = kind == "SO" && status != "cancelled" ? await PromotionBudgetGate.BeginAsync(conn, tx, companyId, input.Lines.Select(l => l.PromotionId)) : null;
        var sale = kind is "SO" or "QT";
        var salesperson = sale ? input.SalespersonId : null;
        var contractId = kind is "SO" or "PO" ? input.ContractId : null;
        var requestId = kind is "RQ" or "PO" ? input.RequestId : null;
        var previousContract = id is int pc
            ? await conn.ExecuteScalarAsync<int?>("select contract_id from orders where id = @pc and company_id = @companyId", new { pc, companyId }, tx) : null;
        await ContractEndpoints.EnsureLinkAsync(conn, tx, companyId, contractId, Contracts.KindOfOrder(kind), input.PartnerId, previousContract);
        if (input.SourceOrderId is not null && (kind is not ("SO" or "PO") || id is not null))
            throw new ErpException("Chỉ lập đơn đặt hàng mới từ báo giá, đơn mua hàng mới từ báo giá nhà cung cấp.");

        var currency = string.IsNullOrWhiteSpace(input.Currency) ? "VND" : input.Currency.Trim().ToUpperInvariant();
        if (kind == "PR" && currency != "VND") throw new ErpException("Đề nghị mua hàng lập bằng VND (giá dự kiến); loại tiền theo báo giá nhà cung cấp.");
        var decimals = await conn.ExecuteScalarAsync<int?>("select decimals from currencies where code = @currency", new { currency }, tx)
            ?? throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        var rate = currency == "VND" ? 1m : input.ExchangeRate ?? 0m;
        if (rate <= 0) throw new ErpException("Chưa nhập tỷ giá.");
        if (decimal.Round(rate, 4) != rate) throw new ErpException("Tỷ giá tối đa 4 số lẻ.");
        var items = await TradeService.LoadItems(conn, tx, companyId, input.Lines.Select(l => l.ItemId));
        var lineInputs = await TradeService.ResolveUnitsAsync(conn, tx, companyId, input.Lines.Select(l =>
            new TradeLineInput(l.ItemId, 0, null, l.Description, l.Quantity, l.UnitPrice, l.DiscountRate, l.DiscountAmount, l.VatRate,
                null, null, null, Uom: l.Uom, UomQuantity: l.UomQuantity, UomPrice: l.UomPrice)).ToList(),
            items);
        var lines = lineInputs.Select((l, i) => TradeRules.ComputeLine(OrderPricing, i + 1, l, items[l.ItemId], 0, decimals)).ToList();
        var promoIds = input.Lines.Select(l => l.PromotionId).OfType<int>().Distinct().ToArray();
        if (sale && promoIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from promotions where company_id = @companyId and id = any(@promoIds)", new { companyId, promoIds }, tx) != promoIds.Length)
            throw new ErpException("Chương trình khuyến mại không thuộc đơn vị đang làm việc.");
        var statIds = input.Lines.Select(l => l.StatCodeId).OfType<int>().Distinct().ToArray();
        if (statIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from stat_codes where company_id = @companyId and id = any(@statIds)", new { companyId, statIds }, tx) != statIds.Length)
            throw new ErpException("Mã thống kê không thuộc đơn vị đang làm việc.");
        // Kho nhận (đề nghị mua, đơn mua), kho xuất (đơn bán): chỉ hàng có tồn kho.
        var warehouses = input.Lines.Select(l => kind is "PR" or "PO" or "SO" && items[l.ItemId].IsStock ? l.WarehouseId : null).ToList();
        var whIds = warehouses.OfType<int>().Distinct().ToArray();
        if (whIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from warehouses where company_id = @companyId and id = any(@whIds) and not is_subcontract and (is_active or @id::int is not null)",
                new { companyId, whIds, id }, tx) != whIds.Length)
            throw new ErpException($"{(kind == "SO" ? "Kho xuất" : "Kho nhận")} không hợp lệ: phải là kho đang dùng của đơn vị, không phải kho tại bên gia công.");
        var partnerOk = await conn.ExecuteScalarAsync<bool>(
            $"select exists(select 1 from partners where id = @p and company_id = @companyId and {(kind == "PR" ? "is_employee" : sale ? "is_customer" : "is_supplier")})",
            new { p = input.PartnerId, companyId }, tx);
        if (!partnerOk)
            throw new ErpException(kind == "PR" ? "Hãy chọn người đề nghị (đối tượng được đánh dấu nhân viên)." : sale ? "Hãy chọn khách hàng." : "Hãy chọn nhà cung cấp.");
        var previousRequest = id is int pr0
            ? await conn.ExecuteScalarAsync<int?>("select request_id from orders where id = @pr0 and company_id = @companyId", new { pr0, companyId }, tx) : null;
        await CheckRequestLinkAsync(conn, tx, companyId, kind, requestId, previousRequest, input.Lines);
        if (salesperson is int sp && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @sp and company_id = @companyId and is_employee)", new { sp, companyId }, tx))
            throw new ErpException("Nhân viên bán hàng phải là đối tượng được đánh dấu nhân viên.");
        if (input.SourceOrderId is int src)
        {
            var q = await conn.QuerySingleOrDefaultAsync<(string Kind, string Status, int PartnerId, DateTime? ValidUntil, int? RequestId)>(
                "select kind, status, partner_id, valid_until::timestamp, request_id from orders where id = @src and company_id = @companyId for update", new { src, companyId }, tx);
            if (kind == "PO")
            {
                // Đơn mua từ báo giá nhà cung cấp (142): báo giá còn hiệu lực, cùng NCC, cùng đề nghị mua.
                if (q.Kind != "RQ") throw new ErpException("Không tìm thấy báo giá nhà cung cấp.", 404);
                if (q.Status == "cancelled") throw new ErpException("Báo giá nhà cung cấp đã huỷ, không lập đơn mua được.");
                if (q.ValidUntil is DateTime qv && qv < input.OrderDate.Date)
                    throw new ErpException($"Báo giá nhà cung cấp hết hiệu lực từ {qv:dd'/'MM'/'yyyy}, không lập đơn mua được.");
                if (q.PartnerId != input.PartnerId) throw new ErpException("Đơn mua lập từ báo giá phải cùng nhà cung cấp.");
                if (q.RequestId != requestId) throw new ErpException("Đơn mua lập từ báo giá phải theo cùng đề nghị mua hàng với báo giá.");
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where source_order_id = @src)", new { src }, tx))
                    throw new ErpException("Báo giá nhà cung cấp này đã lập đơn mua hàng.", 409);
            }
            else
            {
                if (q.Kind != "QT") throw new ErpException("Không tìm thấy báo giá.", 404);
                if (q.Status == "cancelled") throw new ErpException("Báo giá đã huỷ, không lập đơn được.");
                if (q.PartnerId != input.PartnerId) throw new ErpException("Đơn lập từ báo giá phải cùng khách hàng.");
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where source_order_id = @src)", new { src }, tx))
                    throw new ErpException("Báo giá này đã lập đơn đặt hàng.", 409);
            }
            // Báo giá thuộc quy trình phê duyệt (106): phải duyệt xong mới chốt thành đơn.
            if (!await conn.ExecuteScalarAsync<bool>("select coalesce(approval_order_ok(@src), true)", new { src }, tx))
                throw new ErpException("Báo giá cần được duyệt theo quy trình trước khi lập đơn đặt hàng — mở báo giá, bấm Gửi duyệt.");
        }

        var orderNo = input.OrderNo?.Trim();
        if (string.IsNullOrEmpty(orderNo))
        {
            for (var attempt = 0; ; attempt++)
            {
                if (attempt > 100) throw new ErpException("Không cấp được số đơn, hãy nhập số tay.");
                var seq = await conn.ExecuteScalarAsync<int>("""
                    insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, @kind, @p, 1)
                    on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1
                    returning last_no
                    """, new { companyId, kind, p = input.OrderDate.ToString("yyMM") }, tx);
                orderNo = VoucherRules.FormatNumber(kind, input.OrderDate, seq);
                if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where company_id = @companyId and kind = @kind and order_no = @orderNo)",
                        new { companyId, kind, orderNo }, tx)) break;
            }
        }

        var totals = new
        {
            goods = lines.Sum(l => l.Amount), disc = lines.Sum(l => l.DiscountAmount), vat = lines.Sum(l => l.VatAmount),
        };
        int orderId;
        decimal oldExposure = 0;
        if (id is int oid)
        {
            orderId = oid;
            oldExposure = await conn.ExecuteScalarAsync<decimal>(
                "select coalesce((select case when status = 'open' then total_amount * exchange_rate else 0 end from orders where id = @oid), 0)", new { oid }, tx);
            var existing = await conn.QuerySingleOrDefaultAsync<(string Kind, string Currency)>(
                "select kind, currency from orders where id = @oid and company_id = @companyId for update",
                new { oid, companyId }, tx);
            if (existing.Kind is null) throw new ErpException("Không tìm thấy đơn hàng.", 404);
            if (existing.Kind != kind) throw new ErpException("Không được đổi loại đơn.");
            if (kind == "SO" && status != "cancelled" && await conn.ExecuteScalarAsync<bool>("select dms_price_pending(@oid)", new { oid }, tx))
                throw new ErpException("Đơn có giá đề nghị chờ duyệt — duyệt hoặc từ chối ở màn Ghé thăm, đơn hiện trường, thẻ Giá đề nghị rồi mới sửa đơn.", 409);
            var invoiced = await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from trade_lines t join order_lines ol on ol.id = t.order_line_id where ol.order_id = @oid)
                    """, new { oid }, tx);
            // Đề nghị mua đã có báo giá NCC / đơn mua theo dòng (142): dòng giữ nguyên để không mất liên kết.
            var requested = !invoiced && kind == "PR" && await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from order_lines x join order_lines ol on ol.id = x.request_line_id where ol.order_id = @oid)", new { oid }, tx);
            if (invoiced || requested)
            {
                // Đã lập hoá đơn: dòng hàng giữ nguyên để không mất liên kết số lượng đã giao.
                var same = await SameLines(conn, tx, oid, lines);
                if (!same || existing.Currency != currency)
                    throw new ErpException(requested
                        ? "Đề nghị mua hàng đã có báo giá nhà cung cấp / đơn mua, không sửa dòng hàng được (chỉ sửa ngày cần, diễn giải, trạng thái, kho nhận, mã thống kê, vụ việc, khoản mục phí)."
                        : "Đơn đã lập hoá đơn, không sửa dòng hàng, loại tiền được (chỉ sửa ngày giao, diễn giải, trạng thái, kho nhận / kho xuất, mã thống kê, vụ việc, khoản mục phí).");
                if (previousContract != contractId) throw new ErpException("Đơn đã lập hoá đơn, không đổi hợp đồng được.");
                if (previousRequest != requestId) throw new ErpException("Đơn đã lập hoá đơn, không đổi đề nghị mua hàng được.");
                foreach (var l in lines)
                    await conn.ExecuteAsync("update order_lines set stat_code_id = @s, job_id = @j, expense_item_id = @e, warehouse_id = @w where order_id = @oid and line_no = @n",
                        new { s = input.Lines[l.LineNo - 1].StatCodeId, j = input.Lines[l.LineNo - 1].JobId, e = input.Lines[l.LineNo - 1].ExpenseItemId,
                            w = warehouses[l.LineNo - 1], oid, n = l.LineNo }, tx);
                await conn.ExecuteAsync("""
                    update orders set order_no = @orderNo, order_date = @d::date, delivery_date = @dd::date, partner_id = @p,
                        description = @desc, status = @status, auto_done = auto_done and status = @status, salesperson_id = @salesperson, contract_id = @contractId,
                        updated_by = @userId, updated_at = now() where id = @oid
                    """, new { orderNo, d = input.OrderDate.Date, dd = input.DeliveryDate?.Date, p = input.PartnerId,
                        desc = input.Description?.Trim(), status, salesperson, contractId, userId, oid }, tx);
                if (gate is not null) await gate.EnforceAsync(conn, tx, companyId, userId, new BudgetDocRef(kind, oid), budget);
                if (promoGate is not null) await promoGate.EnforceAsync(conn, tx, companyId, userId, promoOverride, $"đơn bán {orderNo}", lines.Count, rate);
                return oid;
            }
            await conn.ExecuteAsync("""
                update orders set order_no = @orderNo, order_date = @d::date, delivery_date = @dd::date, partner_id = @p, description = @desc,
                    status = @status, auto_done = auto_done and status = @status, total_goods = @goods, total_discount = @disc, total_vat = @vat, total_amount = @goods - @disc + @vat,
                    currency = @currency, exchange_rate = @rate, valid_until = @validUntil::date, salesperson_id = @salesperson,
                    contract_id = @contractId, request_id = @requestId, updated_by = @userId, updated_at = now()
                where id = @oid
                """, new { orderNo, d = input.OrderDate.Date, dd = input.DeliveryDate?.Date, p = input.PartnerId,
                    desc = input.Description?.Trim(), status, totals.goods, totals.disc, totals.vat, currency, rate, validUntil, salesperson, contractId, requestId, userId, oid }, tx);
            await conn.ExecuteAsync("delete from order_lines where order_id = @oid", new { oid }, tx);
        }
        else
        {
            orderId = await conn.ExecuteScalarAsync<int>("""
                insert into orders(company_id, kind, order_no, order_date, delivery_date, partner_id, description, status,
                    total_goods, total_discount, total_vat, total_amount, currency, exchange_rate, created_by, valid_until, salesperson_id, source_order_id, contract_id,
                    request_id)
                values (@companyId, @kind, @orderNo, @d::date, @dd::date, @p, @desc, @status, @goods, @disc, @vat, @goods - @disc + @vat,
                    @currency, @rate, @userId, @validUntil::date, @salesperson, @src, @contractId, @requestId)
                returning id
                """, new { companyId, kind, orderNo, d = input.OrderDate.Date, dd = input.DeliveryDate?.Date, p = input.PartnerId,
                    desc = input.Description?.Trim(), status, totals.goods, totals.disc, totals.vat, currency, rate, userId, validUntil, salesperson,
                    src = input.SourceOrderId, contractId, requestId }, tx);
            // Báo giá đã chốt thành đơn.
            if (input.SourceOrderId is int srcId)
            {
                await conn.ExecuteAsync("update orders set status = 'done', updated_by = @userId, updated_at = now() where id = @srcId", new { srcId, userId }, tx);
                // Cơ hội CRM đang gắn báo giá: chuyển sang đơn đặt hàng và thắng.
                await conn.ExecuteAsync("""
                    update crm_opportunities set order_id = @orderId, stage = 'won', probability = 100, closed_at = coalesce(closed_at, now()), updated_at = now()
                    where company_id = @companyId and order_id = @srcId
                    """, new { orderId, companyId, srcId }, tx);
            }
        }

        foreach (var l in lines)
        {
            await conn.ExecuteAsync("""
                insert into order_lines(order_id, line_no, item_id, description, quantity, unit_price, amount, discount_rate,
                    discount_amount, vat_rate, vat_amount, promotion_id, stat_code_id, uom, uom_factor, uom_qty, uom_price, request_line_id, job_id, expense_item_id, warehouse_id)
                values (@orderId, @LineNo, @ItemId, @Description, @Quantity, @UnitPrice, @Amount, @DiscountRate, @DiscountAmount, @VatRate, @VatAmount, @promotionId,
                    @statCodeId, @Uom, @UomFactor, @UomQuantity, @UomPrice, @requestLineId, @jobId, @expenseItemId, @warehouseId)
                """, new { orderId, l.LineNo, l.Uom, l.UomFactor, l.UomQuantity, l.UomPrice, ItemId = l.Item.Id, l.Description, l.Quantity, l.UnitPrice, l.Amount, l.DiscountRate,
                    l.DiscountAmount, l.VatRate, l.VatAmount, promotionId = sale ? input.Lines[l.LineNo - 1].PromotionId : null,
                    statCodeId = input.Lines[l.LineNo - 1].StatCodeId, requestLineId = requestId is null ? null : input.Lines[l.LineNo - 1].RequestLineId,
                    jobId = input.Lines[l.LineNo - 1].JobId, expenseItemId = input.Lines[l.LineNo - 1].ExpenseItemId, warehouseId = warehouses[l.LineNo - 1] }, tx);
        }
        if (kind == "PO")
        {
            await RefreshRequestAsync(conn, tx, requestId);
            if (previousRequest != requestId) await RefreshRequestAsync(conn, tx, previousRequest);
        }
        if (promoGate is not null) await promoGate.EnforceAsync(conn, tx, companyId, userId, promoOverride, $"đơn bán {orderNo}", lines.Count, rate);
        if (kind == "SO" && status == "open")
        {
            var exposure = decimal.Round((totals.goods - totals.disc + totals.vat) * rate, 0);
            await CreditEndpoints.EnforceAsync(conn, tx, companyId, userId, canOverride, input.CreditOverride, input.PartnerId,
                exposure - oldExposure, null, $"đơn bán {orderNo}", orderId, exposure);
        }
        if (gate is not null) await gate.EnforceAsync(conn, tx, companyId, userId, new BudgetDocRef(kind, orderId), budget);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "order", orderId, $"{kind} {orderNo}");
        return orderId;
    }

    /// <summary>
    /// Vụ việc, khoản mục phí theo dòng (165) — chỉ đề nghị mua, báo giá NCC, đơn mua; loại đơn khác bỏ qua.
    /// Dòng theo đề nghị mua chưa chọn thì lấy theo dòng đề nghị. Vụ việc, khoản mục phí phải thuộc đơn vị (khoản mục phí đang dùng).
    /// </summary>
    private static async Task<OrderInput> PurchaseDimensionsAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, string kind, OrderInput input)
    {
        if (input.Lines is null) return input;
        if (kind is not ("PR" or "PO" or "RQ"))
            return input.Lines.Any(l => l.JobId is not null || l.ExpenseItemId is not null)
                ? input with { Lines = input.Lines.Select(l => l with { JobId = null, ExpenseItemId = null }).ToList() } : input;
        var reqLines = input.Lines.Where(l => l.RequestLineId is not null && (l.JobId is null || l.ExpenseItemId is null)).Select(l => l.RequestLineId!.Value).ToArray();
        if (reqLines.Length > 0)
        {
            var src = (await conn.QueryAsync<(long Id, int? JobId, int? ItemId)>(
                "select l.id, l.job_id, l.expense_item_id from order_lines l join orders o on o.id = l.order_id where l.id = any(@reqLines) and o.company_id = @companyId",
                new { reqLines, companyId }, tx)).ToDictionary(x => x.Id);
            input = input with
            {
                Lines = input.Lines.Select(l => l.RequestLineId is long r && src.TryGetValue(r, out var s)
                    ? l with { JobId = l.JobId ?? s.JobId, ExpenseItemId = l.ExpenseItemId ?? s.ItemId } : l).ToList(),
            };
        }
        var jobIds = input.Lines.Select(l => l.JobId).OfType<int>().Distinct().ToArray();
        if (jobIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from jobs where company_id = @companyId and id = any(@jobIds)",
                new { companyId, jobIds }, tx) != jobIds.Length)
            throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        var itemIds = input.Lines.Select(l => l.ExpenseItemId).OfType<int>().Distinct().ToArray();
        if (itemIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from expense_items where company_id = @companyId and is_active and id = any(@itemIds)",
                new { companyId, itemIds }, tx) != itemIds.Length)
            throw new ErpException("Có khoản mục phí không thuộc đơn vị đang làm việc hoặc đã ngừng dùng.");
        return input;
    }

    /// <summary>
    /// Báo giá NCC / đơn mua theo đề nghị mua hàng (142): đề nghị cùng đơn vị, chưa huỷ; dòng theo đề nghị phải là dòng của đề nghị đó, cùng mặt hàng.
    /// Đơn mua (lập mới hoặc đổi đề nghị): đề nghị thuộc quy trình phê duyệt phải duyệt xong.
    /// </summary>
    private static async Task CheckRequestLinkAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, string kind, int? requestId,
        int? previousRequest, List<OrderLineInput> lines)
    {
        if (requestId is not int rid)
        {
            if (kind is "RQ" or "PO" && lines.Any(l => l.RequestLineId is not null))
                throw new ErpException("Dòng hàng theo đề nghị mua nhưng chưa chọn đề nghị mua hàng.");
            return;
        }
        var r = await conn.QuerySingleOrDefaultAsync<(string Kind, string Status, string OrderNo)>(
            "select kind, status, order_no from orders where id = @rid and company_id = @companyId", new { rid, companyId }, tx);
        if (r.Kind != "PR") throw new ErpException("Không tìm thấy đề nghị mua hàng.", 404);
        if (r.Status == "cancelled" && previousRequest != rid) throw new ErpException($"Đề nghị mua hàng {r.OrderNo} đã huỷ.");
        if (kind == "PO" && previousRequest != rid && !await conn.ExecuteScalarAsync<bool>("select coalesce(approval_order_ok(@rid), true)", new { rid }, tx))
            throw new ErpException($"Đề nghị mua hàng {r.OrderNo} cần được duyệt theo quy trình trước khi lập đơn mua hàng — mở đề nghị, bấm Gửi duyệt.");
        var reqLines = (await conn.QueryAsync<(long Id, int ItemId)>("select id, item_id from order_lines where order_id = @rid", new { rid }, tx))
            .ToDictionary(x => x.Id, x => x.ItemId);
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].RequestLineId is long rl && (!reqLines.TryGetValue(rl, out var item) || item != lines[i].ItemId))
                throw new ErpException($"Dòng {i + 1}: không phải dòng của đề nghị mua hàng {r.OrderNo} hoặc khác mặt hàng.");
    }

    private static async Task<bool> SameLines(IDbConnection conn, IDbTransaction tx, int orderId, List<TradeLine> lines)
    {
        var old = (await conn.QueryAsync<(int ItemId, decimal Qty, decimal Price, decimal Amount)>(
            "select item_id, quantity, unit_price, amount from order_lines where order_id = @orderId order by line_no", new { orderId }, tx)).ToList();
        // Đơn vị quy đổi (140): so cả thành tiền (đơn giá theo đơn vị cơ bản đã làm tròn).
        return old.Count == lines.Count && old.Zip(lines).All(p =>
            p.First.ItemId == p.Second.Item.Id && p.First.Qty == p.Second.Quantity && p.First.Price == p.Second.UnitPrice && p.First.Amount == p.Second.Amount);
    }

    // ================================================================ kho

    /// <summary>Lô còn hàng của mặt hàng đích danh theo kho (remaining: cả lô; WarehouseRemaining: ở kho đó), xếp theo ngày nhập (nhập trước trước).</summary>
    internal sealed record LotRow(long? SourceLineId, int? SourceOpeningId, string VoucherType, string VoucherNo, DateTime VoucherDate, decimal Quantity, decimal Value,
        decimal Remaining, int WarehouseId, string WarehouseCode, decimal WarehouseRemaining, string? LotNo, DateTime? ExpiryDate);

    /// <param name="voucherId">Chứng từ đang sửa — không tính phần chính chứng từ này đã xuất.</param>
    internal static async Task<List<LotRow>> LotsAsync(IDbConnection conn, int companyId, int itemId, DateTime d, long? voucherId, IDbTransaction? tx = null)
        => (await conn.QueryAsync<LotRow>("""
                with lot as (
                    select t.id as source_line_id, null::int as source_opening_id, v.voucher_type, v.voucher_no, v.voucher_date,
                           t.lot_no, t.expiry_date, t.quantity,
                           t.cost_amount + coalesce((select sum(se.value_in) from stock_entries se join trade_lines cl on cl.id = se.trade_line_id
                                                     where se.voucher_type = 'CP' and cl.source_line_id = t.id), 0) as value,
                           t.quantity - coalesce((select sum(r.quantity) from trade_lines r join vouchers rv on rv.id = r.voucher_id
                                                  where r.source_line_id = t.id and rv.voucher_type = any(@consume)
                                                    and r.voucher_id <> coalesce(@voucherId, 0)), 0) as remaining
                    from trade_lines t join vouchers v on v.id = t.voucher_id
                    where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = any(@lotTypes)
                      and t.item_id = @itemId and v.posting_date <= @d::date
                    union all
                    select null, o.id, 'DK', 'Tồn đầu kỳ' || coalesce(' — lô ' || o.lot_no, ''), coalesce(o.lot_date, c.start_date), o.lot_no, o.expiry_date,
                           o.quantity, o.value,
                           o.quantity - coalesce((select sum(r.quantity) from trade_lines r join vouchers rv on rv.id = r.voucher_id
                                                  where r.source_opening_id = o.id and rv.voucher_type = any(@consume)
                                                    and r.voucher_id <> coalesce(@voucherId, 0)), 0)
                    from item_openings o join companies c on c.id = o.company_id
                    where o.company_id = @companyId and o.item_id = @itemId and o.quantity > 0
                ), wh as (
                    select m.lot_line_id, m.lot_opening_id, m.warehouse_id, sum(m.quantity) as q
                    from lot_moves m
                    where m.company_id = @companyId and m.item_id = @itemId and coalesce(m.move_voucher_id, -1) <> coalesce(@voucherId::bigint, 0)
                    group by 1, 2, 3
                )
                select lot.source_line_id as "SourceLineId", lot.source_opening_id as "SourceOpeningId", lot.voucher_type as "VoucherType",
                       lot.voucher_no as "VoucherNo", lot.voucher_date::timestamp as "VoucherDate", lot.quantity as "Quantity", lot.value as "Value",
                       lot.remaining as "Remaining", wh.warehouse_id as "WarehouseId", w.code as "WarehouseCode", wh.q as "WarehouseRemaining",
                       lot.lot_no as "LotNo", lot.expiry_date::timestamp as "ExpiryDate"
                from lot
                join wh on wh.lot_line_id is not distinct from lot.source_line_id and wh.lot_opening_id is not distinct from lot.source_opening_id
                join warehouses w on w.id = wh.warehouse_id
                where lot.remaining > 0 and wh.q > 0
                order by lot.expiry_date nulls last, lot.voucher_date, lot.voucher_no, w.code   -- hạn dùng sớm trước (FEFO), rồi nhập trước
                """, new { companyId, itemId, d = d.Date, voucherId, consume = TradeTypes.ConsumeTypes, lotTypes = TradeTypes.LotTypes }, tx)).ToList();

    /// <summary>Lô còn tồn (theo kho) của mặt hàng theo dõi hạn dùng / lô có hạn dùng, kèm số ngày còn lại tại ngày xem.</summary>
    internal sealed record ExpiryLot(int ItemId, string ItemCode, string ItemName, string Unit, string WarehouseCode, string Lot, DateTime ReceivedDate,
        DateTime? ExpiryDate, decimal Quantity, decimal Value, long? SourceLineId, int? SourceOpeningId)
    {
        public int? DaysLeft(DateTime today) => ExpiryDate is DateTime e ? (e.Date - today.Date).Days : null;
        public string Status(DateTime today, int warnDays) => DaysLeft(today) switch { null => "none", < 0 => "expired", var d when d <= warnDays => "soon", _ => "ok" };
    }

    /// <summary>
    /// Tồn theo lô × kho hiện tại (nhập lô, chuyển kho mang lô − xuất / chuyển đi, kể cả chứng từ xuất chưa ghi sổ — đang giữ chỗ) của mặt hàng theo dõi
    /// hạn dùng; giá trị theo giá nhập lô × số còn.
    /// </summary>
    /// <remarks>Mặt hàng không đích danh: lô còn tồn suy theo nhập trước xuất trước trên toàn đơn vị (<see cref="LotExpiryRules"/>), cột kho "Mọi kho";
    /// lọc theo kho thì chỉ còn mặt hàng đích danh.</remarks>
    internal static async Task<List<ExpiryLot>> ExpiryLotsAsync(IDbConnection conn, int companyId, int? warehouseId = null)
    {
        var lots = (await conn.QueryAsync<ExpiryLot>("""
            with lot as (
                select t.id as lid, null::int as oid, t.item_id, coalesce(t.lot_no, v.voucher_no) as lot, v.voucher_date as received, t.expiry_date,
                       t.quantity, t.cost_amount as value
                from trade_lines t join vouchers v on v.id = t.voucher_id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = any(@lotTypes)
                union all
                select null, o.id, o.item_id, coalesce(o.lot_no, 'Tồn đầu kỳ'), coalesce(o.lot_date, c.start_date), o.expiry_date, o.quantity, o.value
                from item_openings o join companies c on c.id = o.company_id
                where o.company_id = @companyId and o.quantity > 0
            ), wh as (
                select m.lot_line_id, m.lot_opening_id, m.warehouse_id, sum(m.quantity) as q from lot_moves m
                where m.company_id = @companyId group by 1, 2, 3 having sum(m.quantity) > 0
            )
            select i.id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", w.code as "WarehouseCode", lot.lot as "Lot",
                   lot.received::timestamp as "ReceivedDate", lot.expiry_date::timestamp as "ExpiryDate", wh.q as "Quantity",
                   case when lot.quantity > 0 then round(lot.value * wh.q / lot.quantity, 0) else 0 end as "Value",
                   lot.lid as "SourceLineId", lot.oid as "SourceOpeningId"
            from lot
            join wh on wh.lot_line_id is not distinct from lot.lid and wh.lot_opening_id is not distinct from lot.oid
            join items i on i.id = lot.item_id join warehouses w on w.id = wh.warehouse_id
            where ((i.cost_method = 'specific' and (i.track_expiry or lot.expiry_date is not null)) or i.track_lot)
              and (@warehouseId::int is null or wh.warehouse_id = @warehouseId)
            """, new { companyId, warehouseId, lotTypes = TradeTypes.LotTypes })).ToList();
        if (warehouseId is null)
        {
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, decimal OnHand)>("""
                select i.id, i.code, i.name, i.unit,
                       coalesce((select sum(quantity) from item_openings o where o.item_id = i.id), 0)
                     + coalesce((select sum(qty_in - qty_out) from stock_entries s where s.item_id = i.id), 0)
                from items i where i.company_id = @companyId and i.track_expiry and i.cost_method <> 'specific' and not i.track_lot and i.item_type <> 'service'
                """, new { companyId })).Where(x => x.OnHand > 0).ToList();
            if (items.Count > 0)
            {
                var ids = items.Select(x => x.Id).ToArray();
                var layers = (await conn.QueryAsync<(int ItemId, long? LineId, int? OpeningId, string Lot, DateTime Received, DateTime? Expiry, decimal Quantity, decimal Value)>("""
                    select t.item_id, t.id, null::int, coalesce(t.lot_no, v.voucher_no), v.posting_date::timestamp, t.expiry_date::timestamp, t.quantity, t.cost_amount
                    from trade_lines t join vouchers v on v.id = t.voucher_id
                    where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = any(@lotTypes) and t.item_id = any(@ids)
                    union all
                    select o.item_id, null, o.id, coalesce(o.lot_no, 'Tồn đầu kỳ'), coalesce(o.lot_date, c.start_date)::timestamp, o.expiry_date::timestamp, o.quantity, o.value
                    from item_openings o join companies c on c.id = o.company_id where o.company_id = @companyId and o.item_id = any(@ids) and o.quantity > 0
                    """, new { companyId, ids, lotTypes = TradeTypes.LotTypes })).ToLookup(x => x.ItemId);
                foreach (var it in items)
                    foreach (var (l, q, val) in LotExpiryRules.FifoRemaining(
                                 layers[it.Id].Select(x => new LotExpiryRules.Layer(x.LineId, x.OpeningId, x.Lot, x.Received, x.Expiry, x.Quantity, x.Value)), it.OnHand))
                        lots.Add(new ExpiryLot(it.Id, it.Code, it.Name, it.Unit, "Mọi kho", l.Lot, l.Received, l.Expiry, q, val, l.LineId, l.OpeningId));
            }
        }
        return lots.OrderBy(l => l.ExpiryDate ?? DateTime.MaxValue).ThenBy(l => l.ItemCode, StringComparer.Ordinal).ThenBy(l => l.WarehouseCode, StringComparer.Ordinal).ToList();
    }

    private static void MapInventory(RouteGroupBuilder g)
    {
        // Tồn kho theo lô, hạn dùng: lô đã hết hạn / sắp hết hạn (trong số ngày báo trước của đơn vị) / còn hạn.
        g.MapGet("/lot-expiry", async (HttpContext ctx, Db db, int? warehouseId, int? days) =>
        {
            var companyId = ctx.CompanyId();
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            var warn = days ?? (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).ExpiryWarnDays;
            var rows = await ExpiryLotsAsync(conn, companyId, warehouseId);
            return Results.Ok(new
            {
                today, warn_days = warn,
                rows = rows.Select(r => new
                {
                    item_id = r.ItemId, item_code = r.ItemCode, item_name = r.ItemName, unit = r.Unit, warehouse_code = r.WarehouseCode, lot = r.Lot,
                    received_date = r.ReceivedDate, expiry_date = r.ExpiryDate, days_left = r.DaysLeft(today), quantity = r.Quantity, value = r.Value,
                    status = r.Status(today, warn),
                }),
            });
        }).RequirePerm(Perm.ReportView);

        // Lô còn hàng của mặt hàng tính giá đích danh: dòng nhập (mua, nhập khác, hàng bán trả lại) đã ghi sổ + tồn đầu kỳ.
        // Lô còn hàng của mặt hàng đích danh, tách theo kho đang giữ lô (nhập + chuyển kho mang lô − xuất / chuyển đi).
        // remaining: còn của cả lô; warehouse_remaining: còn ở kho của dòng (loại chính chứng từ đang sửa).
        g.MapGet("/lots", async (HttpContext ctx, Db db, int itemId, DateTime? date, long? voucherId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await LotsAsync(conn, ctx.CompanyId(), itemId, (date ?? DateTime.Today).Date, voucherId));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Tồn hiện có theo mặt hàng × kho (ô chọn hàng trên chứng từ).
        g.MapGet("/on-hand", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select item_id, warehouse_id, sum(q) as quantity, sum(v) as value from (
                    select item_id, warehouse_id, quantity as q, value as v from item_openings where company_id = @companyId
                    union all
                    select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries
                    where company_id = @companyId and posting_date <= @d::date
                ) x where (@whs::int[] is null or warehouse_id = any(@whs))
                group by item_id, warehouse_id having sum(q) <> 0 or sum(v) <> 0
                """, new { companyId = ctx.CompanyId(), d, whs = ctx.DataScope().Warehouses }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Tổng hợp nhập – xuất – tồn.
        g.MapGet("/stock-summary", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? warehouseId, int? groupId) =>
        {
            var (fromDate, toDate) = Range(from, to);
            var whs = DataScopeGuard.Warehouses(ctx, warehouseId);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                with e as (
                    select item_id,
                        sum(case when posting_date < @fromDate::date then qty_in - qty_out else 0 end) as oq,
                        sum(case when posting_date < @fromDate::date then value_in - value_out else 0 end) as ov,
                        sum(case when posting_date >= @fromDate::date then qty_in else 0 end) as iq,
                        sum(case when posting_date >= @fromDate::date then value_in else 0 end) as iv,
                        sum(case when posting_date >= @fromDate::date then qty_out else 0 end) as xq,
                        sum(case when posting_date >= @fromDate::date then value_out else 0 end) as xv
                    from stock_entries
                    where company_id = @companyId and posting_date <= @toDate::date and (@whs::int[] is null or warehouse_id = any(@whs))
                    group by item_id
                ), o as (
                    select item_id, sum(quantity) as q, sum(value) as v from item_openings
                    where company_id = @companyId and (@whs::int[] is null or warehouse_id = any(@whs)) group by item_id
                ), r as (
                    select i.id as item_id, i.code as item_code, i.name as item_name, i.unit, g.code as group_code, g.name as group_name,
                           item_min_stock(i.id, @whs::int[]) as min_stock,
                           coalesce(o.q, 0) + coalesce(e.oq, 0) as open_qty, coalesce(o.v, 0) + coalesce(e.ov, 0) as open_value,
                           coalesce(e.iq, 0) as in_qty, coalesce(e.iv, 0) as in_value,
                           coalesce(e.xq, 0) as out_qty, coalesce(e.xv, 0) as out_value
                    from items i
                    left join item_groups g on g.id = i.group_id
                    left join o on o.item_id = i.id
                    left join e on e.item_id = i.id
                    where i.company_id = @companyId and i.item_type <> 'service' and (@groupId::int is null or i.group_id = @groupId)
                )
                select *, open_qty + in_qty - out_qty as close_qty, open_value + in_value - out_value as close_value
                from r order by item_code
                """, new { companyId = ctx.CompanyId(), fromDate, toDate, whs, groupId }));
        }).RequirePerm(Perm.ReportView).ScopeAware();

        // Bảng tổng hợp chi tiết vật liệu, dụng cụ, sản phẩm, hàng hoá (S11-DN): theo TK kho của mặt hàng (TK khai trên mặt hàng, không có thì theo loại:
        // 152 / 153 / 155 / 1561 — đúng TK phần mềm ghi sổ), mỗi TK: từng mặt hàng tồn đầu / nhập / xuất / tồn cuối và đối chiếu với sổ cái TK đó
        // (số dư đầu năm + phát sinh). TK 152 / 153 / 155 / 156… có số trên sổ cái mà không có mặt hàng nào cũng hiện để thấy chênh lệch.
        g.MapGet("/stock-by-account", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? account) =>
        {
            var (fromDate, toDate) = Range(from, to);
            var companyId = ctx.CompanyId();
            var acc = string.IsNullOrWhiteSpace(account) ? null : account.Trim();
            await using var conn = await db.OpenAsync();
            var items = (await conn.QueryAsync<StockAccRow>("""
                with x as (
                    select item_id, warehouse_id, quantity as oq, value as ov, 0::numeric as iq, 0::numeric as iv, 0::numeric as xq, 0::numeric as xv
                    from item_openings where company_id = @companyId
                    union all
                    select item_id, warehouse_id,
                        case when posting_date < @fromDate::date then qty_in - qty_out else 0 end,
                        case when posting_date < @fromDate::date then value_in - value_out else 0 end,
                        case when posting_date >= @fromDate::date then qty_in else 0 end,
                        case when posting_date >= @fromDate::date then value_in else 0 end,
                        case when posting_date >= @fromDate::date then qty_out else 0 end,
                        case when posting_date >= @fromDate::date then value_out else 0 end
                    from stock_entries where company_id = @companyId and posting_date <= @toDate::date
                ), y as (
                    -- TK kho theo kho (113: kho có TK riêng, vd hàng gửi bán 157) rồi theo mặt hàng.
                    select coalesce(nullif(trim(w.inventory_account), ''), nullif(trim(i.inventory_account), ''), case i.item_type when 'material' then '152' when 'tool' then '153' when 'finished' then '155' else '1561' end) as account, i.id, i.code, i.name, i.unit, x.*
                    from x join items i on i.id = x.item_id left join warehouses w on w.id = x.warehouse_id
                    where i.item_type <> 'service'
                )
                select account as "Account", id as "ItemId", code as "Code", name as "Name", unit as "Unit",
                       sum(oq) as "OpenQty", sum(ov) as "OpenValue", sum(iq) as "InQty", sum(iv) as "InValue", sum(xq) as "OutQty", sum(xv) as "OutValue"
                from y
                where (@acc::text is null or account like @acc || '%')
                group by account, id, code, name, unit
                order by 1, 3
                """, new { companyId, fromDate, toDate, acc })).Where(x => x.OpenQty != 0 || x.OpenValue != 0 || x.InQty != 0 || x.InValue != 0
                                                                     || x.OutQty != 0 || x.OutValue != 0).ToList();
            var gl = (await conn.QueryAsync<(string Account, string? Name, decimal Open, decimal Debit, decimal Credit)>("""
                with b as (
                    select account, debit - credit as open, 0::numeric as debit, 0::numeric as credit from opening_balances where company_id = @companyId
                    union all
                    select account, case when posting_date < @fromDate::date then debit - credit else 0 end,
                           case when posting_date >= @fromDate::date then debit else 0 end, case when posting_date >= @fromDate::date then credit else 0 end
                    from ledger_entries where company_id = @companyId and posting_date <= @toDate::date
                )
                select b.account, min(ac.name), sum(b.open), sum(b.debit), sum(b.credit)
                from b left join accounts ac on ac.company_id = @companyId and ac.code = b.account
                where (b.account = any(@codes) or b.account ~ '^15[1235678]') and (@acc::text is null or b.account like @acc || '%')
                group by b.account having sum(b.open) <> 0 or sum(b.debit) <> 0 or sum(b.credit) <> 0
                """, new { companyId, fromDate, toDate, acc, codes = items.Select(x => x.Account).Distinct().ToArray() })).ToDictionary(x => x.Account);
            var names = (await conn.QueryAsync<(string Code, string Name)>("select code, name from accounts where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Code, x => x.Name);
            var accounts = items.Select(x => x.Account).Union(gl.Keys).Distinct().Order().Select(code =>
            {
                var list = items.Where(x => x.Account == code).ToList();
                var g = gl.GetValueOrDefault(code);
                decimal open = list.Sum(x => x.OpenValue), inV = list.Sum(x => x.InValue), outV = list.Sum(x => x.OutValue), close = open + inV - outV;
                decimal glClose = g.Open + g.Debit - g.Credit;
                return new
                {
                    account = code, name = names.GetValueOrDefault(code),
                    items = list.Select(x => new
                    {
                        item_id = x.ItemId, code = x.Code, name = x.Name, unit = x.Unit, open_qty = x.OpenQty, open_value = x.OpenValue, in_qty = x.InQty,
                        in_value = x.InValue, out_qty = x.OutQty, out_value = x.OutValue, close_qty = x.OpenQty + x.InQty - x.OutQty,
                        close_value = x.OpenValue + x.InValue - x.OutValue,
                    }),
                    open_value = open, in_value = inV, out_value = outV, close_value = close,
                    gl_open = g.Open, gl_debit = g.Debit, gl_credit = g.Credit, gl_close = glClose,
                    diff_open = open - g.Open, diff_close = close - glClose,
                };
            }).ToList();
            return Results.Ok(new { from = fromDate, to = toDate, accounts });
        }).RequirePerm(Perm.ReportView);

        // Thẻ kho / sổ chi tiết vật tư của 1 mặt hàng.
        g.MapGet("/item-ledger", async (HttpContext ctx, Db db, int itemId, DateTime? from, DateTime? to, int? warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            var (fromDate, toDate) = Range(from, to);
            var whs = DataScopeGuard.Warehouses(ctx, warehouseId);
            await using var conn = await db.OpenAsync();
            var item = await conn.QuerySingleOrDefaultAsync(
                "select id, code, name, unit from items where id = @itemId and company_id = @companyId", new { itemId, companyId })
                ?? throw new ErpException("Không tìm thấy mặt hàng.", 404);
            var opening = await conn.QuerySingleAsync<(decimal Qty, decimal Value)>("""
                select coalesce((select sum(quantity) from item_openings where company_id = @companyId and item_id = @itemId
                                   and (@whs::int[] is null or warehouse_id = any(@whs))), 0)
                     + coalesce((select sum(qty_in - qty_out) from stock_entries where company_id = @companyId and item_id = @itemId
                                   and posting_date < @fromDate::date and (@whs::int[] is null or warehouse_id = any(@whs))), 0),
                       coalesce((select sum(value) from item_openings where company_id = @companyId and item_id = @itemId
                                   and (@whs::int[] is null or warehouse_id = any(@whs))), 0)
                     + coalesce((select sum(value_in - value_out) from stock_entries where company_id = @companyId and item_id = @itemId
                                   and posting_date < @fromDate::date and (@whs::int[] is null or warehouse_id = any(@whs))), 0)
                """, new { companyId, itemId, fromDate, whs });
            var rows = (await conn.QueryAsync<ItemLedgerRow>("""
                select s.voucher_id as "VoucherId", s.voucher_type as "VoucherType", s.voucher_no as "VoucherNo",
                       s.posting_date::timestamp as "PostingDate", w.code as "WarehouseCode",
                       coalesce(v.partner_name, p.name) as "PartnerName", coalesce(t.description, v.description) as "Description",
                       s.qty_in as "QtyIn", s.value_in as "ValueIn", s.qty_out as "QtyOut", s.value_out as "ValueOut"
                from stock_entries s
                join vouchers v on v.id = s.voucher_id
                join trade_lines t on t.id = s.trade_line_id
                join warehouses w on w.id = s.warehouse_id
                left join partners p on p.id = v.partner_id
                where s.company_id = @companyId and s.item_id = @itemId and s.posting_date between @fromDate::date and @toDate::date
                  and (@whs::int[] is null or s.warehouse_id = any(@whs))
                order by s.posting_date, s.qty_in desc, s.voucher_no, s.id
                """, new { companyId, itemId, fromDate, toDate, whs })).ToList();
            decimal q = opening.Qty, v = opening.Value;
            foreach (var r in rows)
            {
                q += r.QtyIn - r.QtyOut;
                v += r.ValueIn - r.ValueOut;
                r.BalanceQty = q;
                r.BalanceValue = v;
            }
            return Results.Ok(new { item, opening_qty = opening.Qty, opening_value = opening.Value, rows });
        }).RequirePerm(Perm.ReportView).ScopeAware();

        g.MapPost("/recalc-cost", async (HttpContext ctx, TradeService svc, RecalcInput input)
            => Results.Ok(await svc.RecalcCostAsync(ctx.CompanyId(), ctx.UserId(), input.From.Date, input.To.Date)))
            .RequirePerm(Perm.VoucherPost);
    }

    private sealed record StockAccRow(string Account, int ItemId, string Code, string Name, string Unit, decimal OpenQty, decimal OpenValue,
        decimal InQty, decimal InValue, decimal OutQty, decimal OutValue);

    private sealed class ItemLedgerRow
    {
        public long VoucherId { get; set; }
        public string VoucherType { get; set; } = "";
        public string VoucherNo { get; set; } = "";
        public DateTime PostingDate { get; set; }
        public string WarehouseCode { get; set; } = "";
        public string? PartnerName { get; set; }
        public string? Description { get; set; }
        public decimal QtyIn { get; set; }
        public decimal ValueIn { get; set; }
        public decimal QtyOut { get; set; }
        public decimal ValueOut { get; set; }
        public decimal BalanceQty { get; set; }
        public decimal BalanceValue { get; set; }
    }
}
