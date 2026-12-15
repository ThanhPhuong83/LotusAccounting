using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình trợ lý AI lập chứng từ (218, 219) của một đơn vị. Không có dòng = tắt.</summary>
/// <param name="Schedules">Cho phép người dùng đặt lịch hỏi trợ lý (220).</param>
public sealed record AiAgentSettings(bool Enabled, string[] Actions, string[] VoucherTypes, decimal? MaxAmount, int PendingHours, bool Schedules = false)
{
    public static readonly AiAgentSettings Off = new(false, [AiAgentRules.VoucherDraft], AiAgentRules.DefaultVoucherTypes, null, AiAgentRules.DefaultPendingHours);
    public bool Allows(string kind) => Enabled && Actions.Contains(kind);
}

/// <param name="DebitAccount">Phiếu thu / báo có: bỏ qua (TK Nợ là TK tiền ở đầu phiếu).</param>
/// <param name="CreditAccount">Phiếu chi / báo nợ: bỏ qua (TK Có là TK tiền ở đầu phiếu).</param>
public sealed record ProposedLine(string? DebitAccount, string? CreditAccount, decimal Amount, string? Description, string? PartnerCode);

/// <summary>Chứng từ tiền / phiếu kế toán mô hình đề xuất (chưa đối chiếu danh mục). Luôn lưu nháp.</summary>
/// <param name="Currency">VND hoặc mã ngoại tệ (219); số tiền dòng theo nguyên tệ.</param>
public sealed record VoucherProposal(string VoucherType, DateTime Date, string Description, string? PartnerCode, string? BankAccount, string? HeaderAccount,
    List<ProposedLine> Lines, string Currency = "VND", decimal ExchangeRate = 1m)
{
    public decimal Total => Lines.Sum(l => l.Amount);
    public decimal TotalVnd => decimal.Round(Total * ExchangeRate, 0);
}

public sealed record ProposedTradeLine(string ItemCode, decimal Quantity, decimal? UnitPrice, decimal? DiscountRate, decimal? VatRate, string? WarehouseCode, string? Description);

/// <summary>Hoá đơn bán (HD) / mua (MH) mô hình đề xuất (219). Giá trước thuế, theo loại tiền của hoá đơn.</summary>
/// <param name="ContraAccount">NK / XK (223): TK đối ứng ở đầu phiếu (trống = mặc định của loại phiếu: 154 / 621).</param>
/// <param name="SourceVoucherNo">TL / TM (221): số hoá đơn bán / mua gốc — dòng hàng trả lại khớp dòng cùng mã hàng của hoá đơn gốc.</param>
public sealed record TradeProposal(string VoucherType, DateTime Date, string? PartnerCode, string? Description, string? WarehouseCode,
    string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate, List<ProposedTradeLine> Lines, string Currency = "VND", decimal ExchangeRate = 1m,
    string? SourceVoucherNo = null, string? ContraAccount = null)
{
    /// <summary>Ước tính (trước chiết khấu, chưa thuế) để so mức tối đa trước khi chạy thử; số chính xác lấy sau khi chạy thử.</summary>
    public decimal EstimateVnd => decimal.Round(Lines.Sum(l => l.Quantity * (l.UnitPrice ?? 0) * (1 + (l.VatRate ?? 0) / 100m)) * ExchangeRate, 0);
}

/// <summary>Đơn đặt hàng (SO) / đơn mua hàng (PO) / báo giá (QT) nháp (221).</summary>
public sealed record OrderProposal(string Kind, DateTime Date, DateTime? DeliveryDate, DateTime? ValidUntil, string PartnerCode, string? Description,
    List<ProposedTradeLine> Lines, string Currency = "VND", decimal ExchangeRate = 1m)
{
    public decimal EstimateVnd => decimal.Round(Lines.Sum(l => l.Quantity * (l.UnitPrice ?? 0) * (1 + (l.VatRate ?? 0) / 100m)) * ExchangeRate, 0);
}

public sealed record PartnerProposal(string Code, string Name, bool IsCustomer, bool IsSupplier, bool IsEmployee, string? TaxCode, string? Address,
    string? Phone, string? Email, string? ContactPerson, int? PaymentTermsDays, string? Note);

public sealed record ItemProposal(string Code, string Name, string Unit, string ItemType, decimal? VatRate, decimal? SalePrice, decimal? PurchasePrice, string? Note);

/// <summary>Việc chăm sóc khách (hoạt động CRM) mô hình đề xuất (234). Hạn theo giờ Việt Nam (DueLocal); gắn khách / cơ hội / khách tiềm năng theo mã.</summary>
public sealed record CrmActivityProposal(string Kind, string Subject, DateTime? DueLocal, string? Note, string? PartnerCode, string? OpportunityCode, string? LeadCode,
    string? AssigneeUsername, string? ContactName = null);

/// <summary>Phiếu yêu cầu / khiếu nại mô hình đề xuất (234). Khách theo mã hoặc tên người yêu cầu (khách lẻ).</summary>
public sealed record CrmCaseProposal(string Subject, string? Description, string? Category, string Priority, string Channel, string? PartnerCode,
    string? RequesterName, string? RequesterPhone, string? RequesterEmail, string? OwnerUsername, string? OrderNo, string? VoucherNo, string? ContactName = null);

