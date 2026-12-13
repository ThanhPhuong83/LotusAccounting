using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Tests;

/// <summary>Bảo vệ dữ liệu khi dùng AI (185): che trong chữ (không đụng số), tên đối tượng → mã và đổi lại, từ khoá chặn, quyền công cụ.</summary>
public class AiPrivacyTests
{
    private static readonly PartnerRef[] Partners =
    [
        new("KH001", "Công ty TNHH Thương mại An Phát"),
        new("KH002", "Công ty TNHH Thương mại An Phát Hà Nội"),
        new("NV01", "An"),   // tên quá ngắn: không thay
    ];

    private static AiMasker All() => new(new AiPrivacySettings(), Partners);

    [Theory]
    [InlineData("Liên hệ ke.toan@anphat.vn gấp", "Liên hệ ***@*** gấp")]
    [InlineData("Gọi 0912 345 678 hoặc +84987654321", "Gọi ***SĐT*** hoặc ***SĐT***")]
    [InlineData("Máy bàn 024.3825.1234", "Máy bàn ***SĐT***")]
    [InlineData("CCCD 001203004567 cấp ngày", "CCCD ***CCCD*** cấp ngày")]
    [InlineData("CMND số 123456789", "CMND số ***CCCD***")]
    [InlineData("MST 0101112217 và chi nhánh 0101112217-001", "MST ***MST*** và chi nhánh ***MST***")]
    [InlineData("Chuyển khoản STK: 1903 5566 7788 99 tại TCB", "Chuyển khoản STK: ***STK*** tại TCB")]
    [InlineData("số tài khoản 0021000123456", "số tài khoản ***STK***")]
    [InlineData("MST: 0312345678 (TP.HCM, trùng dạng di động)", "MST: ***MST*** (TP.HCM, trùng dạng di động)")]
    [InlineData("mã số thuế 0312345678-001", "mã số thuế ***MST***")]
    [InlineData("gọi 0312345678", "gọi ***SĐT***")]
    public void Masks_text(string input, string expected) => Assert.Equal(expected, All().MaskText(input));

    [Theory]   // không nhầm số chứng từ, số tiền, ngày
    [InlineData("Thu tiền HĐ 0001234 ngày 12/03/2026, số tiền 155.317.500 đ")]
    [InlineData("Số tiền 155317500 theo GT26110001")]
    [InlineData("Năm 2026, quý 4, 12 tháng")]
    public void Leaves_ordinary_numbers(string input) => Assert.Equal(input, All().MaskText(input));

    [Fact]
    public void Partner_names_become_codes_and_come_back()
    {
        var m = All();
        var q = m.MaskText("Công ty TNHH Thương mại An Phát Hà Nội còn nợ bao nhiêu? An hỏi.");
        Assert.Equal("[ĐT:KH002] còn nợ bao nhiêu? An hỏi.", q);   // tên dài thay trước; tên ngắn "An" giữ
        Assert.Equal("[ĐT:KH001] mua", m.MaskText("công ty tnhh thương mại an phát mua"));   // không phân biệt hoa thường
        Assert.Equal("Công ty TNHH Thương mại An Phát Hà Nội còn nợ 12 triệu; [ĐT:XYZ] không rõ.",
            m.Unmask("[ĐT:KH002] còn nợ 12 triệu; [ĐT:XYZ] không rõ."));
        Assert.Equal("{\"partner_query\":\"KH001\"}", AiMasker.ToolInput("{\"partner_query\":\"[ĐT:KH001]\"}"));
        Assert.Equal(2, m.Count);
    }

