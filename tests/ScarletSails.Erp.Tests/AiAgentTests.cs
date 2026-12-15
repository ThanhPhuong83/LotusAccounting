using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Trợ lý AI lập chứng từ (218): đọc đề xuất của mô hình, cấu hình đơn vị, giới hạn kiểm lại khi duyệt.</summary>
public class AiAgentTests
{
    private static readonly DateTime Today = new(2026, 12, 14);

    private static IReadOnlyDictionary<string, JsonElement> J(string json)
        => JsonDocument.Parse(json).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

    private static string Err(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseVoucher(J(json), Today)).Message;

    private static readonly AiAgentSettings On = new(true, [AiAgentRules.VoucherDraft], ["PT", "PC", "PK"], 50_000_000m, 24);

    [Fact]
    public void Parse_valid_voucher()
    {
        var p = AiAgentRules.ParseVoucher(J("""
            {"voucher_type":"pc","date":"2026-12-10","description":"Chi tiền điện","partner_code":"NCC01",
             "lines":[{"debit_account":"6427","amount":1200000,"description":"Điện T11"},{"debit_account":"1331","amount":"120000","partner_code":"NCC02"}]}
            """), Today);
        Assert.Equal("PC", p.VoucherType);
        Assert.Equal(new DateTime(2026, 12, 10), p.Date);
        Assert.Equal("NCC01", p.PartnerCode);
        Assert.Equal(2, p.Lines.Count);
        Assert.Equal(1_320_000m, p.Total);
        Assert.Equal("NCC02", p.Lines[1].PartnerCode);
        Assert.Null(p.BankAccount);

        // Không có ngày → hôm nay.
        var q = AiAgentRules.ParseVoucher(J("""{"voucher_type":"PK","description":"x","lines":[{"debit_account":"642","credit_account":"331","amount":5}]}"""), Today);
        Assert.Equal(Today, q.Date);
    }