/// <summary>Chuyển giai đoạn cơ hội (235). Stage = mã giai đoạn trong quy trình của cơ hội (won / lost cố định).</summary>
public sealed record CrmStageProposal(string OpportunityCode, string Stage, string? LostReason);

/// <summary>Cập nhật phiếu yêu cầu (235): trao đổi với khách / ghi chú nội bộ và / hoặc đổi trạng thái (trao đổi ghi trước).</summary>
public sealed record CrmCaseUpdateProposal(string CaseCode, string? Message, bool Internal, string? Status, string? StatusNote);

/// <summary>Chuyển khách tiềm năng thành khách hàng (238): khách có sẵn theo mã hoặc tạo khách mới; tuỳ chọn người liên hệ, cơ hội.</summary>
public sealed record CrmLeadConvertProposal(string LeadCode, string? PartnerCode, bool CreateContact, bool CreateOpportunity, string? OpportunityName,
    decimal? ExpectedValue, DateTime? ExpectedClose);

/// <summary>Khách tiềm năng mới (235).</summary>
public sealed record CrmLeadProposal(string? FullName, string? CompanyName, string? Title, string? TaxCode, string? Phone, string? Email, string? Address,
    string? Source, string? Interest, decimal? ExpectedValue, string? OwnerUsername, string? Note);

/// <summary>
/// Quy tắc trợ lý AI lập chứng từ: mô hình chỉ ĐỀ XUẤT; thao tác ghi chỉ chạy khi người hỏi bấm Duyệt, bằng quyền của chính người đó tại lúc duyệt.
/// Chứng từ luôn lưu nháp — ghi sổ vẫn do người làm trên màn chứng từ.
/// </summary>
public static class AiAgentRules
{
    public const string VoucherDraft = "voucher_draft";
    public const string VoucherUpdate = "voucher_update";
    public const string TradeDraft = "trade_draft";
    public const string TradeUpdate = "trade_update";
    public const string OrderDraft = "order_draft";
    public const string OrderUpdate = "order_update";
    public const string PartnerCreate = "partner_create";
    public const string ItemCreate = "item_create";
    public const string CrmActivityCreate = "crm_activity_create";
    public const string CrmCaseCreate = "crm_case_create";
    public const string CrmOppStage = "crm_opp_stage";
    public const string CrmCaseUpdate = "crm_case_update";
    public const string CrmLeadCreate = "crm_lead_create";
    public const string CrmLeadConvert = "crm_lead_convert";
    public static readonly string[] Kinds = [VoucherDraft, VoucherUpdate, TradeDraft, TradeUpdate, OrderDraft, OrderUpdate, PartnerCreate, ItemCreate,
        CrmActivityCreate, CrmCaseCreate, CrmOppStage, CrmCaseUpdate, CrmLeadCreate, CrmLeadConvert];
    /// <summary>Thao tác CRM (234, 235) — không phải chứng từ / danh mục, không theo loại chứng từ và số tiền tối đa.</summary>
    public static readonly string[] CrmKinds = [CrmActivityCreate, CrmCaseCreate, CrmOppStage, CrmCaseUpdate, CrmLeadCreate, CrmLeadConvert];
    public static readonly Dictionary<string, string> KindLabels = new()
    {
        [VoucherDraft] = "Lập chứng từ nháp (phiếu thu / chi, báo có / nợ, phiếu kế toán)",
        [VoucherUpdate] = "Sửa chứng từ đang nháp (phiếu thu / chi, báo có / nợ, phiếu kế toán)",
        [TradeDraft] = "Lập hoá đơn bán / mua, hàng bán trả lại, trả hàng mua, phiếu nhập / xuất kho nháp",
        [TradeUpdate] = "Sửa hoá đơn / phiếu kho đang nháp",
        [OrderDraft] = "Lập đơn đặt hàng / đơn mua hàng / báo giá nháp",
        [OrderUpdate] = "Sửa đơn hàng / báo giá đang nháp",
        [PartnerCreate] = "Thêm đối tượng (khách hàng, nhà cung cấp, nhân viên)",
        [ItemCreate] = "Thêm mặt hàng",
        [CrmActivityCreate] = "Tạo việc chăm sóc khách hàng (CRM)",
        [CrmCaseCreate] = "Tạo phiếu yêu cầu / khiếu nại (CRM)",
        [CrmOppStage] = "Chuyển giai đoạn cơ hội, kể cả thắng / thua (CRM)",
        [CrmCaseUpdate] = "Trao đổi / ghi chú / đổi trạng thái phiếu yêu cầu (CRM)",
        [CrmLeadCreate] = "Tạo khách tiềm năng (CRM)",
        [CrmLeadConvert] = "Chuyển khách tiềm năng thành khách hàng / cơ hội (CRM)",
    };
    /// <summary>Quyền nghiệp vụ cần có (ngoài ai.agent) cho từng loại thao tác — kiểm lúc gửi công cụ và lúc duyệt.</summary>
    public static readonly Dictionary<string, string> KindPerms = new()
    {
        [VoucherDraft] = Perm.VoucherEdit, [VoucherUpdate] = Perm.VoucherEdit, [TradeDraft] = Perm.VoucherEdit, [TradeUpdate] = Perm.VoucherEdit,
        [OrderDraft] = Perm.VoucherEdit, [OrderUpdate] = Perm.VoucherEdit,
        [PartnerCreate] = Perm.CatEdit, [ItemCreate] = Perm.CatEdit,
        [CrmActivityCreate] = Perm.CrmEdit, [CrmCaseCreate] = Perm.CrmEdit, [CrmOppStage] = Perm.CrmEdit, [CrmCaseUpdate] = Perm.CrmEdit, [CrmLeadCreate] = Perm.CrmEdit,
        [CrmLeadConvert] = Perm.CrmEdit,
    };
    /// <summary>Chứng từ tiền + phiếu kế toán (chứng từ thường) — không có hàng hoá, không phải chứng từ hệ thống.</summary>
    public static readonly string[] CashTypeCodes = ["PT", "PC", "BC", "BN", "PK"];
    /// <summary>Hoá đơn bán / mua hàng, hàng bán bị trả lại, trả lại hàng mua (có hàng hoá, thuế GTGT, giá vốn / giá kho tính khi lưu).</summary>
    public static readonly string[] TradeTypeCodes = ["HD", "MH", "TL", "TM", "NK", "XK"];
    /// <summary>Có đối tượng bắt buộc (hoá đơn, trả lại hàng); NK / XK không bắt buộc, có TK đối ứng đầu phiếu.</summary>
    public static readonly string[] PartnerTradeCodes = ["HD", "MH", "TL", "TM"];
    /// <summary>Đơn đặt hàng, đơn mua hàng, báo giá (221).</summary>
    public static readonly string[] OrderTypeCodes = ["SO", "PO", "QT"];
    public static readonly Dictionary<string, string> OrderTypeNames = new() { ["SO"] = "Đơn đặt hàng", ["PO"] = "Đơn mua hàng", ["QT"] = "Báo giá" };
    public static readonly string[] VoucherTypeCodes = [.. CashTypeCodes, .. TradeTypeCodes, .. OrderTypeCodes];
    public static readonly string[] DefaultVoucherTypes = CashTypeCodes;
    public static readonly string[] ItemTypes = ["goods", "material", "finished", "tool", "service"];
    public const int DefaultPendingHours = 24;
    public const int MaxPendingHours = 720;
    public const int MaxLines = 20;
    public const int MaxTradeLines = 50;
    public const int MaxDescription = 500;
    /// <summary>Số đề xuất đang chờ duyệt tối đa của một người (chặn mô hình đề xuất dồn dập).</summary>
    public const int MaxPendingPerUser = 20;

