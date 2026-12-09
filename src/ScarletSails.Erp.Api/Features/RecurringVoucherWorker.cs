using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chứng từ định kỳ tự lập: mỗi lượt đi qua các đơn vị đang hoạt động có mẫu bật tự lập và lập các kỳ đã đến ngày.
/// Nhiều tiến trình API chạy cùng lúc: khoá advisory (bỏ lượt nếu tiến trình khác đang chạy).
/// </summary>
public sealed class RecurringVoucherService(Db db, VoucherService vouchers, TradeService trades, ILogger<RecurringVoucherService> log)
{
    /// <summary>Một lượt tự lập; trả số chứng từ đã lập.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('recurring-vouchers'))")) return 0;
        try
        {
            var companies = (await conn.QueryAsync<int>("""
                select distinct t.company_id from voucher_templates t join companies c on c.id = t.company_id
                where t.auto_generate and t.is_active and c.is_active order by 1
                """)).ToList();
            var created = 0;
            foreach (var companyId in companies)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = await VoucherTemplateEndpoints.AutoRunAsync(conn, vouchers, trades, companyId, DateTime.Today, log, notify: true);
                    created += r.Count(x => x.Ok);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Chứng từ định kỳ tự lập: đơn vị {Company} lỗi.", companyId);
                }
            }
            return created;
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('recurring-vouchers'))");
        }
    }
}

/// <summary>Chạy tự lập chứng từ định kỳ (mặc định 60 phút một lần; tắt bằng RecurringVouchers:Enabled=false).</summary>
public sealed class RecurringVoucherWorker(RecurringVoucherService svc, IConfiguration cfg, ILogger<RecurringVoucherWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["RecurringVouchers:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var minutes = int.TryParse(cfg["RecurringVouchers:IntervalMinutes"], out var m) && m > 0 ? m : 60;
        var delay = int.TryParse(cfg["RecurringVouchers:StartDelaySeconds"], out var s) && s >= 0 ? s : 90;
        try { await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await svc.RunAsync(stoppingToken);
                if (n > 0) log.LogInformation("Đã tự lập {Count} chứng từ định kỳ.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Tự lập chứng từ định kỳ lỗi.");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