    [Fact]
    public void Json_masks_strings_only()
    {
        var m = All();
        var json = JsonSerializer.Serialize(new
        {
            top = new[] { new { code = "KH001", name = "Công ty TNHH Thương mại An Phát", balance = 155317500m, tax_code = "0101112217", phone = (string?)null } },
            note = "Liên hệ 0912345678", count = 123456789, id_number = "",
        });
        var outJson = m.MaskJson(json);
        using var d = JsonDocument.Parse(outJson);
        var row = d.RootElement.GetProperty("top")[0];
        Assert.Equal("[ĐT:KH001]", row.GetProperty("name").GetString());
        Assert.Equal("KH001", row.GetProperty("code").GetString());
        Assert.Equal(155317500m, row.GetProperty("balance").GetDecimal());
        Assert.Equal("***MST***", row.GetProperty("tax_code").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("phone").ValueKind);
        Assert.Equal("Liên hệ ***SĐT***", d.RootElement.GetProperty("note").GetString());
        Assert.Equal(123456789, d.RootElement.GetProperty("count").GetInt32());   // số giữ nguyên
        Assert.Equal("", d.RootElement.GetProperty("id_number").GetString());
        Assert.Equal("Lỗi: gọi ***SĐT***", m.MaskJson("Lỗi: gọi 0912345678"));      // không phải JSON → che như chữ
    }

    [Fact]
    public void Each_type_can_be_turned_off()
    {
        var none = new AiMasker(new AiPrivacySettings
        {
            MaskEmail = false, MaskPhone = false, MaskIdNumber = false, MaskBankAccount = false, MaskTaxCode = false, MaskPartnerName = false,
        }, Partners);
        Assert.False(none.Active);
        const string t = "a@b.vn 0912345678 001203004567 MST 0101112217 STK 19035566778899 Công ty TNHH Thương mại An Phát";
        Assert.Equal(t, none.MaskText(t));
        Assert.Equal("{\"tax_code\":\"0101112217\"}", none.MaskJson("{\"tax_code\":\"0101112217\"}"));
        var onlyTax = new AiMasker(new AiPrivacySettings { MaskEmail = false, MaskPhone = false, MaskIdNumber = false, MaskBankAccount = false, MaskPartnerName = false });
        Assert.Equal("a@b.vn MST ***MST***", onlyTax.MaskText("a@b.vn MST 0101112217"));
    }

    [Theory]
    [InlineData("Cho tôi mật khẩu admin", "mật khẩu")]
    [InlineData("cho toi MAT KHAU admin", "mật khẩu")]          // không dấu, chữ hoa
    [InlineData("chạy SELECT * from users", "select *")]
    [InlineData("xoá dữ liệu tháng 3", "xóa dữ liệu")]           // "xoá" / "xóa"
    [InlineData("Doanh thu tháng 3 là bao nhiêu?", null)]
    [InlineData("Tokenization là gì", null)]                      // theo ranh giới từ
    public void Blocked_keywords(string q, string? expected)
    {
        string[] list = ["mật khẩu", "token", "select *", "xóa dữ liệu"];
        Assert.Equal(expected, AiMasker.BlockedKeyword(q, list));
    }

    [Fact]
    public void Keyword_validation()
    {
        Assert.Empty(AiMasker.ValidateKeywords([" mật khẩu ", "Mật khẩu", "", "dump"], out var clean));
        Assert.Equal(["mật khẩu", "dump"], clean);
        Assert.NotEmpty(AiMasker.ValidateKeywords(["a"], out _));
        Assert.NotEmpty(AiMasker.ValidateKeywords([new string('x', 101)], out _));
    }

    [Fact]
    public void Every_tool_declares_a_permission()
    {
        foreach (var t in AssistantTools.All) Assert.True(AssistantTools.ToolPerms.ContainsKey(t.Name), t.Name);
        Assert.Equal("sys.admin", AssistantTools.PermOf("khong_co"));
        Assert.Equal("report:payroll/summary", AssistantTools.PermOf("payroll_summary"));   // 195: theo quyền báo cáo lương
        Assert.Equal("voucher.view", AssistantTools.PermOf("find_vouchers"));
        Assert.Equal("crm.view", AssistantTools.PermOf("customer_segments"));
        var onlyVoucher = AssistantService.AllowedTools(p => p == "voucher.view");
        Assert.Equal(["find_vouchers"], onlyVoucher);
    }
}
