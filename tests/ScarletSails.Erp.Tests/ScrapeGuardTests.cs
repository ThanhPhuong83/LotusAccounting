using System.IO.Compression;
using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Chống quét dữ liệu (236): kiểm cấu hình, nhận diện bot, đường dẫn mở từng bản ghi, bộ đếm cửa sổ trượt, dấu người xuất.</summary>
public class ScrapeGuardTests
{
    private static ScrapeSettings Ok() => new() { BotAgents = ["GPTBot", "ClaudeBot"] };

    [Fact]
    public void Validate_defaults_and_limits()
    {
        Assert.Empty(ScrapeRules.Validate(Ok(), out var bots));
        Assert.Equal(["GPTBot", "ClaudeBot"], bots);

        var s = Ok();
        s.UserPerMinute = 30; s.IpPerMinute = 50; s.WindowMinutes = 0; s.ReadLimit = 10; s.DetailLimit = 5; s.ExportRowsPerDay = 10;
        var errs = ScrapeRules.Validate(s, out _);
        Assert.Contains(errs, e => e.Contains("tối thiểu 60"));
        Assert.Contains(errs, e => e.Contains("tối thiểu 120"));
        Assert.Contains(errs, e => e.Contains("1 đến 60 phút"));
        Assert.Contains(errs, e => e.Contains("tối thiểu 100 trong cửa sổ"));
        Assert.Contains(errs, e => e.Contains("tối thiểu 50"));
        Assert.Contains(errs, e => e.Contains("tối thiểu 100 dòng"));

        // 0 = không giới hạn / tắt — hợp lệ.
        s = Ok(); s.UserPerMinute = 0; s.IpPerMinute = 0; s.ReadLimit = 0; s.DetailLimit = 0; s.ExportRowsPerDay = 0;
        Assert.Empty(ScrapeRules.Validate(s, out _));

        s = Ok(); s.UserPerMinute = 2000; s.IpPerMinute = 1000;
        Assert.Contains(ScrapeRules.Validate(s, out _), e => e.Contains("không được nhỏ hơn giới hạn theo tài khoản"));
    }

    [Fact]
    public void Validate_bot_list()
    {
        var s = Ok();
        s.BotAgents = [" GPTBot ", "gptbot", "", "ab", "CCBot"];
        var errs = ScrapeRules.Validate(s, out var bots);
        Assert.Equal(["GPTBot", "CCBot"], bots);
        Assert.Contains(errs, e => e.Contains("\"ab\" phải dài 3–60"));

        s = Ok(); s.BotAgents = [];
        Assert.Contains(ScrapeRules.Validate(s, out _), e => e.Contains("ít nhất một mẫu"));
        s.BlockBots = false;
        Assert.Empty(ScrapeRules.Validate(s, out _));
        s.BotAgents = Enumerable.Range(0, 101).Select(i => $"bot{i:000}").ToArray();
        Assert.Contains(ScrapeRules.Validate(s, out _), e => e.Contains("Tối đa 100"));
    }

    [Fact]
    public void Bot_match_and_paths()
    {
        string[] p = ["GPTBot", "ClaudeBot"];
        Assert.Equal("GPTBot", ScrapeRules.BotMatch("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; gptbot/1.2; +https://openai.com/gptbot)", p));
        Assert.Equal("ClaudeBot", ScrapeRules.BotMatch("ClaudeBot/1.0", p));
        Assert.Null(ScrapeRules.BotMatch("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0", p));
        Assert.Null(ScrapeRules.BotMatch(null, p));

        Assert.True(ScrapeRules.IsDetailPath("/api/vouchers/123"));
        Assert.True(ScrapeRules.IsDetailPath("/api/partners/45/contacts"));
        Assert.False(ScrapeRules.IsDetailPath("/api/vouchers"));
        Assert.False(ScrapeRules.IsDetailPath("/api/reports/s38-dn"));
        Assert.False(ScrapeRules.IsDetailPath("/api/x/12345678901234"));   // quá 12 chữ số: không phải mã bản ghi
        Assert.True(ScrapeRules.Ignored("/api/ping"));
        Assert.False(ScrapeRules.Ignored("/api/partners"));
        Assert.False(ScrapeRules.Notifies("bot"));
        Assert.True(ScrapeRules.Notifies("detail_scan"));
    }

    [Fact]
    public void Sliding_counter_window()
    {
        var c = new SlidingCounter(12, 5);   // 60 giây
        var t0 = new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 10; i++) c.Hit(t0.AddSeconds(i));
        Assert.Equal(10, c.Total(t0.AddSeconds(30)));
        Assert.Equal(11, c.Hit(t0.AddSeconds(55)));
        // Sau 60 giây các ô đầu rơi khỏi cửa sổ.
        Assert.Equal(1, c.Total(t0.AddSeconds(70)));
        Assert.Equal(0, c.Total(t0.AddMinutes(5)));
        // Ô cũ bị dùng lại sau một vòng thì đếm lại từ 0.
        Assert.Equal(1, c.Hit(t0.AddSeconds(120)));

