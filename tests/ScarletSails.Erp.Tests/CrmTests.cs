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

    [Fact]
    public void Pipeline_and_stage_validation()
    {
        Assert.Equal("BAN_LE", CrmRules.ValidatePipeline(new PipelineInput(" ban_le ", " Ban le ", false), true).Code);
        Assert.Contains("chữ, số", Assert.Throws<ErpException>(() => CrmRules.ValidatePipeline(new PipelineInput("ban le", "X", false), true)).Message);
        Assert.Contains("mặc định phải đang dùng", Assert.Throws<ErpException>(() => CrmRules.ValidatePipeline(new PipelineInput("A", "X", true, false), true)).Message);

        var st = CrmRules.ValidateStage(new CrmStageInput(" Khao_Sat ", " Khảo sát ", 20, 2, "#AABBCC", 14), "open", true);
        Assert.Equal("khao_sat", st.Code);
        Assert.Equal("Khảo sát", st.Name);
        string Err(CrmStageInput i, string kind = "open", bool creating = true) => Assert.Throws<ErpException>(() => CrmRules.ValidateStage(i, kind, creating)).Message;
        Assert.Contains("won / lost", Err(new("won", "X", 10, 1, null, null)));
        Assert.Contains("chữ thường không dấu", Err(new("khảo sát", "X", 10, 1, null, null)));
        Assert.Contains("0 đến 100", Err(new("a", "X", 120, 1, null, null)));
        Assert.Contains("#RRGGBB", Err(new("a", "X", 10, 1, "red", null)));
        Assert.Contains("1 đến 3650", Err(new("a", "X", 10, 1, null, 0)));
        // Giai đoạn kết thúc: xác suất cố định, luôn dùng, không cảnh báo đứng yên.
        var won = CrmRules.ValidateStage(new CrmStageInput("won", "Chốt đơn", 40, 90, null, 5, false), "won", false);
        Assert.Equal((100, true, (int?)null, "Chốt đơn"), (won.Probability, won.IsActive, won.StaleDays, won.Name));
        Assert.Equal(0, CrmRules.ValidateStage(new CrmStageInput("lost", "Thua", 40, 91, null, null), "lost", false).Probability);
    }

    [Fact]
    public void Stale_and_stage_durations()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0);
        Assert.Equal(10, CrmRules.StaleDays("open", 7, now.AddDays(-10), now));
        Assert.Null(CrmRules.StaleDays("open", 7, now.AddDays(-5), now));
        Assert.Null(CrmRules.StaleDays("won", 7, now.AddDays(-30), now));
        Assert.Null(CrmRules.StaleDays("open", null, now.AddDays(-30), now));
        var ch = new List<StageChange>
        {
            new(1, null, "new", now.AddDays(-10)), new(1, "new", "proposal", now.AddDays(-8)), new(1, "proposal", "won", now.AddDays(-2)),
            new(2, null, "new", now.AddDays(-6)), new(2, "new", "proposal", now.AddDays(-2)),
        };
        var d = CrmRules.StageDurations(ch, now);
        Assert.Equal((2, 3.0m), d["new"]);        // 2 ngày và 4 ngày
        Assert.Equal((1, 6.0m), d["proposal"]);   // cơ hội 2 còn ở proposal: không tính khi includeOpen = false
        Assert.False(d.ContainsKey("won"));
        Assert.Equal((2, 4.0m), CrmRules.StageDurations(ch, now, includeOpen: true)["proposal"]);
    }

    [Fact]
    public void Visibility_rule()
    {
        int[] mine = [7, 8];   // 7 = mình, 8 = thành viên nhóm mình quản lý
        Assert.True(CrmRules.CanSee(null, 99, 99, 7));     // crm.all
        Assert.True(CrmRules.CanSee(mine, 7, 1, 7));
        Assert.True(CrmRules.CanSee(mine, 8, 1, 7));
        Assert.False(CrmRules.CanSee(mine, 9, 7, 7));      // người khác phụ trách — kể cả mình tạo
        Assert.True(CrmRules.CanSee(mine, null, 7, 7));    // chưa giao: người tạo
        Assert.False(CrmRules.CanSee(mine, null, 9, 7));
        Assert.Contains(ScarletSails.Erp.Api.Infrastructure.Perm.CrmAll, ScarletSails.Erp.Api.Infrastructure.Perm.All);
    }

    private static CaseInput Cs(int? partner = 1, string? name = null, string? subject = "May in loi", string? priority = null, string? channel = null, string? phone = null)
        => new(null, partner, null, name, phone, null, subject, null, null, priority, channel, null);

    [Fact]
    public void Case_validation_and_status()
    {
        var c = CaseRules.Validate(Cs());
        Assert.Equal(("normal", "phone"), (c.Priority, c.Channel));
        string Err(CaseInput i) => Assert.Throws<ErpException>(() => CaseRules.Validate(i)).Message;
        Assert.Contains("tiêu đề", Err(Cs(subject: " ")));
        Assert.Contains("khách hàng hoặc nhập tên", Err(Cs(partner: null)));
        Assert.Equal("Khach le", CaseRules.Validate(Cs(partner: null, name: " Khach le ")).RequesterName);
        Assert.Contains("ưu tiên", Err(Cs(priority: "max")));
        Assert.Contains("Kênh", Err(Cs(channel: "fax")));
        Assert.Contains("8–15", Err(Cs(phone: "123")));

        Assert.Null(CaseRules.CheckStatus("new", "in_progress", null));
        Assert.Null(CaseRules.CheckStatus("waiting_customer", "resolved", "Da thay linh kien"));
        Assert.Contains("cách giải quyết", CaseRules.CheckStatus("in_progress", "resolved", " "));
        Assert.Contains("lý do huỷ", CaseRules.CheckStatus("new", "cancelled", null));
        Assert.Null(CaseRules.CheckStatus("resolved", "in_progress", null));   // mở lại
        Assert.Contains("Không chuyển được", CaseRules.CheckStatus("closed", "in_progress", null));
        Assert.Contains("Không chuyển được", CaseRules.CheckStatus("new", "closed", null));
        Assert.Contains("đang ở trạng thái", CaseRules.CheckStatus("new", "new", null));
        Assert.True(CaseRules.IsOpen("waiting_customer"));
        Assert.False(CaseRules.IsOpen("resolved"));
    }

    [Fact]
    public void Sla_rules()
    {
        Assert.Contains("không được ngắn hơn", Assert.Throws<ErpException>(() => CaseRules.ValidateSla(new SlaInput("high", 8, 4))).Message);
        Assert.Contains("1 đến 8760", Assert.Throws<ErpException>(() => CaseRules.ValidateSla(new SlaInput("high", 0, 4))).Message);
        Assert.Contains("ưu tiên", Assert.Throws<ErpException>(() => CaseRules.ValidateSla(new SlaInput("x", 1, 4))).Message);
        Assert.All(CaseRules.Priorities.Keys, k => Assert.True(CaseRules.DefaultSla.ContainsKey(k)));
        var now = new DateTime(2026, 12, 14, 12, 0, 0);
        Assert.Equal("done", CaseRules.SlaState(now, now.AddHours(-1), now));
        Assert.Equal("late", CaseRules.SlaState(now.AddHours(-2), now.AddHours(-1), now));
        Assert.Equal("breached", CaseRules.SlaState(now.AddHours(-1), null, now));
        Assert.Equal("due", CaseRules.SlaState(now.AddHours(1), null, now));
    }

    [Fact]
    public void Customer360_names_and_period()
    {
        Assert.Equal("Hoá đơn bán hàng", Customer360Rules.VoucherName("HD"));
        Assert.Equal("Giảm giá hàng bán", Customer360Rules.VoucherName("TL", priceOnly: true));
        Assert.Equal("Giấy báo có", Customer360Rules.VoucherName("BC"));
        Assert.Equal("Chứng từ ZZ", Customer360Rules.VoucherName("ZZ"));
        Assert.Equal("Báo giá", Customer360Rules.OrderName("QT"));
        Assert.Equal(12, Customer360Rules.Months(null));
        Assert.Equal(60, Customer360Rules.Months(60));
        Assert.Throws<ErpException>(() => Customer360Rules.Months(0));
        Assert.Throws<ErpException>(() => Customer360Rules.Months(61));
    }

    [Fact]
    public void Care_rule_validation_and_render()
    {
        CareRuleInput R(string trigger = "no_purchase", int days = 60, string kind = "call", string mode = "fixed", int user = 1, int dueDays = 0, int hour = 9, string subject = "Goi {khach}")
            => new("Quy tac", trigger, days, null, kind, subject, mode, user, dueDays, hour);
        Assert.Equal("Quy tac", CareRules.Validate(R() with { Name = "  Quy tac " }).Name);
        Assert.Throws<ErpException>(() => CareRules.Validate(R(trigger: "x")));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(days: 0)));          // không mua: ít nhất 1 ngày
        CareRules.Validate(R(trigger: "after_invoice", days: 0));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(trigger: "birthday", days: 61)));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(kind: "sms")));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(mode: "random")));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(user: 0)));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(dueDays: 91)));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(hour: 24)));
        Assert.Throws<ErpException>(() => CareRules.Validate(R(subject: " ")));
        Assert.Equal("Goi Cong ty A (KH01) — anh Ba, HD0001 ngay 05/03/2026 sau 30 ngay",
            CareRules.Render("Goi {khach} ({ma_khach}) — anh {lien_he}, {chung_tu} ngay {ngay} sau {so_ngay} ngay", "Cong ty A", "KH01", "Ba", "HD0001", new DateTime(2026, 3, 5), 30));
        Assert.Equal(250, CareRules.Render("{khach}", new string('x', 300), null, null, null, DateTime.Today, 1).Length);
    }

    [Fact]
    public void Target_rules()
    {
        TargetInput T(string kind = "month", int no = 3, string scope = "owner", int? subject = 5, string metric = "won_value", decimal amount = 100)
            => new(2026, kind, no, scope, subject, metric, amount);
        TargetRules.Validate(T());
        TargetRules.Validate(T(scope: "company", subject: null, metric: "revenue"));
        TargetRules.Validate(T(scope: "salesperson", metric: "revenue"));
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(metric: "revenue")));             // người phụ trách không đo doanh thu chứng từ
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(scope: "salesperson")));         // nhân viên bán hàng không đo cơ hội
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(no: 13)));
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(kind: "quarter", no: 5)));
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(kind: "year", no: 2)));
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(scope: "company")));             // đơn vị không có đối tượng
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(subject: null)));
        Assert.Throws<ErpException>(() => TargetRules.Validate(T(amount: 0)));
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2026, 6, 30)), TargetRules.Range(2026, "quarter", 2));
        Assert.Equal((new DateTime(2026, 2, 1), new DateTime(2026, 2, 28)), TargetRules.Range(2026, "month", 2));
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), TargetRules.Range(2026, "year", 1));
        Assert.Equal(0m, TargetRules.Elapsed(new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), new DateTime(2026, 3, 31)));
        Assert.Equal(0.5m, TargetRules.Elapsed(new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), new DateTime(2026, 4, 15)));
        Assert.Equal(1m, TargetRules.Elapsed(new DateTime(2026, 4, 1), new DateTime(2026, 4, 30), new DateTime(2026, 5, 2)));
        Assert.Equal(200m, TargetRules.RunRate(100, 0.5m));
        Assert.Equal(0m, TargetRules.RunRate(100, 0));
    }
}
