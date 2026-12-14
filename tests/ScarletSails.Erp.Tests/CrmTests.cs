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
}
