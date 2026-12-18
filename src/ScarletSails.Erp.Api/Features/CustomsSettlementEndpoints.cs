using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Part">m = nguyên liệu, vật tư (mẫu 25); p = sản phẩm (mẫu 26).</param>
public sealed record CustomsOpeningInput(string Part, int ItemId, decimal Quantity);
public sealed record CustomsSettlementInput(string? Kind, DateTime FromDate, DateTime ToDate, string? CustomsOffice = null, string? Note = null, List<CustomsOpeningInput>? Openings = null);

/// <summary>Một mặt hàng nội bộ (ĐVT kho). OpeningFrom: prior = tồn cuối bản chốt kỳ trước, manual = nhập tay, ledger = cộng sổ trước kỳ. Book: tồn theo sổ cuối kỳ (cả nguồn khác).</summary>
public sealed record CustomsItemLine(string Part, int ItemId, string Code, string Name, string Unit, decimal Share, string OpeningFrom, decimal Opening, decimal In, decimal InReturn,
    decimal Out1, decimal Out2, decimal Out3, decimal Out4, decimal Closing, decimal Book);
/// <summary>Một dòng mẫu 25 / 26: gộp theo mã, ĐVT đã khai trên tờ khai, số lượng theo ĐVT hải quan.</summary>
public sealed record CustomsSettlementRow(int No, string Code, string Name, string Unit, decimal Opening, decimal In, decimal InReturn, decimal Out1, decimal Out2, decimal Out3, decimal Out4, decimal Closing,
    string Note, int[] Items);
public sealed record CustomsSettlementData(List<CustomsItemLine> Items, List<CustomsSettlementRow> Materials, List<CustomsSettlementRow> Products, List<string> Warnings, List<string> Errors);
/// <summary>Một biến động của mặt hàng trong kỳ, để xem chi tiết một dòng.</summary>
public sealed record CustomsMoveView(DateTime Date, string Ref, string Kind, string? CustomsType, string? CustomsNo, string Col, decimal Quantity);

