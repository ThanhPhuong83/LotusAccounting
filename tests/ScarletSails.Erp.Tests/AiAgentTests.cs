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
        Assert.Contains("chỉ nhận", Err("""{"voucher_type":"HD","description":"x","lines":[{"amount":1}]}"""));     // hoá đơn: không cho
        Assert.Contains("chỉ nhận", Err("""{"voucher_type":"KC","description":"x","lines":[{"amount":1}]}"""));     // chứng từ hệ thống
        Assert.Contains("description", Err("""{"voucher_type":"PT","lines":[{"amount":1}]}"""));
        Assert.Contains("lines", Err("""{"voucher_type":"PT","description":"x","lines":[]}"""));
        Assert.Contains("lines", Err("""{"voucher_type":"PT","description":"x"}"""));
        Assert.Contains("yyyy-MM-dd", Err("""{"voucher_type":"PT","date":"10/12/2026","description":"x","lines":[{"amount":1}]}"""));
        Assert.Contains("lớn hơn 0", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":0}]}"""));
        Assert.Contains("lớn hơn 0", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":-5}]}"""));
        Assert.Contains("số lẻ", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":10.5}]}"""));
        Assert.Contains("số tiền VND", Err("""{"voucher_type":"PT","description":"x","lines":[{"amount":"mười"}]}"""));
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
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], ["HD"], null, 24, out _, out _), e => e.Contains("không cho trợ lý lập"));
        Assert.Contains(AiAgentRules.ValidateSettings(["voucher_draft"], [], null, 24, out _, out _), e => e.Contains("ít nhất một loại"));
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
        Assert.All(AiAgentRules.VoucherTypeCodes, c => Assert.False(VoucherTypes.Get(c).System));
        Assert.All(AiAgentRules.Kinds, k => Assert.True(AiAgentRules.KindLabels.ContainsKey(k)));
    }
}
