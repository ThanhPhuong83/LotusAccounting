using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.RecurringVoucher;

namespace ScarletSails.Erp.Tests;

public class RecurringVoucherTests
{
    [Fact]
    public void Monthly_on_day_31_uses_last_day_of_short_months()
    {
        var o = Occurrences(new Rule("monthly", 31, new DateTime(2026, 1, 1), null), new DateTime(2026, 4, 30));
        Assert.Equal(["2026-01", "2026-02", "2026-03", "2026-04"], o.Select(x => x.Period));
        Assert.Equal([31, 28, 31, 30], o.Select(x => x.Date.Day));
    }

    [Fact]
    public void Day_zero_is_month_end_and_start_date_skips_earlier_days()
    {
        var o = Occurrences(new Rule("monthly", 10, new DateTime(2026, 1, 15), null), new DateTime(2026, 3, 31));
        Assert.Equal([new DateTime(2026, 2, 10), new DateTime(2026, 3, 10)], o.Select(x => x.Date)); // 10/01 trước ngày bắt đầu
        var end = Occurrences(new Rule("monthly", 0, new DateTime(2026, 2, 1), null), new DateTime(2026, 2, 28));
        Assert.Equal(new DateTime(2026, 2, 28), Assert.Single(end).Date);
    }

    [Fact]
    public void Quarterly_and_yearly_periods_and_end_date()
    {
        var q = Occurrences(new Rule("quarterly", 0, new DateTime(2026, 3, 1), new DateTime(2026, 12, 1)), new DateTime(2027, 12, 31));
        Assert.Equal(["2026-Q1", "2026-Q2", "2026-Q3"], q.Select(x => x.Period)); // 31/12 sau ngày kết thúc 01/12
        var y = Occurrences(new Rule("yearly", 15, new DateTime(2025, 6, 1), null), new DateTime(2027, 6, 14));
        Assert.Equal(["2025", "2026"], y.Select(x => x.Period));
    }

    [Fact]
    public void Next_occurrence_after_a_date()
    {
        var r = new Rule("monthly", 5, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));
        Assert.Equal(new DateTime(2026, 1, 5), Next(r, new DateTime(2025, 12, 31))!.Date);
        Assert.Equal(new DateTime(2026, 3, 5), Next(r, new DateTime(2026, 2, 5))!.Date);
        Assert.Null(Next(r, new DateTime(2026, 3, 5)));
    }

    [Fact]
    public void Description_placeholders()
    {
        var d = new DateTime(2026, 5, 31);
        Assert.Equal("Tiền thuê văn phòng tháng 05/2026", Fill("Tiền thuê văn phòng {ky}", d, "monthly"));
        Assert.Equal("Phí quý 2/2026 (05/2026, 2026)", Fill("Phí {ky} ({thang}, {nam})", d, "quarterly"));
        Assert.Equal("Phí năm 2026", Fill("Phí {KY}", d, "yearly"));
        Assert.Null(Fill(null, d, "monthly"));
    }
    [Fact]
    public void Auto_mark_when_saving_template()
    {
        var today = new DateTime(2026, 12, 9);
        Assert.Equal(new DateTime(2026, 12, 8), AutoAfterOnSave(false, null, true, today));                          // vừa bật: kỳ hôm nay được tự lập
        Assert.Equal(new DateTime(2026, 11, 30), AutoAfterOnSave(true, new DateTime(2026, 11, 30), true, today));     // lưu lại: giữ mốc, không lập bù
        Assert.Equal(new DateTime(2026, 12, 8), AutoAfterOnSave(true, null, true, today));
        Assert.Null(AutoAfterOnSave(true, new DateTime(2026, 11, 30), false, today));                                 // tắt: bỏ mốc
        Assert.Null(AutoAfterOnSave(false, null, false, today));
    }

    [Fact]
    public void Auto_periods_after_mark_until_today_in_date_order()
    {
        var rule = new Rule("monthly", 0, new DateTime(2026, 1, 1), null);
        var due = Occurrences(rule, new DateTime(2027, 3, 31)).OrderByDescending(o => o.Date).ToList();
        var today = new DateTime(2026, 12, 9);
        Assert.Equal(["2026-09", "2026-10", "2026-11"], AutoPeriods(due, o => o.Date, new DateTime(2026, 8, 31), today).Select(o => o.Period));
        Assert.Empty(AutoPeriods(due, o => o.Date, null, today));                                                   // chưa bật tự lập
        Assert.Empty(AutoPeriods(due, o => o.Date, new DateTime(2026, 12, 8), today));                              // kỳ 12 (31/12) chưa đến ngày
        // Xoá chứng từ đã tự lập kỳ 10: kỳ 10 lại "đến hạn" nhưng nằm trước mốc → không tự lập lại.
        var afterDelete = due.Where(o => o.Period is "2026-10" or "2026-12").ToList();
        Assert.Empty(AutoPeriods(afterDelete, o => o.Date, new DateTime(2026, 11, 30), today));
        Assert.Equal(["2026-12"], AutoPeriods(afterDelete, o => o.Date, new DateTime(2026, 11, 30), new DateTime(2026, 12, 31)).Select(o => o.Period));
    }

    [Fact]
    public void Foreign_template_rate_per_period()
    {
        Assert.Equal(25_400m, RecurringVoucher.PeriodRate("day", null, 25_400, 25_350));
        Assert.Null(RecurringVoucher.PeriodRate("day", null, null, 25_350));            // chưa có tỷ giá danh mục → kỳ báo lỗi
        Assert.Equal(25_350m, RecurringVoucher.PeriodRate("book", null, 25_400, 25_350));
        Assert.Equal(25_400m, RecurringVoucher.PeriodRate("book", null, 25_400, null)); // quỹ hết số dư → danh mục
        Assert.Equal(24_000m, RecurringVoucher.PeriodRate("fixed", 24_000, 25_400, 25_350));
    }

    [Fact]
    public void Foreign_template_rate_settings_are_checked()
    {
        Assert.Null(RecurringVoucher.RateProblem("VND", "whatever", null, "PT"));
        Assert.Null(RecurringVoucher.RateProblem("USD", "day", null, "PK"));
        Assert.Null(RecurringVoucher.RateProblem("USD", "book", null, "BN"));
        Assert.Null(RecurringVoucher.RateProblem("USD", "fixed", 24_000.5m, "PC"));
        Assert.Contains("phiếu chi / giấy báo nợ", RecurringVoucher.RateProblem("USD", "book", null, "PT"));
        Assert.Contains("Chưa nhập tỷ giá cố định", RecurringVoucher.RateProblem("USD", "fixed", null, "PK"));
        Assert.Contains("tối đa 4 số lẻ", RecurringVoucher.RateProblem("USD", "fixed", 24_000.12345m, "PK"));
        Assert.Contains("danh mục ngày lập", RecurringVoucher.RateProblem("USD", "monthly", null, "PK"));
    }
}
