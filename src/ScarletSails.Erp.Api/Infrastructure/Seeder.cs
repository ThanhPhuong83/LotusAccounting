using System.Security.Cryptography;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Chạy sau migration. CSDL trống → tạo tài khoản quản trị + một đơn vị.
/// Seed:DemoData=true (chỉ bật ở máy dev) → thêm đối tượng, ngân hàng, số dư và chứng từ mẫu.
/// </summary>
public static class Seeder
{
    public static async Task RunAsync(Db db, IConfiguration config, ILogger logger, VoucherService vouchers, TradeService trade)
    {
        await using var conn = await db.OpenAsync();

        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from users)"))
        {
            var password = config["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(password))
            {
                password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('/', 'x').Replace('+', 'y') + "9a";
                logger.LogWarning("Đã tạo tài khoản quản trị 'admin' với mật khẩu ngẫu nhiên: {Password} — hãy đổi ngay sau khi đăng nhập.", password);
            }
            await conn.ExecuteAsync("""
                insert into users(username, full_name, password_hash, is_admin, role_id)
                values ('admin', 'Quản trị hệ thống', @hash, true, (select id from roles where code = 'ADMIN'))
                """, new { hash = PasswordHasher.Hash(password) });
            logger.LogInformation("Đã tạo tài khoản quản trị 'admin'.");
        }

        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from companies)"))
        {
            await using var tx = await conn.BeginTransactionAsync();
            var year = DateTime.Today.Year;
            await SystemEndpoints.CreateCompanyAsync(conn, tx, new CompanyInput(
                config["Seed:CompanyCode"] ?? "01",
                config["Seed:CompanyName"] ?? "Công ty mặc định",
                null, null, null, null, null, null, null, new DateTime(year, 1, 1)));
            await tx.CommitAsync();
            logger.LogInformation("Đã tạo đơn vị mặc định với hệ thống tài khoản mẫu.");
        }