    public static readonly Dictionary<string, string> StatusLabels = new()
    {
        ["pending"] = "Chờ duyệt", ["running"] = "Đang lập", ["done"] = "Đã lập", ["rejected"] = "Đã từ chối", ["failed"] = "Không lập được", ["expired"] = "Hết hạn",
    };

    public static List<string> ValidateSettings(string[]? actions, string[]? voucherTypes, decimal? maxAmount, int pendingHours,
        out string[] actionsOut, out string[] typesOut)
    {
        var errs = new List<string>();
        actionsOut = (actions ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToArray();
        typesOut = (voucherTypes ?? []).Select(t => t.Trim().ToUpperInvariant()).Where(t => t.Length > 0).Distinct().ToArray();
        foreach (var a in actionsOut.Where(a => !Kinds.Contains(a))) errs.Add($"Thao tác \"{a}\" không hỗ trợ.");
        foreach (var t in typesOut.Where(t => !VoucherTypeCodes.Contains(t))) errs.Add($"Loại chứng từ \"{t}\" không cho trợ lý lập (chỉ {string.Join(", ", VoucherTypeCodes)}).");
        var at = actionsOut;
        var tt = typesOut;
        if ((at.Contains(VoucherDraft) || at.Contains(VoucherUpdate)) && !tt.Any(CashTypeCodes.Contains))
            errs.Add($"Lập / sửa chứng từ cần chọn ít nhất một loại {string.Join(", ", CashTypeCodes)}.");
        if ((at.Contains(TradeDraft) || at.Contains(TradeUpdate)) && !tt.Any(TradeTypeCodes.Contains))
            errs.Add($"Lập / sửa hoá đơn cần chọn ít nhất một loại {string.Join(", ", TradeTypeCodes)}.");
        if ((at.Contains(OrderDraft) || at.Contains(OrderUpdate)) && !tt.Any(OrderTypeCodes.Contains)) errs.Add($"Lập đơn hàng cần chọn ít nhất một loại {string.Join(", ", OrderTypeCodes)}.");
        if (maxAmount is decimal m && (m <= 0 || decimal.Round(m, 0) != m)) errs.Add("Số tiền tối đa mỗi đề xuất phải là số nguyên dương (VND) hoặc để trống.");
        if (pendingHours < 1 || pendingHours > MaxPendingHours) errs.Add($"Thời hạn chờ duyệt từ 1 đến {MaxPendingHours} giờ.");
        return errs;
    }

    private static Dictionary<string, JsonElement> Obj(JsonElement e) => e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

    /// <summary>Giá trị đã bị che khi gửi AI (***…***, [ĐT:mã]) — không khôi phục được, không cho ghi vào sổ sách.</summary>
    private static string Unmasked(string s, string k)
        => s.Contains("***") ? throw new ErpException($"\"{k}\" là thông tin đã bị che khi gửi AI — nhờ người dùng nhập trực tiếp trên màn hình.") : s;

    /// <summary>Chuỗi tham số (không nhận giá trị đã che).</summary>
    public static string? Text(IReadOnlyDictionary<string, JsonElement> o, string k, int max) => Str(o, k, max);

    private static string? Str(IReadOnlyDictionary<string, JsonElement> o, string k, int max, bool masked = false)
    {
        if (!o.TryGetValue(k, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var s = (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString())?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length > max) throw new ErpException($"\"{k}\" tối đa {max} ký tự.");
        return masked ? s : Unmasked(s, k);
    }

    private static decimal? Num(IReadOnlyDictionary<string, JsonElement> o, string k, string label)
    {
        if (!o.TryGetValue(k, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDecimal();
        if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) return p;
        throw new ErpException($"{label}: \"{k}\" phải là số.");
    }

    private static bool? Flag(IReadOnlyDictionary<string, JsonElement> o, string k)
        => o.TryGetValue(k, out var v) ? v.ValueKind switch
        {
            JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => throw new ErpException($"\"{k}\" phải là true/false."),
        } : null;

    private static DateTime Date(IReadOnlyDictionary<string, JsonElement> o, string k, DateTime fallback)
        => Str(o, k, 20) is { } ds ? ParseDate(ds, k) : fallback.Date;

    private static DateTime ParseDate(string ds, string k)
        => DateTime.TryParseExact(ds, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100
            ? d : throw new ErpException($"\"{k}\" phải là ngày dạng yyyy-MM-dd, nhận được \"{ds}\".");

    /// <summary>Loại tiền + tỷ giá: VND mặc định; ngoại tệ bắt buộc tỷ giá &gt; 0.</summary>
    private static (string Currency, decimal Rate) Money(IReadOnlyDictionary<string, JsonElement> o)
    {
        var cur = (Str(o, "currency", 3) ?? "VND").ToUpperInvariant();
        if (!Regex.IsMatch(cur, "^[A-Z]{3}$")) throw new ErpException("\"currency\" là mã loại tiền 3 chữ (VND, USD, EUR…).");
        if (cur == "VND") return (cur, 1m);
        var rate = Num(o, "exchange_rate", "Tỷ giá") ?? throw new ErpException($"Chứng từ {cur} cần \"exchange_rate\" (tỷ giá quy đổi VND).");
        if (rate <= 0 || rate >= 1e9m) throw new ErpException("\"exchange_rate\" phải lớn hơn 0.");
        return (cur, rate);
    }

    private static decimal Amount(JsonElement v, int row, bool vnd)
    {
        decimal n;
        if (v.ValueKind == JsonValueKind.Number) n = v.GetDecimal();
        else if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) n = p;
        else throw new ErpException($"Dòng {row}: \"amount\" phải là số tiền.");
        if (n <= 0) throw new ErpException($"Dòng {row}: số tiền phải lớn hơn 0.");
        if (decimal.Round(n, vnd ? 0 : 2) != n) throw new ErpException($"Dòng {row}: số tiền {(vnd ? "VND không có số lẻ" : "ngoại tệ tối đa 2 số lẻ")}.");
        if (n >= 1e15m) throw new ErpException($"Dòng {row}: số tiền quá lớn.");
        return n;
    }

    private static JsonElement Lines(IReadOnlyDictionary<string, JsonElement> input, int max)
    {
        if (!input.TryGetValue("lines", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            throw new ErpException("Thiếu \"lines\" (ít nhất một dòng).");
        if (arr.GetArrayLength() > max) throw new ErpException($"Tối đa {max} dòng mỗi chứng từ.");
        return arr;
    }

    /// <summary>Đọc tham số công cụ propose_voucher / propose_voucher_update. Sai thì ném ErpException (trả lại cho mô hình tự sửa).</summary>
    public static VoucherProposal ParseVoucher(IReadOnlyDictionary<string, JsonElement> input, DateTime today)
    {
        var type = (Str(input, "voucher_type", 4) ?? throw new ErpException("Thiếu \"voucher_type\".")).ToUpperInvariant();
        if (!CashTypeCodes.Contains(type)) throw new ErpException($"\"voucher_type\" chỉ nhận {string.Join(", ", CashTypeCodes)}.");
        var date = Date(input, "date", today);
        var description = Str(input, "description", MaxDescription, masked: true) ?? throw new ErpException("Thiếu \"description\" (diễn giải chứng từ).");
        var (cur, rate) = Money(input);
        var lines = new List<ProposedLine>();
        var row = 0;
        foreach (var l in Lines(input, MaxLines).EnumerateArray())
        {
            row++;
            if (l.ValueKind != JsonValueKind.Object) throw new ErpException($"Dòng {row} phải là đối tượng.");
            var d = Obj(l);
            if (!d.TryGetValue("amount", out var a)) throw new ErpException($"Dòng {row}: thiếu \"amount\".");
            lines.Add(new ProposedLine(Str(d, "debit_account", 20), Str(d, "credit_account", 20), Amount(a, row, cur == "VND"),
                Str(d, "description", MaxDescription, masked: true), Str(d, "partner_code", 50)));
        }
        return new VoucherProposal(type, date, description, Str(input, "partner_code", 50), Str(input, "bank_account", 40), Str(input, "cash_account", 20), lines, cur, rate);
    }

    /// <summary>Đọc tham số propose_trade_invoice (219).</summary>
    public static TradeProposal ParseTrade(IReadOnlyDictionary<string, JsonElement> input, DateTime today)
    {
        var type = (Str(input, "voucher_type", 4) ?? throw new ErpException("Thiếu \"voucher_type\" (HD, MH, TL, TM).")).ToUpperInvariant();
        if (!TradeTypeCodes.Contains(type))
            throw new ErpException("\"voucher_type\" chỉ nhận HD (hoá đơn bán), MH (hoá đơn mua), TL (hàng bán bị trả lại), TM (trả lại hàng mua), NK (phiếu nhập kho), XK (phiếu xuất kho).");
        var date = Date(input, "date", today);
        var partner = Str(input, "partner_code", 50);
        if (partner is null && PartnerTradeCodes.Contains(type))
            throw new ErpException(type is "HD" or "TL" ? "Thiếu \"partner_code\" (mã khách hàng)." : "Thiếu \"partner_code\" (mã nhà cung cấp).");
        var contra = Str(input, "contra_account", 20);
        if (contra is not null && PartnerTradeCodes.Contains(type)) throw new ErpException("\"contra_account\" chỉ dùng cho NK / XK (TK đối ứng đầu phiếu).");
        var source = Str(input, "source_voucher_no", 40);
        if (source is not null && type is "HD" or "MH") throw new ErpException("\"source_voucher_no\" chỉ dùng cho TL (hoá đơn bán gốc) / TM (hoá đơn mua gốc).");
        var (cur, rate) = Money(input);
        var lines = TradeLines(input);
        var invDate = Str(input, "invoice_date", 20) is { } idt ? ParseDate(idt, "invoice_date") : (DateTime?)null;
        if (type is "NK" or "XK" && cur != "VND") throw new ErpException("Phiếu nhập / xuất kho lập bằng VND.");
        return new TradeProposal(type, date, partner, Str(input, "description", MaxDescription, masked: true), Str(input, "warehouse_code", 30),
            Str(input, "invoice_series", 20), Str(input, "invoice_no", 20), invDate, lines, cur, rate, source, contra);
    }

    /// <summary>Đọc tham số propose_order (221).</summary>
    public static OrderProposal ParseOrder(IReadOnlyDictionary<string, JsonElement> input, DateTime today)
    {
        var kind = (Str(input, "order_type", 4) ?? throw new ErpException("Thiếu \"order_type\" (SO, PO, QT).")).ToUpperInvariant();
        if (!OrderTypeCodes.Contains(kind)) throw new ErpException("\"order_type\" chỉ nhận SO (đơn đặt hàng), PO (đơn mua hàng), QT (báo giá).");
        var date = Date(input, "date", today);
        DateTime? Opt(string k) => Str(input, k, 20) is { } d ? ParseDate(d, k) : null;
        var delivery = Opt("delivery_date");
        if (delivery < date) throw new ErpException("\"delivery_date\" không được trước ngày đơn.");
        var valid = kind == "QT" ? Opt("valid_until") : null;
        if (valid < date) throw new ErpException("\"valid_until\" không được trước ngày báo giá.");
        var partner = Str(input, "partner_code", 50) ?? throw new ErpException(kind == "PO" ? "Thiếu \"partner_code\" (mã nhà cung cấp)." : "Thiếu \"partner_code\" (mã khách hàng).");
        var (cur, rate) = Money(input);
        return new OrderProposal(kind, date, delivery, valid, partner, Str(input, "description", MaxDescription, masked: true), TradeLines(input), cur, rate);
    }

    private static List<ProposedTradeLine> TradeLines(IReadOnlyDictionary<string, JsonElement> input)
    {
        var lines = new List<ProposedTradeLine>();
        var row = 0;
        foreach (var l in Lines(input, MaxTradeLines).EnumerateArray())
        {
            row++;
            if (l.ValueKind != JsonValueKind.Object) throw new ErpException($"Dòng {row} phải là đối tượng.");
            var d = Obj(l);
            var label = $"Dòng {row}";
            var item = Str(d, "item_code", 40) ?? throw new ErpException($"{label}: thiếu \"item_code\" (mã hàng).");
            var qty = Num(d, "quantity", label) ?? throw new ErpException($"{label}: thiếu \"quantity\".");
            if (qty <= 0 || decimal.Round(qty, 4) != qty || qty >= 1e12m) throw new ErpException($"{label}: số lượng phải lớn hơn 0, tối đa 4 số lẻ.");
            var price = Num(d, "unit_price", label);
            if (price is < 0 || price is decimal pr && (decimal.Round(pr, 2) != pr || pr >= 1e13m)) throw new ErpException($"{label}: đơn giá không âm, tối đa 2 số lẻ.");
            var disc = Num(d, "discount_rate", label);
            if (disc is < 0 or > 100) throw new ErpException($"{label}: tỷ lệ chiết khấu từ 0 đến 100.");
            var vat = Num(d, "vat_rate", label);
            if (vat is < 0 or > 100) throw new ErpException($"{label}: thuế suất GTGT từ 0 đến 100.");
            lines.Add(new ProposedTradeLine(item, qty, price, disc, vat, Str(d, "warehouse_code", 30), Str(d, "description", MaxDescription, masked: true)));
        }
        return lines;
    }

    private static readonly Regex CodeRe = new(@"^[\p{L}\p{N}._\-/]{1,40}$", RegexOptions.Compiled);

    private static string Code(IReadOnlyDictionary<string, JsonElement> o, int max)
    {
        var c = Str(o, "code", max) ?? throw new ErpException("Thiếu \"code\" (mã).");
        return CodeRe.IsMatch(c) ? c : throw new ErpException("\"code\" chỉ gồm chữ, số và . _ - / (không khoảng trắng).");
    }

    /// <summary>Đọc tham số propose_partner (219).</summary>
    public static PartnerProposal ParsePartner(IReadOnlyDictionary<string, JsonElement> input)
    {
        var code = Code(input, 30);
        var name = Str(input, "name", 250) ?? throw new ErpException("Thiếu \"name\" (tên đối tượng).");
        if (name.Contains("[ĐT:")) throw new ErpException("\"name\" là tên đối tượng đã có (đã bị che) — đối tượng này đã có trong danh mục.");
        bool c = Flag(input, "is_customer") ?? false, s = Flag(input, "is_supplier") ?? false, e = Flag(input, "is_employee") ?? false;
        if (!c && !s && !e) throw new ErpException("Chọn ít nhất một vai trò: is_customer, is_supplier hoặc is_employee.");
        var tax = Str(input, "tax_code", 20);
        if (tax is not null && !Regex.IsMatch(tax, @"^\d{10}(-\d{3})?$|^\d{12}$")) throw new ErpException("\"tax_code\" là MST 10 số, 10 số-3 số hoặc 12 số (cá nhân).");
        var email = Str(input, "email", 150);
        if (email is not null && !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) throw new ErpException("\"email\" không hợp lệ.");
        var days = Num(input, "payment_terms_days", "Hạn thanh toán");
        if (days is decimal dd && (dd < 0 || dd > 3650 || decimal.Round(dd, 0) != dd)) throw new ErpException("\"payment_terms_days\" là số ngày nguyên 0–3650.");
        return new PartnerProposal(code, name, c, s, e, tax, Str(input, "address", 500), Str(input, "phone", 50), email, Str(input, "contact_person", 150),
            days is decimal x ? (int)x : null, Str(input, "note", 1000, masked: true));
    }

    /// <summary>Đọc tham số propose_item (219).</summary>
    public static ItemProposal ParseItem(IReadOnlyDictionary<string, JsonElement> input)
    {
        var code = Code(input, 40);
        var name = Str(input, "name", 300) ?? throw new ErpException("Thiếu \"name\" (tên hàng).");
        var unit = Str(input, "unit", 30) ?? throw new ErpException("Thiếu \"unit\" (đơn vị tính).");
        var type = Str(input, "item_type", 10) ?? "goods";
        if (!ItemTypes.Contains(type)) throw new ErpException($"\"item_type\" chỉ nhận {string.Join(", ", ItemTypes)}.");
        var vat = Num(input, "vat_rate", "Thuế suất");
        if (vat is < 0 or > 100) throw new ErpException("\"vat_rate\" từ 0 đến 100.");
        var sp = Num(input, "sale_price", "Giá bán");
        var pp = Num(input, "purchase_price", "Giá mua");
        if (sp is < 0 || pp is < 0) throw new ErpException("Giá không được âm.");
        return new ItemProposal(code, name, unit, type, vat, sp, pp, Str(input, "note", 1000, masked: true));
    }

    /// <summary>Loại việc chăm sóc (khớp màn CRM).</summary>
    public static readonly Dictionary<string, string> ActivityKinds = new()
    {
        ["call"] = "Gọi điện", ["meeting"] = "Gặp mặt", ["email"] = "Email", ["task"] = "Công việc", ["note"] = "Ghi chú",
    };

    /// <summary>Giờ hẹn mặc định khi chỉ có ngày — như màn lập lịch chăm sóc hàng loạt (09:00 giờ Việt Nam).</summary>
    public static readonly TimeSpan DefaultDueTime = new(9, 0, 0);

    private static string? Username(IReadOnlyDictionary<string, JsonElement> o, string k)
    {
        var u = Str(o, k, 100);
        if (u is not null && !Regex.IsMatch(u, @"^[\p{L}\p{N}._@\-]{1,100}$")) throw new ErpException($"\"{k}\" là tên đăng nhập của người dùng (không khoảng trắng).");
        return u;
    }

    /// <summary>Tên đã bị che thành [ĐT:mã] — đối tượng có sẵn, dùng partner_code.</summary>
    private static string? NotMaskedName(string? s, string k)
        => s is not null && s.Contains("[ĐT:") ? throw new ErpException($"\"{k}\" là tên khách đã có trong danh mục (đã bị che) — dùng \"partner_code\".") : s;

    /// <summary>Đọc tham số propose_crm_activity (234). Đọc từ tham số GỐC cho chữ (diễn giải hiện tên thật); mã đối tượng từ tham số đã đổi [ĐT:mã].</summary>
    public static CrmActivityProposal ParseCrmActivity(IReadOnlyDictionary<string, JsonElement> input)
    {
        var kind = Str(input, "activity_type", 10) ?? "call";
        if (!ActivityKinds.ContainsKey(kind)) throw new ErpException($"\"activity_type\" chỉ nhận {string.Join(", ", ActivityKinds.Keys)}.");
        var subject = Str(input, "subject", 250, masked: true) ?? throw new ErpException("Thiếu \"subject\" (nội dung việc, tối đa 250 ký tự).");
        DateTime? due = null;
        if (Str(input, "due_date", 20) is { } ds)
        {
            var d = ParseDate(ds, "due_date");
            var t = DefaultDueTime;
            if (Str(input, "due_time", 5) is { } ts)
            {
                if (!TimeSpan.TryParseExact(ts, @"hh\:mm", CultureInfo.InvariantCulture, out t) || t >= TimeSpan.FromDays(1))
                    throw new ErpException($"\"due_time\" là giờ dạng HH:mm, nhận được \"{ts}\".");
            }
            due = d + t;
        }
        else if (Str(input, "due_time", 5) is not null) throw new ErpException("Có \"due_time\" thì cần \"due_date\".");
        var partner = Str(input, "partner_code", 50);
        var opp = Str(input, "opportunity_code", 30);
        var lead = Str(input, "lead_code", 30);
        if (lead is not null && (partner is not null || opp is not null))
            throw new ErpException("Việc của khách tiềm năng (lead_code) không gắn thêm khách hàng / cơ hội — khách tiềm năng chưa là khách hàng.");
        var contact = NotMaskedName(Str(input, "contact_name", 150), "contact_name");
        if (contact is not null && lead is not null)
            throw new ErpException("Việc của khách tiềm năng (lead_code) không gắn người liên hệ — người của khách tiềm năng đã ghi trên khách tiềm năng; bỏ \"contact_name\".");
        if (contact is not null && partner is null && opp is null)
            throw new ErpException("\"contact_name\" là người liên hệ của khách hàng — cần \"partner_code\" hoặc \"opportunity_code\" (cơ hội có khách).");
        return new CrmActivityProposal(kind, subject, due, Str(input, "note", 2000, masked: true), partner, opp, lead, Username(input, "assignee_username"), contact);
    }

    /// <summary>Đọc tham số propose_crm_case (234).</summary>
    public static CrmCaseProposal ParseCrmCase(IReadOnlyDictionary<string, JsonElement> input)
    {
        var subject = Str(input, "subject", 250, masked: true) ?? throw new ErpException("Thiếu \"subject\" (tiêu đề phiếu, tối đa 250 ký tự).");
        var priority = Str(input, "priority", 10) ?? "normal";
        if (!CaseRules.Priorities.ContainsKey(priority)) throw new ErpException($"\"priority\" chỉ nhận {string.Join(", ", CaseRules.Priorities.Keys)}.");
        var channel = Str(input, "channel", 10) ?? "phone";
        if (!CaseRules.Channels.ContainsKey(channel)) throw new ErpException($"\"channel\" chỉ nhận {string.Join(", ", CaseRules.Channels.Keys)}.");
        var category = Str(input, "category", 50);
        if (category is not null && !CaseRules.Categories.Contains(category))
            throw new ErpException($"\"category\" chỉ nhận: {string.Join("; ", CaseRules.Categories)} (hoặc bỏ trống).");
        var partner = Str(input, "partner_code", 50);
        var name = NotMaskedName(Str(input, "requester_name", 150), "requester_name");
        if (partner is null && name is null) throw new ErpException("Cần \"partner_code\" (khách trong danh mục) hoặc \"requester_name\" (khách lẻ).");
        var contact = NotMaskedName(Str(input, "contact_name", 150), "contact_name");
        if (contact is not null && partner is null)
            throw new ErpException("\"contact_name\" là người liên hệ của khách trong danh mục — cần \"partner_code\"; khách lẻ dùng \"requester_name\".");
        return new CrmCaseProposal(subject, Str(input, "description", 8000, masked: true), category, priority, channel, partner, name,
            Str(input, "requester_phone", 50), Str(input, "requester_email", 150), Username(input, "owner_username"), Str(input, "order_no", 40), Str(input, "voucher_no", 40),
            contact);
    }

    /// <summary>Đọc tham số propose_crm_opportunity_stage (235).</summary>
    public static CrmStageProposal ParseCrmStage(IReadOnlyDictionary<string, JsonElement> input)
    {
        var opp = Str(input, "opportunity_code", 30) ?? throw new ErpException("Thiếu \"opportunity_code\" (mã cơ hội).");
        var stage = (Str(input, "stage", 20) ?? throw new ErpException("Thiếu \"stage\" (mã giai đoạn; won = thành công, lost = không thành).")).ToLowerInvariant();
        var reason = Str(input, "lost_reason", 500, masked: true);
        if (stage == "lost" && reason is null) throw new ErpException("Chuyển sang lost (không thành) cần \"lost_reason\" — hỏi người dùng lý do, không tự đoán.");
        if (stage != "lost" && reason is not null) throw new ErpException("\"lost_reason\" chỉ dùng khi stage = lost.");
        return new CrmStageProposal(opp, stage, reason);
    }

    /// <summary>Đọc tham số propose_crm_case_update (235).</summary>
    public static CrmCaseUpdateProposal ParseCrmCaseUpdate(IReadOnlyDictionary<string, JsonElement> input)
    {
        var code = Str(input, "case_code", 30) ?? throw new ErpException("Thiếu \"case_code\" (mã phiếu yêu cầu, VD YC2612001).");
        var msg = Str(input, "message", 8000, masked: true);
        var internalNote = Flag(input, "internal") ?? false;
        var status = Str(input, "status", 20);
        if (status is not null && !CaseRules.Statuses.ContainsKey(status)) throw new ErpException($"\"status\" chỉ nhận {string.Join(", ", CaseRules.Statuses.Keys)}.");
        var note = Str(input, "status_note", 8000, masked: true);
        if (msg is null && status is null) throw new ErpException("Cần \"message\" (nội dung trao đổi / ghi chú) hoặc \"status\" (trạng thái mới).");
        if (status is null && note is not null) throw new ErpException("\"status_note\" chỉ dùng khi đổi \"status\".");
        if (msg is null && internalNote) throw new ErpException("\"internal\" chỉ dùng khi có \"message\".");
        return new CrmCaseUpdateProposal(code, msg, internalNote, status, note);
    }

    /// <summary>Đọc tham số propose_crm_lead_convert (238). Thông tin cơ hội chỉ đi với create_opportunity = true.</summary>
    public static CrmLeadConvertProposal ParseCrmLeadConvert(IReadOnlyDictionary<string, JsonElement> input)
    {
        var lead = Str(input, "lead_code", 30) ?? throw new ErpException("Thiếu \"lead_code\" (mã khách tiềm năng).");
        var createOpp = Flag(input, "create_opportunity") ?? false;
        var oppName = Str(input, "opportunity_name", 250, masked: true);
        var value = Num(input, "expected_value", "Giá trị dự kiến");
        if (value is < 0 || value is decimal v && (decimal.Round(v, 0) != v || v >= 1e15m)) throw new ErpException("\"expected_value\" là số tiền VND nguyên, không âm.");
        DateTime? close = Str(input, "expected_close", 20) is { } cs ? ParseDate(cs, "expected_close") : null;
        if (!createOpp && (oppName is not null || value is not null || close is not null))
            throw new ErpException("\"opportunity_name\" / \"expected_value\" / \"expected_close\" chỉ dùng khi \"create_opportunity\" = true.");
        return new CrmLeadConvertProposal(lead, Str(input, "partner_code", 50), Flag(input, "create_contact") ?? true, createOpp, oppName, value, close);
    }

    /// <summary>Đọc tham số propose_crm_lead (235). Đọc từ tham số GỐC: tên khách đã có ([ĐT:…]) / điện thoại / email đã che không ghi được.</summary>
    public static CrmLeadProposal ParseCrmLead(IReadOnlyDictionary<string, JsonElement> input)
    {
        var name = NotMaskedName(Str(input, "full_name", 150), "full_name");
        var company = NotMaskedName(Str(input, "company_name", 250), "company_name");
        if (name is null && company is null) throw new ErpException("Cần \"full_name\" (người liên hệ) hoặc \"company_name\" (tên công ty).");
        var value = Num(input, "expected_value", "Giá trị dự kiến");
        if (value is < 0 || value is decimal v && (decimal.Round(v, 0) != v || v >= 1e15m)) throw new ErpException("\"expected_value\" là số tiền VND nguyên, không âm.");
        return new CrmLeadProposal(name, company, Str(input, "title", 100), Str(input, "tax_code", 20), Str(input, "phone", 50), Str(input, "email", 150),
            Str(input, "address", 500), Str(input, "source", 50), Str(input, "interest", 2000, masked: true), value, Username(input, "owner_username"),
            Str(input, "note", 2000, masked: true));
    }

    /// <summary>Kiểm theo cấu hình đơn vị (lúc đề xuất và lại lúc duyệt): thao tác bật, loại chứng từ được phép, số tiền tối đa (VND).</summary>
    public static string? CheckLimits(string kind, string? voucherType, decimal totalVnd, AiAgentSettings s)
    {
        if (!s.Allows(kind)) return kind == VoucherDraft
            ? "Trợ lý AI chưa được bật lập chứng từ cho đơn vị này."
            : $"Đơn vị chưa cho trợ lý thao tác \"{KindLabels.GetValueOrDefault(kind, kind)}\".";
        if (voucherType is not null && !s.VoucherTypes.Contains(voucherType))
            return $"Đơn vị không cho trợ lý lập loại chứng từ {voucherType} (được lập: {string.Join(", ", s.VoucherTypes)}).";
        if (s.MaxAmount is decimal m && totalVnd > m)
            return $"Tổng tiền {Money(totalVnd)} đ vượt mức tối đa mỗi đề xuất của trợ lý ({Money(m)} đ) — lập trực tiếp trên màn chứng từ.";
        return null;
    }

    /// <summary>Tương thích 218: thao tác lập chứng từ nháp.</summary>
    public static string? CheckLimits(string voucherType, decimal total, AiAgentSettings s) => CheckLimits(VoucherDraft, voucherType, total, s);

    public static string Money(decimal n) => n.ToString("#,##0", CultureInfo.InvariantCulture).Replace(',', '.');

    public static string Amount2(decimal n) => n == decimal.Round(n, 0) ? Money(n) : n.ToString("#,##0.00", CultureInfo.InvariantCulture).Replace(',', ' ').Replace('.', ',').Replace(' ', '.');

    public static string Summary(string voucherType, string typeName, DateTime date, string description, string? partnerName, int lines, decimal total,
        string currency = "VND")
        => $"{typeName} ({voucherType}) ngày {date.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}{(partnerName is null ? "" : " — " + partnerName)} — {description} — "
           + $"{lines} dòng, tổng {(currency == "VND" ? Money(total) + " đ" : Amount2(total) + " " + currency)}";
}
