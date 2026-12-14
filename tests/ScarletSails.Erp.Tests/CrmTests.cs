using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>CRM đợt 1 (224–227): người liên hệ, khách tiềm năng, giai đoạn, quyền xem.</summary>
public class CrmTests
{
    private static readonly DateTime Today = new(2026, 12, 14);

    private static ContactInput C(string? name = "Nguyen Van A", string? phone = null, string? email = null, DateTime? birthday = null, string? role = null)
        => new(1, name, null, null, phone, null, email, birthday, role, false);

    [Fact]
    public void Contact_validation_and_normalization()
    {
        var c = CrmRules.ValidateContact(C("  Tran Thi B ", "0903 123 456", " KeToan@CongTy.VN ", new DateTime(1990, 5, 1), "decision_maker") with { Title = " Ke toan truong " }, Today);
        Assert.Equal("Tran Thi B", c.FullName);
        Assert.Equal("Ke toan truong", c.Title);
        Assert.Equal("ketoan@congty.vn", c.Email);
        Assert.Equal("0903 123 456", c.Phone);
        string Err(ContactInput i) => Assert.Throws<ErpException>(() => CrmRules.ValidateContact(i, Today)).Message;
        Assert.Contains("họ tên", Err(C(" ")));
        Assert.Contains("Email không hợp lệ", Err(C(email: "abc")));
        Assert.Contains("8–15 chữ số", Err(C(phone: "12345")));
        Assert.Contains("chỉ gồm chữ số", Err(C(phone: "09x3123456")));
        Assert.Contains("Ngày sinh", Err(C(birthday: Today.AddDays(1))));
        Assert.Contains("Vai trò", Err(C(role: "boss")));
        Assert.Contains("tối đa 150", Err(C(new string('a', 151))));
    }

    [Theory]
    [InlineData("0903 123 456", "0903123456")]
    [InlineData("+84 903 123 456", "0903123456")]
    [InlineData("84903123456", "0903123456")]
    [InlineData("(028) 3822-1111", "02838221111")]
    [InlineData("123", null)]
    [InlineData(null, null)]
    public void Phone_key_for_duplicates(string? input, string? key) => Assert.Equal(key, CrmRules.PhoneKey(input));

    private static LeadInput L(string? name = "Nguyen Van A", string? company = null, string? tax = null, string? phone = null, string? email = null, decimal? value = null)
        => new(null, name, null, company, tax, phone, email, null, " Website ", null, value, null, null);

    [Fact]
    public void Lead_validation()
    {
        var l = CrmRules.ValidateLead(L(company: "  Cong ty X ", tax: "0312345678-001", email: "A@X.vn"));
        Assert.Equal("Cong ty X", l.CompanyName);
        Assert.Equal("Website", l.Source);
        Assert.Equal("a@x.vn", l.Email);
        Assert.Equal("012345678901", CrmRules.ValidateLead(L(tax: "012345678901")).TaxCode);
        string Err(LeadInput i) => Assert.Throws<ErpException>(() => CrmRules.ValidateLead(i)).Message;
        Assert.Contains("họ tên người liên hệ hoặc tên công ty", Err(L(name: " ")));
        Assert.Contains("Mã số thuế", Err(L(tax: "12345")));
        Assert.Contains("không được âm", Err(L(value: -1)));
        Assert.Contains("8–15 chữ số", Err(L(phone: "0903")));
    }

    [Theory]
    [InlineData("new", "contacted", null, null)]
    [InlineData("qualified", "disqualified", "Khong co nhu cau", null)]
    [InlineData("disqualified", "new", null, null)]
    [InlineData("new", "disqualified", " ", "lý do")]
    [InlineData("new", "converted", null, "Chuyển thành khách hàng")]
    [InlineData("converted", "new", null, "đã chuyển")]
    [InlineData("new", "won", null, "không hợp lệ")]
    public void Lead_status_rules(string from, string to, string? reason, string? error)
    {
        var e = CrmRules.CheckLeadStatus(from, to, reason);
        if (error is null) Assert.Null(e); else Assert.Contains(error, e);
    }

    [Theory]
    [InlineData("0903 123 456", "903123456")]
    [InlineData("+84 903 123 456", "903123456")]
    [InlineData("02838221111", "838221111")]
    [InlineData("12345678", "12345678")]
    [InlineData("1234", null)]
    public void Phone_tail(string input, string? tail) => Assert.Equal(tail, CrmRules.PhoneTail(input));
}