        var w = new SlidingCounter(10, 60);  // 10 phút
        for (var m = 0; m < 10; m++) w.Hit(t0.AddMinutes(m));
        Assert.Equal(10, w.Total(t0.AddMinutes(9)));
        Assert.Equal(5, w.Total(t0.AddMinutes(14)));
    }

    [Fact]
    public void Export_stamp_and_quota_message()
    {
        var now = new DateTime(2026, 12, 15, 14, 5, 0);
        Assert.Equal("Xuất bởi ketoan1 (Nguyễn Văn A) lúc 15/12/2026 14:05", ScrapeRules.Stamp("ketoan1", "Nguyễn Văn A", now));
        Assert.Equal("Xuất bởi admin lúc 15/12/2026 14:05", ScrapeRules.Stamp("admin", "admin", now));
        Assert.Contains("đã hết hạn mức 1.000 dòng", ScrapeRules.ExportQuotaMessage(1000, 0, 1000).Replace(',', '.'));
        Assert.Contains("Tệp này có 300 dòng", ScrapeRules.ExportQuotaMessage(800, 300, 1000));
    }

    [Fact]
    public void Excel_footer_carries_stamp()
    {
        var req = new XlsxRequest("Danh sách", null, [new XlsxColumn("Mã", "text", null)], [[JsonDocument.Parse("\"KH01\"").RootElement]], null, null);
        static string Sheet(byte[] bytes)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            using var r = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            return r.ReadToEnd();
        }
        var with = Sheet(Excel.Write(req, "Cty A", "Xuất bởi a&b lúc 15/12/2026 14:05"));
        Assert.Contains("<oddFooter>&amp;LXuất bởi a&amp;&amp;b lúc 15/12/2026 14:05&amp;RTrang &amp;P/&amp;N</oddFooter>", with);
        var without = Sheet(Excel.Write(req, "Cty A"));
        Assert.Contains("<oddFooter>&amp;RTrang &amp;P/&amp;N</oddFooter>", without);
        // headerFooter đứng sau pageSetup (đúng thứ tự lược đồ — Excel mới mở được).
        Assert.True(with.IndexOf("<headerFooter", StringComparison.Ordinal) > with.IndexOf("<pageSetup", StringComparison.Ordinal));
    }

    [Fact]
    public void Honeytoken_refs_from_path_and_query()
    {
        static KeyValuePair<string, string?> Q(string k, string v) => new(k, v);
        Assert.Equal([("partner", 15)], ScrapeRules.HoneyRefs("/api/crm/customers/15/360", []));
        Assert.Equal([("lead", 7)], ScrapeRules.HoneyRefs("/api/crm/leads/7", []));
        Assert.Equal([("item", 3)], ScrapeRules.HoneyRefs("/api/items/3/units", []));
        Assert.Equal([("item", 3)], ScrapeRules.HoneyRefs("/api/atp/items/3", []));
        Assert.Equal([("item", 3)], ScrapeRules.HoneyRefs("/api/routings/3/standard-cost", []));
        Assert.Equal([("partner", 15)], ScrapeRules.HoneyRefs("/api/pdp/subjects/partner/15/export", []));
        Assert.Equal([("item", 8)], ScrapeRules.HoneyRefs("/api/inventory/card", [new("item", "8")]));
        Assert.Empty(ScrapeRules.HoneyRefs("/api/partners", []));                       // danh sách thường không tính
        Assert.Empty(ScrapeRules.HoneyRefs("/api/partners/groups", []));
        Assert.Empty(ScrapeRules.HoneyRefs("/api/vouchers/15", []));
        var q = ScrapeRules.HoneyRefs("/api/reports/partner-ledger", [Q("partnerId", "15"), Q("from", "2026-01-01"), Q("itemIds", "3, 4,x"), Q("lead_id", "abc")]);
        Assert.Equal(new HashSet<(string, int)> { ("partner", 15), ("item", 3), ("item", 4) }, q);
        Assert.Contains(("partner", 9), ScrapeRules.HoneyRefs("/api/crm/contacts", [Q("PARTNER_ID", "9")]));   // tên tham số không phân biệt hoa thường
    }

    [Fact]
    public void Role_limit_validation()
    {
        var g = new ScrapeSettings { IpPerMinute = 3000 };
        Assert.Empty(ScrapeRules.ValidateRoleLimit(null, null, null, g));
        Assert.Empty(ScrapeRules.ValidateRoleLimit(2000, 0, 50, g));
        Assert.Contains(ScrapeRules.ValidateRoleLimit(30, null, null, g), e => e.Contains("tối thiểu 60"));
        Assert.Contains(ScrapeRules.ValidateRoleLimit(5000, null, null, g), e => e.Contains("không vượt giới hạn theo IP"));
        Assert.Contains(ScrapeRules.ValidateRoleLimit(0, null, null, g), e => e.Contains("không vượt giới hạn theo IP"));   // 0 = không giới hạn > IP
        Assert.Empty(ScrapeRules.ValidateRoleLimit(0, null, null, new ScrapeSettings { IpPerMinute = 0 }));
        Assert.Contains(ScrapeRules.ValidateRoleLimit(null, 50, null, g), e => e.Contains("tối thiểu 100"));
        Assert.Contains(ScrapeRules.ValidateRoleLimit(null, null, 5, g), e => e.Contains("tối thiểu 10"));
        Assert.Contains("honeytoken", ScrapeRules.KindLabels.Keys);
        Assert.True(ScrapeRules.Notifies("honeytoken"));
    }
}