    [Fact]
    public void Parse_rejects_bad_input()
    {
        Assert.Contains("voucher_type", Err("""{"description":"x","lines":[{"amount":1}]}"""));
        Assert.Contains("chỉ nhận", Err("""{"voucher_type":"HD","description":"x","lines":[{"amount":1}]}"""));     // hoá đơn: công cụ riêng
        Assert.Contains("chỉ nhận", Err("""{"voucher_type":"KC","description":"x","lines":[{"amount":1}]}"""));     // chứng từ hệ thống
        Assert.Contains("description", Err("""{"voucher_type":"PT","lines":[{"amount":1}]}"""));
        Assert.Contains("lines", Err("""{"voucher_type":"PT","description":"x","lines":[]}"""));
        Assert.Contains("lines", Err("""{"voucher_type":"PT","description":"x"}"""));
        Assert.Contains("yyyy-MM-dd", Err("""{"voucher_type":"PT","date":"10/12/2026","description":"x","lines":[{"amount":1}]}"""));
        Assert.Contains("lớn hơn 0", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":0}]}"""));
        Assert.Contains("lớn hơn 0", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":-5}]}"""));
        Assert.Contains("số lẻ", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":10.5}]}"""));
        Assert.Contains("phải là số tiền", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":"mười"}]}"""));
        Assert.Contains("amount", Err("""{"voucher_type":"PT","description":"x","lines":[{"credit_account":"131"}]}"""));
        Assert.Contains("đối tượng", Err("""{"voucher_type":"PT","description":"x","lines":[5]}"""));
        Assert.Contains("Tối đa 20 dòng", Err("""{"voucher_type":"PT","description":"x","lines":[""" + string.Join(",", Enumerable.Repeat("""{"amount":1}""", 21)) + "]}"));
        Assert.Contains("tối đa 500", Err("{\"voucher_type\":\"PT\",\"description\":\"" + new string('a', 501) + "\",\"lines\":[{\"amount\":1}]}"));
    }

    [Fact]
    public void Limits_follow_company_settings()
    {
        Assert.Null(AiAgentRules.CheckLimits("PC", 50_000_000m, On));
        Assert.Contains("vượt mức tối đa", AiAgentRules.CheckLimits("PC", 50_000_001m, On));
        Assert.Contains("50.000.000", AiAgentRules.CheckLimits("PC", 60_000_000m, On));
        Assert.Contains("không cho trợ lý lập loại chứng từ BC", AiAgentRules.CheckLimits("BC", 1, On));
        Assert.Contains("chưa được bật", AiAgentRules.CheckLimits("PC", 1, On with { Enabled = false }));
        Assert.Contains("chưa được bật", AiAgentRules.CheckLimits("PC", 1, On with { Actions = [] }));
        Assert.Contains("chưa được bật", AiAgentRules.CheckLimits("PC", 1, AiAgentSettings.Off));
        Assert.Null(AiAgentRules.CheckLimits("PK", 9_000_000_000m, On with { MaxAmount = null }));
    }

    [Fact]
    public void Settings_validation()
    {
        Assert.Empty(AiAgentRules.ValidateSettings(["voucher_draft"], ["pt", "PC", "PC"], 10_000_000m, 24, out var a, out var t));
        Assert.Equal(["voucher_draft"], a);
        Assert.Equal(["PT", "PC"], t);
        Assert.Empty(AiAgentRules.ValidateSettings([], [], null, 1, out _, out _));   // tắt mọi thao tác: không cần loại chứng từ
        Assert.Contains(AiAgentRules.ValidateSettings(["delete_all"], ["PT"], null, 24, out _, out _), e => e.Contains("không hỗ trợ"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["CK"], null, 24, out _, out _), e => e.Contains("không cho trợ lý lập"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], [], null, 24, out _, out _), e => e.Contains("ít nhất một loại PT"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["PT"], 0m, 24, out _, out _), e => e.Contains("số nguyên dương"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["PT"], 1.5m, 24, out _, out _), e => e.Contains("số nguyên dương"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["PT"], null, 0, out _, out _), e => e.Contains("1 đến 720"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["PT"], null, 721, out _, out _), e => e.Contains("1 đến 720"));
    }

    [Fact]
    public void Summary_and_permission()
    {
        Assert.Equal("Phiếu chi tiền mặt (PC) ngày 10/12/2026 — Công ty A — Chi tiền điện — 2 dòng, tổng 1.320.000 đ",
            AiAgentRules.Summary("PC", "Phiếu chi tiền mặt", new DateTime(2026, 12, 10), "Chi tiền điện", "Công ty A", 2, 1_320_000m));
        Assert.Contains(Perm.AiAgent, Perm.All);
        Assert.All(AiAgentRules.CashTypeCodes, c => Assert.False(VoucherTypes.Get(c).System));
        Assert.All(AiAgentRules.TradeTypeCodes, c => Assert.Contains(TradeTypes.All, t => t.Code == c));
        Assert.All(AiAgentRules.Kinds, k => Assert.True(AiAgentRules.KindPerms.ContainsKey(k)));
        Assert.All(AiAgentRules.Kinds, k => Assert.True(AiAgentRules.KindLabels.ContainsKey(k)));
    }

    // ---------------- 219: ngoại tệ, hoá đơn, danh mục, cấu hình nhiều thao tác

    [Fact]
    public void Voucher_in_foreign_currency()
    {
        var p = AiAgentRules.ParseVoucher(J("""{"voucher_type":"BN","description":"Tra NCC","currency":"usd","exchange_rate":25400,"bank_account":"NH02","lines":[{"debit_account":"331","amount":1234.56}]}"""), Today);
        Assert.Equal("USD", p.Currency);
        Assert.Equal(25400m, p.ExchangeRate);
        Assert.Equal(31_357_824m, p.TotalVnd);
        Assert.Contains("exchange_rate", Err("""{"voucher_type":"PC","description":"x","currency":"USD","lines":[{"debit_account":"642","amount":10}]}"""));
        Assert.Contains("lớn hơn 0", Err("""{"voucher_type":"PC","description":"x","currency":"USD","exchange_rate":0,"lines":[{"debit_account":"642","amount":10}]}"""));
        Assert.Contains("2 số lẻ", Err("""{"voucher_type":"PC","description":"x","currency":"USD","exchange_rate":25000,"lines":[{"debit_account":"642","amount":10.555}]}"""));
        Assert.Contains("3 chữ", Err("""{"voucher_type":"PC","description":"x","currency":"US$","lines":[{"amount":1}]}"""));
        Assert.Contains("đã bị che", Err("""{"voucher_type":"PT","description":"x","partner_code":"***MST***","lines":[{"amount":1}]}"""));
        Assert.Equal("Giấy báo nợ (BN) ngày 14/12/2026 — Tra NCC — 1 dòng, tổng 1.234,56 USD",
            AiAgentRules.Summary("BN", "Giấy báo nợ", Today, "Tra NCC", null, 1, 1234.56m, "USD"));
    }

    private static string TErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseTrade(J(json), Today)).Message;

    [Fact]
    public void Parse_trade_invoice()
    {
        var p = AiAgentRules.ParseTrade(J("""
            {"voucher_type":"mh","partner_code":"NCC01","warehouse_code":"K1","invoice_series":"1C26TAA","invoice_no":"123","invoice_date":"2026-12-12",
             "lines":[{"item_code":"H1","quantity":10,"unit_price":150000,"vat_rate":10},{"item_code":"H2","quantity":2.5}]}
            """), Today);
        Assert.Equal("MH", p.VoucherType);
        Assert.Equal("123", p.InvoiceNo);
        Assert.Equal(new DateTime(2026, 12, 12), p.InvoiceDate);
        Assert.Null(p.Lines[1].UnitPrice);
        Assert.Equal(1_650_000m, p.EstimateVnd);
        Assert.Contains("XK (phiếu xuất kho)", TErr("""{"voucher_type":"CK","partner_code":"K","lines":[{"item_code":"H1","quantity":1}]}"""));
        var nk = AiAgentRules.ParseTrade(J("""{"voucher_type":"NK","contra_account":"1541","lines":[{"item_code":"H1","quantity":2,"unit_price":5000}]}"""), Today);
        Assert.Null(nk.PartnerCode);   // phiếu kho không bắt buộc đối tượng
        Assert.Equal("1541", nk.ContraAccount);
        Assert.Contains("chỉ dùng cho NK / XK", TErr("""{"voucher_type":"HD","partner_code":"K","contra_account":"632","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("lập bằng VND", TErr("""{"voucher_type":"XK","currency":"USD","exchange_rate":25000,"lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("chỉ dùng cho TL", TErr("""{"voucher_type":"HD","partner_code":"K","source_voucher_no":"HD1","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Equal("HD26120001", AiAgentRules.ParseTrade(J("""{"voucher_type":"TL","partner_code":"K","source_voucher_no":"HD26120001","lines":[{"item_code":"H1","quantity":1}]}"""), Today).SourceVoucherNo);
        Assert.Contains("mã khách hàng", TErr("""{"voucher_type":"TL","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("mã nhà cung cấp", TErr("""{"voucher_type":"TM","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("partner_code", TErr("""{"voucher_type":"HD","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("item_code", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"quantity":1}]}"""));
        Assert.Contains("số lượng", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"item_code":"H1","quantity":0}]}"""));
        Assert.Contains("đơn giá", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"item_code":"H1","quantity":1,"unit_price":-1}]}"""));
        Assert.Contains("2 số lẻ", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"item_code":"H1","quantity":1,"unit_price":1.234}]}"""));
        Assert.Contains("chiết khấu", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"item_code":"H1","quantity":1,"discount_rate":120}]}"""));
        Assert.Contains("thuế suất", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[{"item_code":"H1","quantity":1,"vat_rate":-1}]}"""));
        Assert.Contains("Tối đa 50", TErr("""{"voucher_type":"HD","partner_code":"K","lines":[""" + string.Join(",", Enumerable.Repeat("""{"item_code":"H1","quantity":1}""", 51)) + "]}"));
    }

    [Fact]
    public void Parse_partner_and_item()
    {
        var p = AiAgentRules.ParsePartner(J("""{"code":"KH09","name":"Cong ty Moi","is_customer":true,"tax_code":"0312345678","email":"a@b.vn","payment_terms_days":30}"""));
        Assert.True(p.IsCustomer);
        Assert.False(p.IsSupplier);
        Assert.Equal(30, p.PaymentTermsDays);
        string PErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParsePartner(J(json))).Message;
        Assert.Contains("vai trò", PErr("""{"code":"KH09","name":"X"}"""));
        Assert.Contains("không khoảng trắng", PErr("""{"code":"KH 09","name":"X","is_customer":true}"""));
        Assert.Contains("đã bị che", PErr("""{"code":"KH09","name":"X","is_customer":true,"tax_code":"***MST***"}"""));
        Assert.Contains("đã có trong danh mục", PErr("""{"code":"KH09","name":"[ĐT:KH001]","is_customer":true}"""));
        Assert.Contains("MST", PErr("""{"code":"KH09","name":"X","is_customer":true,"tax_code":"12345"}"""));
        Assert.Contains("email", PErr("""{"code":"KH09","name":"X","is_customer":true,"email":"abc"}"""));
        Assert.Contains("3650", PErr("""{"code":"KH09","name":"X","is_customer":true,"payment_terms_days":4000}"""));

        var i = AiAgentRules.ParseItem(J("""{"code":"DV01","name":"Phi van chuyen","unit":"Lan","item_type":"service","vat_rate":8,"sale_price":250000}"""));
        Assert.Equal("service", i.ItemType);
        Assert.Equal("goods", AiAgentRules.ParseItem(J("""{"code":"H9","name":"Hang","unit":"Cai"}""")).ItemType);
        string IErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseItem(J(json))).Message;
        Assert.Contains("unit", IErr("""{"code":"H9","name":"Hang"}"""));
        Assert.Contains("item_type", IErr("""{"code":"H9","name":"Hang","unit":"Cai","item_type":"asset"}"""));
        Assert.Contains("không được âm", IErr("""{"code":"H9","name":"Hang","unit":"Cai","sale_price":-1}"""));
    }

    [Fact]
    public void Settings_and_limits_per_kind()
    {
        Assert.Empty(AiAgentRules.ValidateSettings(["voucher_draft", "trade_draft", "partner_create", "item_create", "voucher_update"], ["PT", "HD"], null, 24, out _, out _));
        Assert.Contains(AiAgentRules.ValidateSettings(["trade_draft"], ["PT"], null, 24, out _, out _), e => e.Contains("HD, MH, TL, TM"));
        Assert.Contains(AiAgentRules.ValidateSettings(["trade_update"], ["PT"], null, 24, out _, out _), e => e.Contains("HD, MH, TL, TM"));
        Assert.Contains(AiAgentRules.ValidateSettings(["order_draft"], ["HD"], null, 24, out _, out _), e => e.Contains("SO, PO, QT"));
        Assert.Empty(AiAgentRules.ValidateSettings(["order_draft", "trade_update"], ["QT", "TM"], null, 24, out _, out _));
        Assert.Contains(AiAgentRules.ValidateSettings(["order_update"], ["NK"], null, 24, out _, out _), e => e.Contains("SO, PO, QT"));
        Assert.Empty(AiAgentRules.ValidateSettings(["order_update", "trade_draft"], ["SO", "XK"], null, 24, out _, out _));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_update"], ["HD"], null, 24, out _, out _), e => e.Contains("ít nhất một loại PT"));
        Assert.Empty(AiAgentRules.ValidateSettings(["partner_create"], [], null, 24, out _, out _));   // danh mục không cần loại chứng từ
        var s = new AiAgentSettings(true, ["trade_draft", "partner_create"], ["HD"], 10_000_000m, 24);
        Assert.Null(AiAgentRules.CheckLimits("trade_draft", "HD", 10_000_000m, s));
        Assert.Contains("không cho trợ lý lập loại chứng từ MH", AiAgentRules.CheckLimits("trade_draft", "MH", 1, s));
        Assert.Contains("vượt mức", AiAgentRules.CheckLimits("trade_draft", "HD", 10_000_001m, s));
        Assert.Null(AiAgentRules.CheckLimits("partner_create", null, 0, s));
        Assert.Contains("Thêm mặt hàng", AiAgentRules.CheckLimits("item_create", null, 0, s));
        Assert.Contains("chưa được bật", AiAgentRules.CheckLimits("voucher_draft", "PT", 1, s));
    }

    [Fact]
    public void Parse_order()
    {
        var o = AiAgentRules.ParseOrder(J("""{"order_type":"qt","partner_code":"KH01","date":"2026-12-14","valid_until":"2026-12-31","delivery_date":"2026-12-20","lines":[{"item_code":"H1","quantity":5,"unit_price":100000,"vat_rate":10}]}"""), Today);
        Assert.Equal("QT", o.Kind);
        Assert.Equal(new DateTime(2026, 12, 31), o.ValidUntil);
        Assert.Equal(550_000m, o.EstimateVnd);
        Assert.Null(AiAgentRules.ParseOrder(J("""{"order_type":"SO","partner_code":"KH01","valid_until":"2026-12-31","lines":[{"item_code":"H1","quantity":1}]}"""), Today).ValidUntil);
        string OErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseOrder(J(json), Today)).Message;
        Assert.Contains("SO (đơn đặt hàng)", OErr("""{"order_type":"PR","partner_code":"K","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("mã nhà cung cấp", OErr("""{"order_type":"PO","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("delivery_date", OErr("""{"order_type":"SO","partner_code":"K","date":"2026-12-14","delivery_date":"2026-12-01","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("valid_until", OErr("""{"order_type":"QT","partner_code":"K","date":"2026-12-14","valid_until":"2026-12-01","lines":[{"item_code":"H1","quantity":1}]}"""));
        Assert.Contains("số lượng", OErr("""{"order_type":"SO","partner_code":"K","lines":[{"item_code":"H1","quantity":-1}]}"""));
        Assert.All(AiAgentRules.OrderTypeCodes, c => Assert.True(AiAgentRules.OrderTypeNames.ContainsKey(c)));
    }

    [Fact]
    public void Parse_crm_activity_and_case()
    {
        var a = AiAgentRules.ParseCrmActivity(J("""{"subject":"Gọi lại báo giá","due_date":"2026-12-20","partner_code":"KH01","assignee_username":"nv.a"}"""));
        Assert.Equal("call", a.Kind);
        Assert.Equal(new DateTime(2026, 12, 20, 9, 0, 0), a.DueLocal);   // chỉ có ngày → 09:00
        Assert.Equal("nv.a", a.AssigneeUsername);
        var b = AiAgentRules.ParseCrmActivity(J("""{"activity_type":"meeting","subject":"Gặp","due_date":"2026-12-20","due_time":"14:30","lead_code":"KTN01"}"""));
        Assert.Equal(new DateTime(2026, 12, 20, 14, 30, 0), b.DueLocal);
        Assert.Null(AiAgentRules.ParseCrmActivity(J("""{"subject":"x"}""")).DueLocal);
        string AErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmActivity(J(json))).Message;
        Assert.Contains("subject", AErr("""{"activity_type":"call"}"""));
        Assert.Contains("activity_type", AErr("""{"subject":"x","activity_type":"sms"}"""));
        Assert.Contains("due_time", AErr("""{"subject":"x","due_date":"2026-12-20","due_time":"25:00"}"""));
        Assert.Contains("due_date", AErr("""{"subject":"x","due_time":"10:00"}"""));
        Assert.Contains("khách tiềm năng", AErr("""{"subject":"x","lead_code":"L1","partner_code":"KH01"}"""));
        Assert.Contains("tên đăng nhập", AErr("""{"subject":"x","assignee_username":"Nguyen Van A"}"""));

        var c = AiAgentRules.ParseCrmCase(J("""{"subject":"Hàng lỗi","partner_code":"KH01","priority":"high","category":"Khiếu nại","order_no":"SO0001"}"""));
        Assert.Equal(("high", "phone", "Khiếu nại", "SO0001"), (c.Priority, c.Channel, c.Category, c.OrderNo));
        var d = AiAgentRules.ParseCrmCase(J("""{"subject":"Hỏi giá","requester_name":"Chị Lan","requester_phone":"0901234567","channel":"zalo"}"""));
        Assert.Equal(("normal", "zalo", "Chị Lan"), (d.Priority, d.Channel, d.RequesterName));
        string CErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmCase(J(json))).Message;
        Assert.Contains("requester_name", CErr("""{"subject":"x"}"""));
        Assert.Contains("priority", CErr("""{"subject":"x","partner_code":"K","priority":"p1"}"""));
        Assert.Contains("channel", CErr("""{"subject":"x","partner_code":"K","channel":"fax"}"""));
        Assert.Contains("category", CErr("""{"subject":"x","partner_code":"K","category":"Bất kỳ"}"""));
        Assert.Contains("partner_code", CErr("""{"subject":"x","requester_name":"[ĐT:KH01]"}"""));   // tên khách đã che
        Assert.Contains("đã bị che", CErr("""{"subject":"x","requester_name":"A","requester_phone":"09***67"}"""));

        // CRM không theo loại chứng từ / số tiền; quyền crm.edit.
        Assert.Empty(AiAgentRules.ValidateSettings(["crm_activity_create", "crm_case_create"], [], null, 24, out _, out _));
        var s = new AiAgentSettings(true, ["crm_case_create"], ["PT"], 1m, 24);
        Assert.Null(AiAgentRules.CheckLimits("crm_case_create", null, 0, s));
        Assert.Contains("việc chăm sóc", AiAgentRules.CheckLimits("crm_activity_create", null, 0, s));
        Assert.Equal(Perm.CrmEdit, AiAgentRules.KindPerms["crm_activity_create"]);
    }

    [Fact]
    public void Parse_crm_stage_case_update_lead()
    {
        var a = AiAgentRules.ParseCrmStage(J("""{"opportunity_code":"CH01","stage":"WON"}"""));
        Assert.Equal(("CH01", "won", (string?)null), (a.OpportunityCode, a.Stage, a.LostReason));
        Assert.Equal("Giá cao", AiAgentRules.ParseCrmStage(J("""{"opportunity_code":"CH01","stage":"lost","lost_reason":"Giá cao"}""")).LostReason);
        string SErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmStage(J(json))).Message;
        Assert.Contains("lost_reason", SErr("""{"opportunity_code":"CH01","stage":"lost"}"""));
        Assert.Contains("chỉ dùng khi", SErr("""{"opportunity_code":"CH01","stage":"won","lost_reason":"x"}"""));
        Assert.Contains("opportunity_code", SErr("""{"stage":"won"}"""));

        var u = AiAgentRules.ParseCrmCaseUpdate(J("""{"case_code":"YC1","message":"Đã gửi bù hàng","status":"resolved","status_note":"Gửi bù 2 thùng"}"""));
        Assert.Equal(("YC1", false, "resolved"), (u.CaseCode, u.Internal, u.Status));
        Assert.True(AiAgentRules.ParseCrmCaseUpdate(J("""{"case_code":"YC1","message":"x","internal":true}""")).Internal);
        string CErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmCaseUpdate(J(json))).Message;
        Assert.Contains("message", CErr("""{"case_code":"YC1"}"""));
        Assert.Contains("status", CErr("""{"case_code":"YC1","status":"done"}"""));
        Assert.Contains("status_note", CErr("""{"case_code":"YC1","message":"x","status_note":"y"}"""));
        Assert.Contains("internal", CErr("""{"case_code":"YC1","status":"closed","internal":true}"""));

        var l = AiAgentRules.ParseCrmLead(J("""{"company_name":"Cty Moi","full_name":"Anh Nam","expected_value":50000000,"source":"Hội chợ","owner_username":"nv.a"}"""));
        Assert.Equal(("Cty Moi", "Anh Nam", 50_000_000m, "nv.a"), (l.CompanyName, l.FullName, l.ExpectedValue, l.OwnerUsername));
        string LErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmLead(J(json))).Message;
        Assert.Contains("full_name", LErr("""{"source":"x"}"""));
        Assert.Contains("company_name", LErr("""{"company_name":"[ĐT:KH01]"}"""));     // khách đã có trong danh mục
        Assert.Contains("đã bị che", LErr("""{"full_name":"A","phone":"***SĐT***"}"""));
        Assert.Contains("expected_value", LErr("""{"full_name":"A","expected_value":-1}"""));
        Assert.All(new[] { "crm_opp_stage", "crm_case_update", "crm_lead_create" }, k => Assert.Equal(Perm.CrmEdit, AiAgentRules.KindPerms[k]));
    }

    [Fact]
    public void Contact_name_matching()
    {
        (int, string)[] cs = [(1, "Nguyễn Thị Lan"), (2, "Trần Văn Minh"), (3, "Lâm Lang"), (4, "Lê Thị Lan"), (5, "Phạm Minh Anh")];
        Assert.Equal([1, 4], CrmRules.MatchContacts("chị Lan", cs).Select(x => x.Id));
        Assert.Equal([1], CrmRules.MatchContacts("nguyen thi lan", cs).Select(x => x.Id));     // không dấu, nguyên họ tên
        Assert.Equal([2], CrmRules.MatchContacts("Anh Minh Trần", cs).Select(x => x.Id));      // đủ chữ, khác thứ tự
        Assert.Equal([5], CrmRules.MatchContacts("anh Anh", cs).Select(x => x.Id));            // "Anh" là tên khi đứng sau danh xưng
        Assert.Equal([2, 5], CrmRules.MatchContacts("Minh", cs).Select(x => x.Id));
        Assert.Empty(CrmRules.MatchContacts("chị Lâm Lan", cs));                                // không khớp nửa chữ
        Assert.Empty(CrmRules.MatchContacts("Hùng", cs));
        Assert.Equal([1], CrmRules.MatchContacts("Ms. Nguyễn Thị Lan", cs).Select(x => x.Id));
    }

    [Fact]
    public void Parse_crm_contact_and_lead_convert()
    {
        Assert.Equal("chị Lan", AiAgentRules.ParseCrmActivity(J("""{"subject":"Gọi lại","partner_code":"KH01","contact_name":"chị Lan"}""")).ContactName);
        Assert.Equal("chị Lan", AiAgentRules.ParseCrmActivity(J("""{"subject":"Gọi lại","opportunity_code":"CH01","contact_name":"chị Lan"}""")).ContactName);
        Assert.Contains("partner_code", Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmActivity(J("""{"subject":"x","contact_name":"Lan"}"""))).Message);
        Assert.Contains("lead_code", Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmActivity(J("""{"subject":"x","lead_code":"L1","contact_name":"Lan"}"""))).Message);
        Assert.Equal("anh Minh", AiAgentRules.ParseCrmCase(J("""{"subject":"Hỏng hàng","partner_code":"KH01","contact_name":"anh Minh"}""")).ContactName);
        Assert.Contains("requester_name", Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmCase(J("""{"subject":"x","requester_name":"A","contact_name":"B"}"""))).Message);

        var c = AiAgentRules.ParseCrmLeadConvert(J("""{"lead_code":"KTN01"}"""));
        Assert.Equal(("KTN01", (string?)null, true, false), (c.LeadCode, c.PartnerCode, c.CreateContact, c.CreateOpportunity));
        c = AiAgentRules.ParseCrmLeadConvert(J("""{"lead_code":"KTN01","partner_code":"KH01","create_contact":false,"create_opportunity":true,"opportunity_name":"Gói 2027","expected_value":120000000,"expected_close":"2027-03-31"}"""));
        Assert.Equal(("KH01", false, true, "Gói 2027", 120_000_000m, new DateTime(2027, 3, 31)),
            (c.PartnerCode, c.CreateContact, c.CreateOpportunity, c.OpportunityName, c.ExpectedValue, c.ExpectedClose));
        string VErr(string json) => Assert.Throws<ErpException>(() => AiAgentRules.ParseCrmLeadConvert(J(json))).Message;
        Assert.Contains("lead_code", VErr("""{"partner_code":"KH01"}"""));
        Assert.Contains("create_opportunity", VErr("""{"lead_code":"KTN01","expected_value":1000}"""));
        Assert.Contains("expected_value", VErr("""{"lead_code":"KTN01","create_opportunity":true,"expected_value":-5}"""));
        Assert.Contains("expected_close", VErr("""{"lead_code":"KTN01","create_opportunity":true,"expected_close":"31/03/2027"}"""));
        Assert.Equal(Perm.CrmEdit, AiAgentRules.KindPerms[AiAgentRules.CrmLeadConvert]);
        Assert.Contains(AiAgentRules.CrmLeadConvert, AiAgentRules.CrmKinds);
        Assert.Empty(AiAgentRules.ValidateSettings([AiAgentRules.CrmLeadConvert], [], null, 24, out _, out _));
    }
}