        if (config.GetValue<bool>("Seed:DemoData"))
        {
            await SeedDemoAsync(conn, vouchers, logger);
            await SeedTradeDemoAsync(conn, trade, logger);
            await SeedAssetsDemoAsync(conn, logger);
        }
    }

    /// <summary>TSCĐ mẫu khớp số dư đầu kỳ: nguyên giá 2112 = 600 triệu, hao mòn 2141 = 150 triệu.</summary>
    private static async Task SeedAssetsDemoAsync(Npgsql.NpgsqlConnection conn, ILogger logger)
    {
        var companyId = await conn.ExecuteScalarAsync<int>("select min(id) from companies");
        var ok = await conn.ExecuteScalarAsync<bool>("""
            select not exists(select 1 from fixed_assets where company_id = @companyId)
               and coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account = '2112'), 0) = 600000000
               and coalesce((select sum(credit - debit) from opening_balances where company_id = @companyId and account = '2141'), 0) = 150000000
            """, new { companyId });
        if (!ok) return;
        await conn.ExecuteAsync("""
            insert into fixed_assets(company_id, kind, code, name, category, asset_account, dep_account, expense_account, department,
                                     original_cost, start_date, months, accumulated_opening)
            values (@companyId, 'fixed', 'TS001', 'Dây chuyền máy CNC chế biến gỗ', 'Máy móc thiết bị', '2112', '2141', '6424', 'Xưởng',
                    400000000, '2023-01-01', 120, 120000000),
                   (@companyId, 'fixed', 'TS002', 'Xe tải giao hàng 2,5 tấn', 'Phương tiện vận tải', '2112', '2141', '6414', 'Kinh doanh',
                    200000000, '2024-07-01', 120, 30000000)
            """, new { companyId });
        logger.LogInformation("Đã tạo 2 TSCĐ mẫu khớp số dư đầu kỳ.");
    }

    /// <summary>Mặt hàng, kho, tồn đầu kỳ (khớp số dư 1561 = 400 triệu) và vài chứng từ mua/bán/kho mẫu.</summary>
    private static async Task SeedTradeDemoAsync(Npgsql.NpgsqlConnection conn, TradeService trade, ILogger logger)
    {
        var companyId = await conn.ExecuteScalarAsync<int>("select min(id) from companies");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = 'KH001')", new { companyId })
            || await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where company_id = @companyId)", new { companyId }))
            return;
        var adminId = await conn.ExecuteScalarAsync<int>("select min(id) from users where is_admin");
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });

        await conn.ExecuteAsync("""
            insert into warehouses(company_id, code, name, address, keeper) values
             (@companyId, 'KHO2', 'Kho Hà Nội', '45 Láng Hạ, Đống Đa, Hà Nội', 'Trần Văn Kho')
            on conflict do nothing;
            insert into item_groups(company_id, code, name) values
             (@companyId, 'NT', 'Nội thất văn phòng'), (@companyId, 'VT', 'Vật tư sản xuất'), (@companyId, 'DV', 'Dịch vụ');
            insert into items(company_id, code, name, unit, item_type, group_id, vat_rate, sale_price, purchase_price, min_stock, expense_account) values
             (@companyId, 'BAN01', 'Bàn làm việc gỗ 1m4', 'Cái', 'goods', (select id from item_groups where company_id = @companyId and code = 'NT'), 10, 3500000, 2200000, 10, null),
             (@companyId, 'GHE01', 'Ghế xoay văn phòng lưng lưới', 'Cái', 'goods', (select id from item_groups where company_id = @companyId and code = 'NT'), 10, 1800000, 1100000, 20, null),
             (@companyId, 'TU01', 'Tủ hồ sơ sắt 3 ngăn', 'Cái', 'goods', (select id from item_groups where company_id = @companyId and code = 'NT'), 10, 4200000, 2600000, 5, null),
             (@companyId, 'KE01', 'Kệ sách gỗ 5 tầng', 'Cái', 'goods', (select id from item_groups where company_id = @companyId and code = 'NT'), 10, 1500000, 900000, 10, null),
             (@companyId, 'GO01', 'Gỗ MDF chống ẩm 18mm', 'Tấm', 'material', (select id from item_groups where company_id = @companyId and code = 'VT'), 10, 0, 350000, 30, null),
             (@companyId, 'DV01', 'Dịch vụ lắp đặt nội thất', 'Lần', 'service', (select id from item_groups where company_id = @companyId and code = 'DV'), 10, 500000, 0, 0, null),
             (@companyId, 'DV02', 'Dịch vụ vận chuyển', 'Chuyến', 'service', (select id from item_groups where company_id = @companyId and code = 'DV'), 8, 0, 0, 0, '6417');
            insert into item_openings(company_id, item_id, warehouse_id, quantity, value)
            select @companyId, i.id, w.id, x.q, x.v
            from (values ('BAN01', 60, 132000000), ('GHE01', 100, 110000000), ('TU01', 40, 104000000), ('KE01', 60, 54000000)) x(code, q, v)
            join items i on i.company_id = @companyId and i.code = x.code
            join warehouses w on w.company_id = @companyId and w.code = 'KHO1';
            """, new { companyId });

        int P(string code) => conn.ExecuteScalar<int>("select id from partners where company_id = @companyId and code = @code", new { companyId, code });
        int I(string code) => conn.ExecuteScalar<int>("select id from items where company_id = @companyId and code = @code", new { companyId, code });
        int W(string code) => conn.ExecuteScalar<int>("select id from warehouses where company_id = @companyId and code = @code", new { companyId, code });
        TradeLineInput L(string item, decimal qty, decimal? price = null, string wh = "KHO1", decimal? disc = null, decimal? vat = 10, string? toWh = null)
            => new(I(item), W(wh), toWh is null ? null : W(toWh), null, qty, price, disc, null, vat, null, null, null);
        TradeInput T(string type, int day, string? partner, string desc, bool post, List<TradeLineInput> lines, string? inv = null)
            => new(type, null, start.AddDays(day), null, partner is null ? null : P(partner), null, null, null, desc, null,
                inv is null ? null : "1C26TAA", inv, inv is null ? null : start.AddDays(day), null, null, 0, post, lines);

        var docs = new List<TradeInput>
        {
            T("MH", 3, "NCC001", "Mua bàn làm việc và gỗ MDF", true, [L("BAN01", 20, 2_300_000), L("GO01", 50, 350_000), L("DV02", 1, 1_500_000, vat: 8)], "0004521"),
            T("HD", 8, "KH001", "Bán nội thất văn phòng cho An Phát", true,
                [L("BAN01", 10, 3_500_000, disc: 5), L("GHE01", 20, 1_800_000), L("DV01", 1, 2_000_000)], "0000001"),
            T("CK", 14, null, "Chuyển tủ hồ sơ ra kho Hà Nội", true, [L("TU01", 10, toWh: "KHO2")]),
            T("XK", 18, null, "Xuất gỗ MDF cho sản xuất kệ", true, [L("GO01", 20)]),
            T("HD", 25, "KH002", "Bán tủ hồ sơ cho Minh Hoà", true, [L("TU01", 5, 4_200_000, wh: "KHO2")], "0000002"),
            T("TL", 28, "KH001", "An Phát trả lại 1 bàn lỗi", true, [L("BAN01", 1, 3_500_000, disc: 5)]),
            T("HD", 40, "KH003", "Bán kệ sách cho Bình Minh", false, [L("KE01", 10, 1_500_000)], "0000003"),
        };
        foreach (var t in docs) await trade.SaveAsync(companyId, adminId, null, t);

        await conn.ExecuteAsync("""
            insert into orders(company_id, kind, order_no, order_date, delivery_date, partner_id, description, status, total_goods, total_vat, total_amount, created_by)
            values (@companyId, 'SO', 'SO-DEMO-01', @d::date, @dd::date, @kh2, 'Đơn đặt bàn ghế phòng họp', 'open', 47000000, 4700000, 51700000, @adminId);
            insert into order_lines(order_id, line_no, item_id, quantity, unit_price, amount, vat_rate, vat_amount)
            select currval('orders_id_seq'), x.n, i.id, x.q, x.p, x.q * x.p, 10, x.q * x.p / 10
            from (values (1, 'BAN01', 8, 3500000), (2, 'GHE01', 10, 1900000)) x(n, code, q, p)
            join items i on i.company_id = @companyId and i.code = x.code;
            """, new { companyId, d = start.AddDays(45), dd = start.AddDays(60), kh2 = P("KH002"), adminId });
        logger.LogInformation("Đã thêm dữ liệu mẫu mua, bán, kho cho đơn vị {CompanyId}.", companyId);
    }

    private static async Task SeedDemoAsync(Npgsql.NpgsqlConnection conn, VoucherService vouchers, ILogger logger)
    {
        var companyId = await conn.ExecuteScalarAsync<int>("select min(id) from companies");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId)", new { companyId }))
            return;
        var adminId = await conn.ExecuteScalarAsync<int>("select min(id) from users where is_admin");
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });

        await conn.ExecuteAsync("""
            insert into partners(company_id, code, name, tax_code, address, phone, contact_person, is_customer, is_supplier, is_employee) values
             (@companyId, 'KH001', 'Công ty TNHH Thương mại An Phát', '0312345678', '12 Nguyễn Huệ, Q.1, TP.HCM', '028 3822 1111', 'Nguyễn Văn An', true, false, false),
             (@companyId, 'KH002', 'Công ty CP Nội thất Minh Hoà', '0109876543', '45 Láng Hạ, Đống Đa, Hà Nội', '024 3514 2222', 'Trần Thị Hoà', true, false, false),
             (@companyId, 'KH003', 'Công ty TNHH Dịch vụ Bình Minh', '0401122334', '8 Bạch Đằng, Hải Châu, Đà Nẵng', '0236 382 3333', 'Lê Minh', true, true, false),
             (@companyId, 'NCC001', 'Công ty CP Vật tư Sài Gòn', '0305566778', '99 Cộng Hoà, Tân Bình, TP.HCM', '028 3811 4444', 'Phạm Quốc Bảo', false, true, false),
             (@companyId, 'NCC002', 'Công ty TNHH Điện lực Phương Nam', '0307788990', '22 Võ Văn Kiệt, Q.5, TP.HCM', '028 3855 5555', 'Võ Thanh', false, true, false),
             (@companyId, 'NV001', 'Nguyễn Thị Lan', null, null, '0901 234 567', null, false, false, true);
            insert into bank_accounts(company_id, code, account_no, bank_name, branch, gl_account, currency) values
             (@companyId, 'VCB', '0071001234567', 'Ngân hàng TMCP Ngoại thương Việt Nam', 'CN TP.HCM', '1121', 'VND'),
             (@companyId, 'ACB', '1234567890', 'Ngân hàng TMCP Á Châu', 'CN Sài Gòn', '1121', 'VND');
            insert into jobs(company_id, code, name) values
             (@companyId, 'HD01', 'Hợp đồng cung cấp nội thất văn phòng'),
             (@companyId, 'HD02', 'Hợp đồng bảo trì thiết bị');
            insert into exchange_rates(currency, rate_date, rate) values ('USD', @start::date, 25400) on conflict do nothing;
            """, new { companyId, start });

        int P(string code) => conn.ExecuteScalar<int>("select id from partners where company_id = @companyId and code = @code", new { companyId, code });
        var bankVcb = await conn.ExecuteScalarAsync<int>("select id from bank_accounts where company_id = @companyId and code = 'VCB'", new { companyId });

        // Số dư đầu kỳ cân đối: Nợ 1111 + 1121 + 131 + 156 + 211 = Có 214 + 331 + 4111 + 4212
        await conn.ExecuteAsync("""
            insert into opening_balances(company_id, account, partner_id, debit, credit) values
             (@companyId, '1111', null, 150000000, 0),
             (@companyId, '1121', null, 850000000, 0),
             (@companyId, '131',  @kh1, 120000000, 0),
             (@companyId, '131',  @kh2,  80000000, 0),
             (@companyId, '1561', null, 400000000, 0),
             (@companyId, '2112', null, 600000000, 0),
             (@companyId, '2141', null, 0, 150000000),
             (@companyId, '331',  @ncc1, 0, 250000000),
             (@companyId, '4111', null, 0, 1500000000),
             (@companyId, '4211', null, 0, 300000000)
            """, new { companyId, kh1 = P("KH001"), kh2 = P("KH002"), ncc1 = P("NCC001") });

        var d = start;
        var list = new List<VoucherInput>
        {
            new("PT", null, d.AddDays(5), null, P("KH001"), null, null, "Nguyễn Văn An", "Thu tiền khách hàng An Phát",
                "VND", 1, null, "1111", 1, true, [new(null, "131", 50_000_000, "Thu nợ đầu kỳ", null, null)]),
            new("PC", null, d.AddDays(7), null, P("NCC002"), null, null, "Võ Thanh", "Chi trả tiền điện tháng 1",
                "VND", 1, null, "1111", 1, true,
                [new("6427", null, 4_500_000, "Tiền điện văn phòng", null, null), new("1331", null, 450_000, "Thuế GTGT", null, null)]),
            new("BC", null, d.AddDays(10), null, P("KH002"), null, null, null, "Công ty Minh Hoà chuyển khoản trả nợ",
                "VND", 1, bankVcb, null, 0, true, [new(null, "131", 80_000_000, "Thu nợ", null, null)]),
            new("BN", null, d.AddDays(12), null, P("NCC001"), null, null, null, "Trả tiền mua vật tư",
                "VND", 1, bankVcb, null, 0, true, [new("331", null, 150_000_000, "Thanh toán công nợ", null, null)]),
            new("PK", null, d.AddDays(15), null, P("KH003"), null, null, null, "Doanh thu dịch vụ bảo trì tháng 1",
                "VND", 1, null, null, 0, true,
                [new("131", "5113", 30_000_000, "Doanh thu dịch vụ", null, null), new("131", "33311", 3_000_000, "Thuế GTGT đầu ra", null, null)]),
            new("PC", null, d.AddDays(20), null, P("NV001"), null, null, "Nguyễn Thị Lan", "Tạm ứng đi công tác",
                "VND", 1, null, "1111", 0, true, [new("141", null, 10_000_000, "Tạm ứng công tác Đà Nẵng", null, null)]),
            new("PT", null, d.AddDays(35), null, P("KH003"), null, null, "Lê Minh", "Thu tiền dịch vụ bảo trì",
                "VND", 1, null, "1111", 1, false, [new(null, "131", 33_000_000, "Thu tiền hoá đơn dịch vụ", null, null)]),
        };
        foreach (var v in list) await vouchers.CreateAsync(companyId, adminId, v);
        logger.LogInformation("Đã thêm dữ liệu mẫu cho đơn vị {CompanyId}.", companyId);
    }
}