/// <summary>
/// Báo cáo quyết toán nhập - xuất - tồn nộp hải quan (290), mẫu số 25 / 26 Phụ lục II Thông tư 38/2015/TT-BTC sửa bởi Thông tư 121/2025/TT-BTC.
/// Sản xuất xuất khẩu: sổ kho theo mã loại hình trên chứng từ. Gia công: sổ hàng của khách (271) của đơn nhận gia công có mã loại hình. Cách xếp cột ở <see cref="CustomsSettlement"/>.
/// </summary>
public static class CustomsSettlementEndpoints
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Head(int Id, string Kind, DateTime FromDate, DateTime ToDate, string? CustomsOffice, string? Note, string Openings, string Status, string? Snapshot, string? CreatedByName,
        string? FinalizedByName, DateTime? FinalizedAt);

    /// <summary>Biến động đã xếp cột (số lượng ĐVT kho, đã nhân phần nhập khẩu).</summary>
    private sealed record Move(string Part, int ItemId, DateTime Date, CustomsCol Col, decimal Qty, string Ref, string Kind, string? CustomsType, string? CustomsNo, string? Note);

    private static readonly Dictionary<CustomsCol, string> ColNames = new()
    {
        [CustomsCol.In] = "Nhập trong kỳ", [CustomsCol.InReturn] = "Nhập từ tái nhập", [CustomsCol.Out1] = "Tái xuất / tiêu thụ nội địa", [CustomsCol.Out2] = "Tiêu thụ nội địa / xuất khẩu",
        [CustomsCol.Out3] = "Xuất để sản xuất / xuất khác", [CustomsCol.Out4] = "Xuất khác",
    };

    private static string ColLabel(string part, CustomsCol c) => (part, c) switch
    {
        ("m", CustomsCol.In) => "25.10 Nhập trong kỳ", ("m", CustomsCol.Out1) => "25.11.1 Tái xuất", ("m", CustomsCol.Out2) => "25.11.2 Chuyển mục đích, tiêu thụ nội địa, tiêu huỷ",
        ("m", CustomsCol.Out3) => "25.11.3 Xuất để sản xuất", ("m", CustomsCol.Out4) => "25.11.4 Xuất khác",
        ("p", CustomsCol.In) => "26.10 Nhập từ sản xuất, gia công lại", ("p", CustomsCol.InReturn) => "26.10a Nhập từ tái nhập", ("p", CustomsCol.Out1) => "26.11.1 Chuyển mục đích, tiêu thụ nội địa, tiêu huỷ",
        ("p", CustomsCol.Out2) => "26.11.2 Xuất khẩu", ("p", CustomsCol.Out3) => "26.11.3 Xuất khác",
        _ => ColNames[c],
    };

    private static readonly Dictionary<string, string> TollKinds = new()
    {
        ["receive"] = "Khách giao vật tư", ["use"] = "Đưa vào sản xuất", ["restore"] = "Nhập lại từ xưởng", ["return"] = "Trả vật tư cho khách", ["loss"] = "Vật tư hỏng, mất",
        ["carry_out"] = "Chuyển sang đơn khác", ["carry_in"] = "Nhận từ đơn khác", ["keep"] = "Phần được giữ", ["deliver"] = "Giao thành phẩm", ["complete"] = "Báo hoàn thành",
    };

    private static async Task<Head> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>($"""
            select r.id as "Id", r.kind as "Kind", r.from_date::timestamp as "FromDate", r.to_date::timestamp as "ToDate", r.customs_office as "CustomsOffice", r.note as "Note", r.openings::text as "Openings",
                   r.status as "Status", r.snapshot::text as "Snapshot", cu.full_name as "CreatedByName", fu.full_name as "FinalizedByName", r.finalized_at::timestamp as "FinalizedAt"
            from customs_settlements r left join users cu on cu.id = r.created_by left join users fu on fu.id = r.finalized_by where r.id = @id and r.company_id = @companyId {(tx is null ? "" : "for update of r")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy báo cáo quyết toán.", 404);

    /// <summary>Bản đã chốt cùng loại hình kết thúc ngay trước kỳ này: tồn cuối kỳ của nó là tồn đầu kỳ này.</summary>
    private static async Task<(int Id, CustomsSettlementData Data)?> PriorAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Head r)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(int Id, string Snapshot)?>("""
            select id, snapshot::text from customs_settlements where company_id = @companyId and kind = @Kind and status = 'final' and to_date = @from::date - 1 order by id desc limit 1
            """, new { companyId, r.Kind, from = r.FromDate }, tx);
        return p is { } x ? (x.Id, JsonSerializer.Deserialize<CustomsSettlementData>(x.Snapshot, Json)!) : null;
    }

    /// <summary>Sản xuất xuất khẩu: biến động kho của vật tư đã nhập theo E31, sản phẩm đã xuất theo E62 / tái nhập. Share: phần nhập khẩu của vật tư cả hai nguồn.</summary>
    private static async Task<(List<Move> Moves, Dictionary<int, decimal> Share, Dictionary<int, decimal> Book)> StockMovesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Head r,
        HashSet<int> extraM, HashSet<int> extraP, List<string> warnings)
    {
        var imports = CustomsSettlement.ImportCodes[r.Kind];
        var exports = CustomsSettlement.ExportCodes[r.Kind];
        var p = new { companyId, to = r.ToDate, from = r.FromDate, imports, exports, a31 = CustomsSettlement.ReimportCode };
        var mats = (await conn.QueryAsync<int>("""
            select distinct t.item_id from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('MH', 'NK') and v.customs_type = any(@imports) and v.posting_date <= @to::date and t.item_id is not null
            """, p, tx)).Concat(extraM).ToHashSet();
        var prods = (await conn.QueryAsync<int>("""
            select distinct t.item_id from vouchers v join trade_lines t on t.voucher_id = v.id left join trade_lines st on st.id = t.source_line_id left join vouchers sv on sv.id = st.voucher_id
            where v.company_id = @companyId and v.status = 'posted' and v.posting_date <= @to::date and t.item_id is not null
              and ((v.voucher_type = 'HD' and v.customs_type = any(@exports)) or (v.voucher_type = 'TL' and (v.customs_type = @a31 or sv.customs_type = any(@exports))))
            """, p, tx)).Concat(extraP).ToHashSet();
        var all = mats.Concat(prods).Distinct().ToArray();
        var raw = (await conn.QueryAsync<(int ItemId, DateTime Date, string Type, string? Header, string? Customs, string? Source, bool ForProd, decimal QtyIn, decimal QtyOut, string No, string? CustomsNo)>("""
            select se.item_id, se.posting_date::timestamp, se.voucher_type, v.header_account, v.customs_type, sv.customs_type,
                   (v.production_order_id is not null or v.header_account like '621%' or v.header_account like '154%'), se.qty_in, se.qty_out, se.voucher_no, v.customs_no
            from stock_entries se join vouchers v on v.id = se.voucher_id join trade_lines t on t.id = se.trade_line_id
            left join trade_lines st on st.id = t.source_line_id left join vouchers sv on sv.id = st.voucher_id
            where se.company_id = @companyId and se.posting_date <= @to::date and se.item_id = any(@all)
            union all
            select o.item_id, '0001-01-01'::timestamp, 'DK', null, null, null, false, sum(o.quantity), 0, 'Tồn đầu kỳ', null
            from item_openings o where o.company_id = @companyId and o.item_id = any(@all) group by o.item_id having sum(o.quantity) <> 0
            """, new { companyId, to = r.ToDate, all }, tx)).ToList();

        // Phần nhập khẩu của vật tư: như bảng định mức (264) — chọn ở thẻ Mã khai hải quan, không chọn thì theo lượng đã mua từng nguồn.
        var items = await CustomsNormEndpoints.ItemsAsync(conn, tx, companyId, [.. mats]);
        var bought = await CustomsNormEndpoints.PurchasesAsync(conn, tx, companyId, r.ToDate);
        var share = new Dictionary<int, decimal>();
        List<string> mixed = [], domestic = [];
        foreach (var it in items.Values)
        {
            var (source, percent) = CustomsNormEndpoints.SourceOf(it, bought);
            share[it.Id] = source == "mixed" ? percent / 100 : 1;
            if (source == "mixed") mixed.Add($"{it.Code} {percent.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}%");
            if (it.Source == "domestic") domestic.Add(it.Code);
        }
        if (mixed.Count > 0)
            warnings.Add($"Vật tư vừa nhập khẩu vừa mua trong nước: số xuất lấy theo phần nhập khẩu ({string.Join(", ", mixed.Take(8))}{(mixed.Count > 8 ? "…" : "")}). Sửa tỷ lệ ở thẻ Mã khai hải quan của màn Định mức thực tế nộp hải quan.");
        if (domestic.Count > 0)
            warnings.Add($"Vật tư khai nguồn mua trong nước nhưng có chứng từ nhập theo loại hình {string.Join(", ", imports)}: {string.Join(", ", domestic.Take(8))}. Kiểm tra lại nguồn ở thẻ Mã khai hải quan.");

        var moves = new List<Move>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        var book = new Dictionary<int, decimal>();
        foreach (var x in raw)
        {
            book[x.ItemId] = book.GetValueOrDefault(x.ItemId) + x.QtyIn - x.QtyOut;
            var kind = x.Type == "DK" ? "Tồn đầu kỳ khai khi bắt đầu dùng" : TradeTypes.IsTrade(x.Type) ? TradeTypes.Get(x.Type).Name : x.Type;
            if (mats.Contains(x.ItemId))
            {
                var m = x.Type == "DK" ? (CustomsCol.In, true) : CustomsSettlement.Material(new(x.Type, x.Header, x.Customs, x.Source, x.ForProd, x.QtyIn, x.QtyOut), r.Kind);
                if (m is var (col, scaled))
                    moves.Add(new("m", x.ItemId, x.Date, col, (x.QtyIn + x.QtyOut) * (scaled ? share.GetValueOrDefault(x.ItemId, 1) : 1), x.No, kind, x.Customs, x.CustomsNo, null));
            }
            if (prods.Contains(x.ItemId))
            {
                var c = x.Type == "DK" ? CustomsCol.In : CustomsSettlement.Product(new(x.Type, x.Header, x.Customs, x.Source, x.ForProd, x.QtyIn, x.QtyOut), r.Kind);
                if (c is { } col)
                    moves.Add(new("p", x.ItemId, x.Date, col, x.QtyIn + x.QtyOut, x.No, kind, x.Customs, x.CustomsNo,
                        col == CustomsCol.InReturn && x.CustomsNo is { } cn ? $"Tờ khai tái nhập {cn}" : null));
                else if (x.QtyIn > 0 && x.Type != "CK" && x.Date >= r.FromDate) skipped.Add(x.No);
            }
        }
        if (skipped.Count > 0)
            warnings.Add($"{skipped.Count} chứng từ nhập sản phẩm không từ sản xuất, không phải tái nhập nên không vào mẫu 26: {string.Join(", ", skipped.Take(6))}{(skipped.Count > 6 ? "…" : "")}.");

        var gcCodes = CustomsSettlement.ImportCodes[CustomsSettlement.Gc].Concat(CustomsSettlement.ExportCodes[CustomsSettlement.Gc]).ToArray();
        var gc = r.Kind != CustomsSettlement.Sxxk ? 0 : await conn.ExecuteScalarAsync<int>("""
            select count(*)::int from vouchers where company_id = @companyId and status = 'posted' and customs_type = any(@gcCodes) and posting_date between @from::date and @to::date
            """, new { companyId, gcCodes, from = r.FromDate, to = r.ToDate }, tx);
        if (gc > 0)
            warnings.Add($"{gc} chứng từ kho mang mã loại hình gia công: báo cáo loại hình gia công lấy từ sổ hàng của khách (đơn nhận gia công có mã loại hình), không lấy từ sổ kho.");
        return (moves, share, book);
    }

    /// <summary>Gia công: sổ hàng của khách và báo hoàn thành của lệnh sản xuất thuộc đơn nhận gia công có mã loại hình.</summary>
    private static async Task<(List<Move> Moves, Dictionary<int, decimal> Book)> TollMovesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Head r, List<string> errors)
    {
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_orders where company_id = @companyId and customs_type is not null and status <> 'cancelled')", new { companyId }, tx))
            errors.Add("Chưa có đơn nhận gia công nào ghi mã loại hình (E21): mở đơn ở Nhận gia công cho khách và chọn mã loại hình của hợp đồng gia công với thương nhân nước ngoài.");
        var raw = await conn.QueryAsync<(int ItemId, DateTime Date, string Kind, decimal Qty, string No, string? Reason, string Order)>("""
            select l.item_id, d.doc_date::timestamp, d.kind, l.quantity, d.doc_no, d.reason, o.order_no
            from toll_docs d join toll_doc_lines l on l.doc_id = d.id join toll_orders o on o.id = d.order_id
            where d.company_id = @companyId and o.customs_type is not null and o.status <> 'cancelled' and d.doc_date <= @to::date and d.kind <> 'scrap'
            union all
            select l.item_id, c.completion_date::timestamp, 'complete', c.quantity, po.code, null, o.order_no
            from production_completions c join production_order_lines l on l.id = c.line_id join production_orders po on po.id = c.order_id join toll_orders o on o.id = po.toll_order_id
            where o.company_id = @companyId and o.customs_type is not null and o.status <> 'cancelled' and po.status <> 'cancelled' and not po.is_rework and c.completion_date <= @to::date
            """, new { companyId, to = r.ToDate }, tx);
        var moves = new List<Move>();
        var book = new Dictionary<int, decimal>();
        foreach (var x in raw)
        {
            var part = x.Kind is "deliver" or "complete" ? "p" : "m";
            var col = x.Kind == "complete" ? CustomsCol.In : CustomsSettlement.Toll(x.Kind);
            if (col is not { } c) continue;
            var inbound = c is CustomsCol.In or CustomsCol.InReturn;
            book[x.ItemId] = book.GetValueOrDefault(x.ItemId) + (inbound ? x.Qty : -x.Qty);
            moves.Add(new(part, x.ItemId, x.Date, c, x.Qty, x.No, $"{TollKinds.GetValueOrDefault(x.Kind, x.Kind)} · đơn {x.Order}", null, null,
                x.Kind == "loss" && x.Date >= r.FromDate ? $"Hỏng, mất {x.Date:dd'/'MM'/'yyyy}{(x.Reason is { } rs ? ": " + rs : "")}" : null));
        }
        return (moves, book);
    }

    private static async Task<(List<Move> Moves, CustomsSettlementData Data)> BuildAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Head r)
    {
        List<string> warnings = [], errors = [];
        var prior = await PriorAsync(conn, tx, companyId, r);
        var priorLines = prior?.Data.Items ?? [];
        var openings = (JsonSerializer.Deserialize<List<CustomsOpeningInput>>(r.Openings, Json) ?? []);
        var extraM = priorLines.Where(x => x.Part == "m").Select(x => x.ItemId).Concat(openings.Where(o => o.Part == "m").Select(o => o.ItemId)).ToHashSet();
        var extraP = priorLines.Where(x => x.Part == "p").Select(x => x.ItemId).Concat(openings.Where(o => o.Part == "p").Select(o => o.ItemId)).ToHashSet();

        List<Move> moves;
        Dictionary<int, decimal> share = [], book;
        if (r.Kind == CustomsSettlement.Gc) (moves, book) = await TollMovesAsync(conn, tx, companyId, r, errors);
        else (moves, share, book) = await StockMovesAsync(conn, tx, companyId, r, extraM, extraP, warnings);

        if (prior is null && !openings.Any() && moves.Any(m => m.Date < r.FromDate))
            warnings.Add("Chưa có báo cáo đã chốt của kỳ liền trước: tồn đầu kỳ đang cộng theo sổ. Lần đầu báo cáo, nhập tồn đầu kỳ đã chốt với cơ quan hải quan nếu khác.");

        var lines = new List<CustomsItemLine>();
        var ids = moves.Select(m => m.ItemId).Concat(extraM).Concat(extraP).Distinct().ToArray();
        var items = await CustomsNormEndpoints.ItemsAsync(conn, tx, companyId, ids);
        foreach (var part in new[] { "m", "p" })
        {
            var mine = moves.Where(m => m.Part == part).ToList();
            var pri = priorLines.Where(x => x.Part == part).ToDictionary(x => x.ItemId, x => x.Closing);
            var open = openings.Where(o => o.Part == part).GroupBy(o => o.ItemId).ToDictionary(g => g.Key, g => g.Last().Quantity);
            var scope = part == "m" ? extraM : extraP;
            foreach (var b in CustomsSettlement.Ledger(mine.Select(m => (m.ItemId, m.Date, m.Col, m.Qty)), r.FromDate, r.ToDate, pri, open, scope))
            {
                if (!items.TryGetValue(b.ItemId, out var it)) continue;
                var from = pri.ContainsKey(b.ItemId) ? "prior" : open.ContainsKey(b.ItemId) ? "manual" : "ledger";
                lines.Add(new(part, b.ItemId, it.Code, it.Name, it.Unit, share.GetValueOrDefault(b.ItemId, 1), from, b.Opening, b.In, b.InReturn, b.Out1, b.Out2, b.Out3, b.Out4, b.Closing,
                    decimal.Round(book.GetValueOrDefault(b.ItemId), 6)));
            }
        }

        // Gộp theo mã, ĐVT đã khai trên tờ khai (Điều 60: mã khác mã quản trị sản xuất thì lập bảng quy đổi — thẻ Mã khai hải quan).
        List<CustomsSettlementRow> Form(string part)
        {
            var notes = moves.Where(m => m.Part == part && m.Note is not null && m.Date >= r.FromDate && m.Date <= r.ToDate).ToLookup(m => m.ItemId, m => m.Note!);
            var no = 0;
            return [.. lines.Where(l => l.Part == part).GroupBy(l => (items[l.ItemId].FormCode, items[l.ItemId].FormUnit)).OrderBy(g => g.Key.FormCode, StringComparer.Ordinal).Select(g =>
            {
                decimal S(Func<CustomsItemLine, decimal> f) => decimal.Round(g.Sum(l => f(l) * items[l.ItemId].Factor), 6, MidpointRounding.AwayFromZero);
                var note = string.Join("; ", g.SelectMany(l => notes[l.ItemId]).Distinct().Take(10));
                return new CustomsSettlementRow(++no, g.Key.FormCode, items[g.First().ItemId].FormName, g.Key.FormUnit, S(l => l.Opening), S(l => l.In), S(l => l.InReturn), S(l => l.Out1), S(l => l.Out2),
                    S(l => l.Out3), S(l => l.Out4), S(l => l.Closing), note, [.. g.Select(l => l.ItemId)]);
            })];
        }
        var mats = Form("m");
        var prods = Form("p");
        foreach (var x in mats.Concat(prods).Where(x => x.Closing < 0))
            errors.Add($"{x.Code}: tồn cuối kỳ âm ({x.Closing.ToString("#,##0.######", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} {x.Unit}). Kiểm tra tồn đầu kỳ, mã loại hình trên chứng từ nhập hoặc tỷ lệ nhập khẩu.");
        if (mats.Count == 0 && prods.Count == 0)
            errors.Add(r.Kind == CustomsSettlement.Gc ? "Kỳ này không có số liệu hàng của khách." : "Chưa có chứng từ nhập vật tư theo loại hình E31 hoặc hoá đơn xuất khẩu theo loại hình E62 nào ghi sổ tới hết kỳ.");
        var off = lines.Where(l => l.Share == 1 && l.OpeningFrom == "ledger" && l.Closing != l.Book && (r.Kind == CustomsSettlement.Gc || l.Part == "m")).Select(l => l.Code).ToList();
        if (off.Count > 0)
            warnings.Add($"Tồn cuối kỳ khác tồn theo sổ ({string.Join(", ", off.Take(8))}{(off.Count > 8 ? "…" : "")}): có nhập không thuộc loại hình (mua trong nước, nhập kinh doanh…) hoặc xuất không thuộc báo cáo. Xem chi tiết dòng.");
        var drafts = await conn.ExecuteScalarAsync<int>("""
            select count(*)::int from vouchers where company_id = @companyId and status = 'draft' and customs_type is not null and posting_date between @from::date and @to::date
            """, new { companyId, from = r.FromDate, to = r.ToDate }, tx);
        if (drafts > 0) warnings.Add($"{drafts} chứng từ nháp có mã loại hình trong kỳ chưa ghi sổ nên chưa vào báo cáo.");
        return (moves, new(lines, mats, prods, warnings, errors));
    }

    private static async Task<CustomsSettlementData> DataAsync(NpgsqlConnection conn, int companyId, Head r)
        => r.Snapshot is { } s ? JsonSerializer.Deserialize<CustomsSettlementData>(s, Json)! : (await BuildAsync(conn, null, companyId, r)).Data;

    private static string CheckInput(CustomsSettlementInput i)
    {
        var kind = i.Kind?.Trim().ToLowerInvariant() ?? CustomsSettlement.Sxxk;
        if (kind is not (CustomsSettlement.Gc or CustomsSettlement.Sxxk)) throw new ErpException("Loại hình báo cáo là gia công (gc) hoặc sản xuất xuất khẩu (sxxk).");
        if (i.ToDate.Date < i.FromDate.Date) throw new ErpException("Đến ngày phải sau từ ngày.");
        if (i.ToDate.Date > i.FromDate.Date.AddMonths(15)) throw new ErpException("Kỳ báo cáo là một năm tài chính, dài nhất 15 tháng.");
        foreach (var o in i.Openings ?? [])
        {
            if (o.Part is not ("m" or "p")) throw new ErpException("Tồn đầu kỳ: phần phải là m (nguyên liệu) hoặc p (sản phẩm).");
            if (o.Quantity < 0) throw new ErpException("Tồn đầu kỳ không được âm.");
        }
        return kind;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/customs-settlements").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok((await conn.QueryAsync<(int Id, string Kind, DateTime From, DateTime To, string? Note, string Status, string? By)>("""
                select r.id, r.kind, r.from_date::timestamp, r.to_date::timestamp, r.note, r.status, u.full_name from customs_settlements r left join users u on u.id = r.created_by
                where r.company_id = @companyId order by r.to_date desc, r.kind desc, r.id desc
                """, new { companyId = ctx.CompanyId() })).Select(r => new
            {
                id = r.Id, kind = r.Kind, kind_name = CustomsSettlement.KindName(r.Kind), from_date = r.From, to_date = r.To, note = r.Note, status = r.Status, created_by_name = r.By, deadline = CustomsSettlement.Deadline(r.To),
            }));
        }).RequirePerm(Perm.VoucherView);

        // Gợi ý mã loại hình theo loại chứng từ (ô Mã loại hình trên chứng từ hàng, đơn nhận gia công).
        g.MapGet("/types", () => Results.Ok(CustomsSettlement.Suggestions.ToDictionary(x => x.Key, x => x.Value.Select(v => new { code = v.Code, name = v.Name }))));

        g.MapPost("", async (HttpContext ctx, Db db, CustomsSettlementInput i) =>
        {
            var kind = CheckInput(i);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from customs_settlements where company_id = @companyId and kind = @kind and from_date <= @t::date and to_date >= @f::date)
                    """, new { companyId, kind, f = i.FromDate.Date, t = i.ToDate.Date }, tx))
                throw new ErpException($"Đã có báo cáo quyết toán loại hình {CustomsSettlement.KindName(kind).ToLowerInvariant()} trùng kỳ này.", 409);
            var office = CustomsNormEndpoints.Clean(i.CustomsOffice, 20, "Mã hải quan nơi nộp") ?? await conn.ExecuteScalarAsync<string?>("""
                select customs_office from (select customs_office, created_at from customs_settlements where company_id = @companyId and customs_office is not null
                                            union all select customs_office, created_at from customs_norm_reports where company_id = @companyId and customs_office is not null) x order by created_at desc limit 1
                """, new { companyId }, tx);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into customs_settlements(company_id, kind, from_date, to_date, customs_office, note, created_by) values (@companyId, @kind, @f::date, @t::date, @office, @note, @userId) returning id
                """, new { companyId, kind, f = i.FromDate.Date, t = i.ToDate.Date, office, note = CustomsNormEndpoints.Clean(i.Note, 500, "Ghi chú"), userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "customs_settlements", id, $"{CustomsSettlement.KindName(kind)} {i.FromDate:dd'/'MM'/'yyyy} – {i.ToDate:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var d = await DataAsync(conn, companyId, r);
            var c = await conn.QuerySingleAsync<(string Name, string? TaxCode)>("select name, tax_code from companies where id = @companyId", new { companyId });
            return Results.Ok(new
            {
                id, kind = r.Kind, kind_name = CustomsSettlement.KindName(r.Kind), from_date = r.FromDate, to_date = r.ToDate, customs_office = r.CustomsOffice, note = r.Note, status = r.Status,
                created_by_name = r.CreatedByName, finalized_by_name = r.FinalizedByName, finalized_at = r.FinalizedAt, deadline = CustomsSettlement.Deadline(r.ToDate), company_name = c.Name, tax_code = c.TaxCode,
                openings = JsonSerializer.Deserialize<List<CustomsOpeningInput>>(r.Openings, Json), items = d.Items, materials = d.Materials, products = d.Products, warnings = d.Warnings, errors = d.Errors,
            });
        }).RequirePerm(Perm.VoucherView);

        // Biến động trong kỳ của một mặt hàng (bản nháp tính theo sổ hiện tại; bản đã chốt cũng tính theo sổ hiện tại để đối chiếu).
        g.MapGet("/{id:int}/moves", async (HttpContext ctx, Db db, int id, string part, int itemId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var (moves, _) = await BuildAsync(conn, null, companyId, r);
            return Results.Ok(moves.Where(m => m.Part == part && m.ItemId == itemId && m.Date >= r.FromDate && m.Date <= r.ToDate).OrderBy(m => m.Date).ThenBy(m => m.Ref, StringComparer.Ordinal)
                .Select(m => new CustomsMoveView(m.Date, m.Ref, m.Kind, m.CustomsType, m.CustomsNo, ColLabel(part, m.Col), decimal.Round(m.Qty, 6))));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, CustomsSettlementInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id);
            CheckInput(i with { Kind = r.Kind });
            if (r.Status != "draft") throw new ErpException("Báo cáo đã chốt: mở lại trước khi sửa.", 409);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from customs_settlements where company_id = @companyId and kind = @Kind and id <> @id and from_date <= @t::date and to_date >= @f::date)
                    """, new { companyId, r.Kind, id, f = i.FromDate.Date, t = i.ToDate.Date }, tx))
                throw new ErpException("Kỳ báo cáo trùng với báo cáo khác cùng loại hình.", 409);
            var openings = (i.Openings ?? []).GroupBy(o => (o.Part, o.ItemId)).Select(x => x.Last()).ToList();
            await conn.ExecuteAsync("""
                update customs_settlements set from_date = @f::date, to_date = @t::date, customs_office = @office, note = @note, openings = @openings::jsonb where id = @id
                """, new { id, f = i.FromDate.Date, t = i.ToDate.Date, office = CustomsNormEndpoints.Clean(i.CustomsOffice, 20, "Mã hải quan nơi nộp"), note = CustomsNormEndpoints.Clean(i.Note, 500, "Ghi chú"),
                    openings = JsonSerializer.Serialize(openings, Json) }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Chốt: giữ ảnh chụp để lưu hồ sơ; tồn cuối kỳ thành tồn đầu kỳ của bản kỳ sau. Bản kỳ trước cùng loại hình còn nháp thì chốt trước.
        g.MapPost("/{id:int}/finalize", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id);
            if (r.Status != "draft") throw new ErpException("Báo cáo đã chốt.", 409);
            if (await conn.ExecuteScalarAsync<DateTime?>("""
                    select max(to_date)::timestamp from customs_settlements where company_id = @companyId and kind = @Kind and status = 'draft' and to_date < @from::date
                    """, new { companyId, r.Kind, from = r.FromDate }, tx) is DateTime earlier)
                throw new ErpException($"Báo cáo kỳ trước (đến {earlier:dd'/'MM'/'yyyy}) cùng loại hình chưa chốt: chốt kỳ trước trước để tồn đầu kỳ này đúng.", 409);
            var (_, d) = await BuildAsync(conn, tx, companyId, r);
            if (d.Errors.Count > 0) throw new ErpException("Chưa chốt được: " + string.Join(" ", d.Errors));
            await conn.ExecuteAsync("update customs_settlements set status = 'final', snapshot = @s::jsonb, finalized_by = @userId, finalized_at = now() where id = @id",
                new { id, userId, s = JsonSerializer.Serialize(d, Json) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "finalize", "customs_settlements", id, $"{d.Materials.Count} dòng nguyên liệu, {d.Products.Count} dòng sản phẩm");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id);
            if (r.Status != "final") throw new ErpException("Báo cáo chưa chốt.", 409);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from customs_settlements where company_id = @companyId and kind = @Kind and status = 'final' and from_date = @to::date + 1)
                    """, new { companyId, r.Kind, to = r.ToDate }, tx))
                throw new ErpException("Báo cáo kỳ sau đã chốt và lấy tồn đầu kỳ từ báo cáo này: mở lại kỳ sau trước.", 409);
            await conn.ExecuteAsync("update customs_settlements set status = 'draft', snapshot = null, finalized_by = null, finalized_at = null where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "reopen", "customs_settlements", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from customs_settlements where id = @id and company_id = @companyId and status = 'draft'", new { id, companyId }) == 0)
                throw new ErpException("Chỉ xoá được báo cáo chưa chốt.", 409);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "customs_settlements", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var d = await DataAsync(conn, companyId, r);
            var c = await conn.QuerySingleAsync<(string Name, string? TaxCode)>("select name, tax_code from companies where id = @companyId", new { companyId });
            return Results.File(Workbook(c.Name, c.TaxCode, r, d), Excel.ContentType, $"Quyet-toan-hai-quan-{r.Kind}-{r.ToDate:yyyy}{(r.Status == "final" ? "" : "-nhap")}.xlsx");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Form);
    }

    /// <summary>Hai trang theo chỉ tiêu thông tin mẫu số 25, 26 Phụ lục II (đầu cột ghi số chỉ tiêu) để đối chiếu, nhập vào phần mềm khai hải quan.</summary>
    private static byte[] Workbook(string company, string? taxCode, Head r, CustomsSettlementData d)
    {
        using var wb = new XLWorkbook();
        void Sheet(string name, string form, string title, string p, List<CustomsSettlementRow> rows, bool product)
        {
            var ws = wb.Worksheets.Add(name);
            ws.Style.Font.SetFontName("Times New Roman").Font.SetFontSize(11);
            ws.Cell(1, 1).SetValue($"{form} Phụ lục II Thông tư 38/2015/TT-BTC (sửa đổi bởi Thông tư 121/2025/TT-BTC)").Style.Font.SetItalic();
            ws.Cell(2, 1).SetValue(title);
            ws.Range(2, 1, 2, 13).Merge().Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(3, 1).SetValue($"Kỳ báo cáo: từ ngày {r.FromDate:dd'/'MM'/'yyyy} đến ngày {r.ToDate:dd'/'MM'/'yyyy}");
            ws.Range(3, 1, 3, 13).Merge().Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            string[] head = [$"({p}.1) Mã hải quan: {r.CustomsOffice}", $"({p}.2) Mã tổ chức, cá nhân: {taxCode}", $"({p}.3) Tên tổ chức, cá nhân: {company}",
                $"({p}.4) Loại hình báo cáo: {CustomsSettlement.KindName(r.Kind)}", $"({p}.5) Ghi chú khác: {r.Note}"];
            for (var k = 0; k < head.Length; k++) ws.Cell(5 + k, 1).SetValue(head[k]);
            string[] cols = product
                ? ["Stt", "(26.6) Mã sản phẩm", "(26.7) Tên sản phẩm", "(26.8) Đơn vị tính", "(26.9) Tồn kho đầu kỳ", "(26.10) Nhập kho từ sản xuất, gia công lại", "(26.10a) Nhập kho từ nguồn tái nhập",
                   "(26.11) Xuất kho trong kỳ", "(26.11.1) Thay đổi mục đích sử dụng, tiêu thụ nội địa, tiêu huỷ", "(26.11.2) Xuất khẩu", "(26.11.3) Xuất kho khác", "(26.12) Tồn kho cuối kỳ", "(26.13) Ghi chú"]
                : ["Stt", "(25.6) Mã nguyên liệu, vật tư", "(25.7) Tên nguyên liệu, vật tư", "(25.8) Đơn vị tính", "(25.9) Tồn kho đầu kỳ", "(25.10) Nhập trong kỳ", "(25.11) Xuất kho trong kỳ",
                   "(25.11.1) Tái xuất", "(25.11.2) Chuyển mục đích sử dụng, tiêu thụ nội địa, tiêu huỷ", "(25.11.3) Xuất kho để sản xuất", "(25.11.4) Xuất kho khác", "(25.12) Tồn kho cuối kỳ", "(25.13) Ghi chú"];
            const int top = 11;
            for (var k = 0; k < cols.Length; k++) ws.Cell(top, k + 1).SetValue(cols[k]);
            ws.Range(top, 1, top, cols.Length).Style.Font.SetBold().Alignment.SetWrapText().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            var n = top + 1;
            foreach (var x in rows)
            {
                decimal[] nums = product ? [x.Opening, x.In, x.InReturn, x.Out1 + x.Out2 + x.Out3, x.Out1, x.Out2, x.Out3, x.Closing] : [x.Opening, x.In, x.Out1 + x.Out2 + x.Out3 + x.Out4, x.Out1, x.Out2, x.Out3, x.Out4, x.Closing];
                ws.Cell(n, 1).SetValue(x.No);
                ws.Cell(n, 2).SetValue(x.Code);
                ws.Cell(n, 3).SetValue(x.Name);
                ws.Cell(n, 4).SetValue(x.Unit);
                for (var k = 0; k < nums.Length; k++) ws.Cell(n, 5 + k).SetValue(nums[k]).Style.NumberFormat.SetFormat("#,##0.######");
                ws.Cell(n, 13).SetValue(x.Note);
                n++;
            }
            ws.Range(top, 1, Math.Max(top, n - 1), cols.Length).Style.Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorder(XLBorderStyleValues.Thin);
            n++;
            ws.Cell(n, 3).SetValue("NGƯỜI LẬP").Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(n + 1, 3).SetValue("(Ký, ghi rõ họ tên)").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(n, 9).SetValue("NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT CỦA TỔ CHỨC, CÁ NHÂN").Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(n + 1, 9).SetValue("(Ký, đóng dấu, ghi rõ họ tên)").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            double[] widths = [6, 18, 30, 10, 14, 14, 14, 14, 18, 14, 14, 14, 30];
            for (var k = 0; k < widths.Length; k++) ws.Column(k + 1).Width = widths[k];
            ws.Row(top).Height = 60;
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.FitToPages(1, 0);
        }
        Sheet("Mau25", "Mẫu số 25", "BÁO CÁO QUYẾT TOÁN NHẬP - XUẤT - TỒN KHO NGUYÊN LIỆU, VẬT TƯ NHẬP KHẨU", "25", d.Materials, false);
        Sheet("Mau26", "Mẫu số 26", "BÁO CÁO QUYẾT TOÁN NHẬP - XUẤT - TỒN KHO SẢN PHẨM XUẤT KHẨU", "26", d.Products, true);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
