using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Đối chiếu ngân hàng (254): khớp lại sao kê chưa khớp hết với sổ, rồi đề xuất giấy báo có / báo nợ cho dòng còn lại (<see cref="BankAgentRules"/>). Mức chỉ gợi ý: một việc mỗi sao kê,
/// người dùng chọn dòng rồi lập. Mức tự ghi sổ: dòng đủ căn cứ và không vượt mức tiền thì lập và ghi sổ, mỗi dòng một giao dịch. Lập xong đối trừ luôn với hoá đơn đúng số tiền.
/// Giấy báo lập từ sao kê luôn là chứng từ đã ghi sổ (tiền đã đi qua ngân hàng) nên không có mức lập nháp.
/// </summary>
public sealed class BankMatchAgent(Db db, VoucherService vouchers, AgentAi ai, ILogger<BankMatchAgent> log) : IAgent
{
    public string Code => AgentRules.BankMatch;

    public sealed class Config
    {
        /// <summary>Chỉ xét sao kê kết thúc trong số ngày gần đây.</summary>
        public int Days { get; set; } = 90;
        public bool UseAi { get; set; }
        public decimal MaxAmount { get; set; } = 20_000_000;
    }

    private sealed record Row(long LineId, DateTime Date, string? Description, string? Counterparty, decimal Amount, string? Account, int? PartnerId, string? PartnerName, string Reason, bool Sure, bool Manual,
        List<BankAgentRules.OpenDoc> Docs)
    {
        public bool Ai { get; init; }
        /// <summary>Người duyệt đổi tài khoản, đối tượng khác gợi ý.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool Picked { get; init; }
    }

    public void CheckConfig(AgentSetting s)
    {
        Config c;
        try { c = s.ConfigAs<Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.Days is < 1 or > 400) throw new ErpException("Số ngày xét sao kê từ 1 đến 400.");
        if (c.MaxAmount is < 0 or > 1_000_000_000_000m) throw new ErpException("Mức tiền tự ghi sổ không hợp lệ.");
    }

    private static string Key(int id) => $"st:{id}";
    private static string Left(int unsettled) => unsettled == 0 ? "" : $" {unsettled} giấy báo chưa đối trừ được với hoá đơn, xem ở Việc chờ.";

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<Config>();
        List<int> ids;
        string? aiNote = null;
        await using (var conn = await db.OpenAsync(c.Ct))
        {
            ids = (await conn.QueryAsync<int>("""
                select s.id from bank_statements s where s.company_id = @CompanyId and s.to_date >= @from::date
                  and exists(select 1 from bank_statement_lines l where l.statement_id = s.id and l.voucher_id is null) order by s.from_date, s.id
                """, new { c.CompanyId, from = TodoDigest.VnNow(DateTime.UtcNow).Date.AddDays(-cfg.Days) })).ToList();
            if (cfg.UseAi && await ai.WhyOffAsync(conn, c.CompanyId) is { } off) (cfg.UseAi, aiNote) = (false, off);
            // Sao kê đã khớp hết hoặc đã xoá: đóng việc.
            var keys = ids.Select(Key).ToHashSet();
            var gone = (await conn.QueryAsync<string>("select item_key from agent_items where company_id = @CompanyId and agent = @Code and status = 'open' and item_key like 'st:%'", new { c.CompanyId, Code })).Where(k => !keys.Contains(k)).ToArray();
            if (gone.Length > 0) await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, gone, "Sao kê đã khớp hết hoặc đã xoá.");
            // Giấy báo chưa đối trừ: đã đối trừ ở màn khác, hoặc giấy báo không còn thì đóng việc.
            await conn.ExecuteAsync("""
                update agent_items i set status = 'done', decided_at = now(), updated_at = now(), result = case when v.id is null then 'Giấy báo không còn.' else 'Đã đối trừ.' end
                from agent_items x left join vouchers v on v.id = x.voucher_id and v.status = 'posted'
                where i.id = x.id and x.company_id = @CompanyId and x.agent = @Code and x.kind = 'settle' and x.status = 'open'
                  and (v.id is null or (select coalesce(sum(d.amount), 0) from debt_settlements d where d.payment_voucher_id = v.id) >= x.amount)
                """, new { c.CompanyId, Code });
        }
        int found = 0, matched = 0, made = 0, errors = 0, unsettled = 0;
        foreach (var id in ids)
        {
            c.Ct.ThrowIfCancellationRequested();
            await using (var conn = await db.OpenAsync(c.Ct))
            {
                await using var tx = await conn.BeginTransactionAsync(c.Ct);
                found += await conn.ExecuteScalarAsync<int>("select count(*)::int from bank_statement_lines where statement_id = @id and voucher_id is null", new { id }, tx);
                matched += await BankReconEndpoints.AutoMatchAsync(conn, tx, c.CompanyId, id);
                await tx.CommitAsync(c.Ct);
            }
            var (rows, _) = await RowsAsync(c.CompanyId, id, c.Ct);
            if (rows is not null && c.Setting.Mode == AgentRules.Auto)
                foreach (var r in rows.Where(r => r.Sure && Math.Abs(r.Amount) <= cfg.MaxAmount).ToList())
                {
                    c.Ct.ThrowIfCancellationRequested();
                    try { unsettled += (await CreateAsync(c.CompanyId, c.RunAs, id, [r])).Unsettled; made++; }
                    catch (Exception e) when (e is ErpException or PostgresException)
                    {
                        errors++;
                        log.LogInformation("Agent ngân hàng: dòng {Line} chưa lập được ({Message})", r.LineId, e is PostgresException p ? p.SqlState : e.Message);
                    }
                }
            if (await RefreshAsync(c.CompanyId, id, c.RunId, cfg.UseAi ? c.RunAs : null, c.Ct) is { } note) aiNote ??= note;
        }
        await using var end = await db.OpenAsync(c.Ct);
        var waiting = await end.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        var msg = found == 0 ? "Không có dòng sao kê nào chưa khớp." : $"Xét {found} dòng sao kê chưa khớp: khớp {matched}{(c.Setting.Mode == AgentRules.Auto ? $", lập và ghi sổ {made} chứng từ" : "")}{(errors > 0 ? $", {errors} dòng chưa lập được" : "")}.";
        msg += Left(unsettled);
        return new(found, matched + made, waiting, errors, msg + (aiNote is null ? "" : $" Không dùng được AI: {aiNote}"));
    }

    /// <summary>Dòng chưa có chứng từ của một sao kê kèm bút toán gợi ý; null = tài khoản ngoại tệ, vàng (lập ở màn đối chiếu vì cần tỷ giá).</summary>
    private async Task<(List<Row>? Rows, BankReconEndpoints.Bank Bank)> RowsAsync(int companyId, int statementId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var s = await conn.QuerySingleAsync<(int BankId, DateTime From, DateTime To)>("select bank_account_id, from_date::timestamp, to_date::timestamp from bank_statements where id = @statementId and company_id = @companyId",
            new { statementId, companyId });
        var bank = await BankReconEndpoints.BankAsync(conn, companyId, s.BankId);
        if (bank.Foreign) return (null, bank);
        var lines = (await conn.QueryAsync<BankAgentRules.Line>("""
            select id as "Id", txn_date::timestamp as "Date", amount as "Amount", description as "Description", counterparty as "Counterparty"
            from bank_statement_lines where statement_id = @statementId and voucher_id is null order by line_no
            """, new { statementId })).ToList();
        if (lines.Count == 0) return ([], bank);
        var partners = (await conn.QueryAsync<(int Id, string Code, string Name, string? Tax, string? Bank)>(
            "select id, code, name, tax_code, bank_account_no from partners where company_id = @companyId and is_active", new { companyId })).ToList();
        async Task<List<BankAgentRules.Party>> PartiesAsync(string account)
        {
            var open = (await DebtEndpoints.AgingAsync(conn, companyId, account, s.To, null)).Partners.ToDictionary(p => p.PartnerId, p => p.Docs.Where(d => d.Remaining > 0 && (d.VoucherId is not null || d.OpeningId is not null))
                .Select(d => new BankAgentRules.OpenDoc(d.VoucherId, d.OpeningId, d.DocNo, d.InvoiceNo, d.Remaining, d.Amount - d.Settled)).ToList());
            return partners.Select(p => new BankAgentRules.Party(p.Id, p.Code, p.Name, p.Tax, p.Bank, open.GetValueOrDefault(p.Id) ?? [])).ToList();
        }
        var receivable = lines.Any(l => l.Amount > 0) ? await PartiesAsync("131") : [];
        var payable = lines.Any(l => l.Amount < 0) ? await PartiesAsync("331") : [];
        var (ar, ap) = (await LeafAsync(conn, companyId, "131"), await LeafAsync(conn, companyId, "331"));
        var own = (await conn.QueryAsync<string>("select account_no from bank_accounts where company_id = @companyId and id <> @BankId", new { companyId, s.BankId })).ToList();
        var used = await BankReconEndpoints.MatchedVouchersAsync(conn, s.BankId);
        var book = (await BankReconEndpoints.BookAsync(conn, companyId, bank, s.From.AddDays(-BankRecon.MaxDayGap), s.To.AddDays(BankRecon.MaxDayGap))).Where(b => !used.Contains(b.VoucherId)).ToList();
        // Cách kế toán đã hạch toán các dòng cùng kiểu diễn giải: chỉ lấy khi luôn cùng một tài khoản, đối tượng.
        var habits = (await conn.QueryAsync<(string? Description, string? Counterparty, bool Inflow, string Account, int? PartnerId)>("""
            select l.description, l.counterparty, l.amount > 0, case when l.amount > 0 then vl.credit_account else vl.debit_account end, vl.partner_id
            from bank_statement_lines l join bank_statements s on s.id = l.statement_id join vouchers v on v.id = l.voucher_id and v.status = 'posted'
            join voucher_lines vl on vl.voucher_id = v.id
            where s.company_id = @companyId and l.match_kind = 'created' and (select count(*) from voucher_lines x where x.voucher_id = v.id) = 1
            order by l.id desc limit 5000
            """, new { companyId })).GroupBy(h => (BankAgentRules.Pattern($"{h.Description} {h.Counterparty}"), h.Inflow)).Where(g => g.Key.Item1.Length >= 4 && g.Select(h => (h.Account, h.PartnerId)).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => new BankAgentRules.Habit(g.First().Account, g.First().PartnerId, g.Count()));
        var names = partners.ToDictionary(p => p.Id, p => p.Name);
        var taken = new HashSet<string>();   // một hoá đơn chỉ gợi ý đối trừ cho một dòng
        return (lines.Select(l =>
        {
            var habit = habits.GetValueOrDefault((BankAgentRules.Pattern($"{l.Description} {l.Counterparty}"), l.Amount > 0));
            var g = BankAgentRules.Suggest(l, l.Amount > 0 ? receivable : payable, own, habit, BankAgentRules.Near(l, book), (l.Amount > 0 ? ar : ap) ?? "");
            var docs = g.Docs.Select(d => $"{d.VoucherId}|{d.OpeningInvoiceId}").ToList();
            var again = docs.Any(taken.Contains);
            if (!again) taken.UnionWith(docs);
            return new Row(l.Id, l.Date, l.Description, l.Counterparty, l.Amount, string.IsNullOrEmpty(g.Account) ? null : g.Account, g.PartnerId, g.PartnerId is int pid ? names.GetValueOrDefault(pid) : null,
                again ? g.Reason + " Dòng khác của sao kê cũng khớp hoá đơn này." : g.Reason, g.Sure && !again && !string.IsNullOrEmpty(g.Account), g.Manual, again ? [] : g.Docs);
        }).ToList(), bank);
    }

    /// <summary>Tài khoản chi tiết để hạch toán: chính nó, hoặc tài khoản con duy nhất; nhiều tài khoản con thì để người chọn.</summary>
    private static async Task<string?> LeafAsync(NpgsqlConnection conn, int companyId, string code)
    {
        var l = (await conn.QueryAsync<string>("""
            select a.code from accounts a where a.company_id = @companyId and a.is_active and a.code like @code || '%'
              and not exists(select 1 from accounts x where x.company_id = a.company_id and x.parent_code = a.code)
            """, new { companyId, code })).ToList();
        return l is [var one] ? one : null;
    }

    /// <summary>Tính lại việc chờ của một sao kê. Trả ghi chú khi không hỏi được AI.</summary>
    private async Task<string?> RefreshAsync(int companyId, int statementId, long? runId, int? aiUser, CancellationToken ct)
    {
        var (rows, bank) = await RowsAsync(companyId, statementId, ct);
        string? note = null;
        await using var conn = await db.OpenAsync(ct);
        var st = await conn.QuerySingleAsync<(DateTime From, DateTime To)>("select from_date::timestamp, to_date::timestamp from bank_statements where id = @statementId", new { statementId });
        var label = $"Sao kê {bank.Code} {st.From:dd'/'MM} – {st.To:dd'/'MM'/'yyyy}";
        var left = rows?.Count ?? await conn.ExecuteScalarAsync<int>("select count(*)::int from bank_statement_lines where statement_id = @statementId and voucher_id is null", new { statementId });
        if (left == 0)
        {
            await AgentItems.CloseAsync(conn, null, companyId, Code, [Key(statementId)], "Sao kê đã khớp hết.");
            return null;
        }
        // Đã xong trước đó mà lại có dòng chưa khớp (bỏ khớp, xoá chứng từ): mở lại. Việc người dùng bỏ qua thì giữ nguyên.
        await conn.ExecuteAsync("update agent_items set status = 'open', decided_at = null, decided_by = null, result = null where company_id = @companyId and agent = @Code and item_key = @key and status = 'done'",
            new { companyId, Code, key = Key(statementId) });
        if (rows is null)
        {
            await AgentItems.PutAsync(conn, null, companyId, Code, runId, new("bank-manual", Key(statementId), "info", $"{label}: {left} dòng chưa có chứng từ", "Tài khoản ngoại tệ hoặc vàng: lập ở màn Đối chiếu ngân hàng để chọn tỷ giá.", null, "cash/bank-reconcile"));
            return null;
        }
        if (aiUser is int uid) (rows, note) = await AskAsync(conn, companyId, uid, statementId, rows, ct);
        var diff = await BankReconEndpoints.DifferenceAsync(conn, companyId, statementId);
        int sure = rows.Count(r => r.Sure), manual = rows.Count(r => r.Manual);
        var detail = string.Join(" ", new[]
        {
            sure > 0 ? $"{sure} dòng đủ căn cứ." : null, rows.Count - sure - manual is > 0 and var look ? $"{look} dòng cần xem." : null, manual > 0 ? $"{manual} dòng xử lý ở màn khác." : null,
            diff is { } x && x != 0 ? $"Số dư sổ sau đối chiếu còn lệch sao kê {DebtSettlementEndpoints.Vnd(x)}." : null,
        }.OfType<string>());
        await AgentItems.PutAsync(conn, null, companyId, Code, runId, new("bank", Key(statementId), diff is { } y && y != 0 ? "warn" : "info", $"{label}: {rows.Count} dòng chưa có chứng từ", detail, null, "cash/bank-reconcile",
            new { statement_id = statementId, lines = rows }));
        return note;
    }

    /// <summary>Lập giấy báo có / báo nợ cho các dòng trong một giao dịch, đối trừ với hoá đơn gợi ý khi vẫn đúng đối tượng.</summary>
    /// <returns>Unsettled: số giấy báo đã ghi sổ mà chưa đối trừ được — mỗi giấy một việc chờ, cùng giao dịch.</returns>
    private async Task<(int Count, string Nos, int Unsettled)> CreateAsync(int companyId, int userId, int statementId, List<Row> rows)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var made = await BankReconEndpoints.CreateAsync(conn, tx, vouchers, companyId, userId, statementId, rows.Select(r => new BankCreateLine(r.LineId, r.Account ?? "", r.PartnerId, null)).ToList());
        foreach (var m in made) await AgentVouchers.RecordAsync(conn, tx, companyId, Code, m.VoucherId, rows.First(r => r.LineId == m.LineId).Picked);
        var unsettled = 0;
        foreach (var r in rows.Where(r => r.Docs.Count > 0 && r.PartnerId is not null))
        {
            var pay = made.First(m => m.LineId == r.LineId);
            await tx.SaveAsync("settle");
            try
            {
                await SettleAsync(conn, tx, companyId, userId, r.Account!, r.PartnerId!.Value, pay.VoucherId, r.Docs);
                await tx.ReleaseAsync("settle");
            }
            // Không đối trừ được (hoá đơn bị chặn thanh toán, vừa được đối trừ): vẫn giữ chứng từ tiền vì tiền đã qua ngân hàng, để lại việc đối trừ cho người.
            catch (Exception e) when (e is ErpException or PostgresException)
            {
                await tx.RollbackAsync("settle");
                unsettled++;
                var docs = string.Join(", ", r.Docs.Select(d => d.InvoiceNo ?? d.DocNo));
                await AgentItems.PutAsync(conn, tx, companyId, Code, null, new("settle", $"settle:{pay.VoucherId}", "warn", $"{pay.VoucherNo}, {r.PartnerName}: đã ghi sổ, chưa đối trừ với hoá đơn",
                    $"Hoá đơn {docs}: {(e is PostgresException p ? p.MessageText : e.Message)} Xử lý nguyên nhân rồi bấm Đối trừ lại, hoặc đối trừ với hoá đơn khác ở màn đối trừ.", Math.Abs(r.Amount),
                    r.Amount > 0 ? "ar/settlements" : "ap/settlements", new { account = r.Account, partner_id = r.PartnerId, docs = r.Docs }, pay.VoucherId));
            }
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "bank-statement", statementId, $"Agent: lập {made.Count} chứng từ từ sao kê: {string.Join(", ", made.Take(20).Select(m => m.VoucherNo))}");
        await tx.CommitAsync();
        return (made.Count, string.Join(", ", made.Take(10).Select(m => m.VoucherNo)) + (made.Count > 10 ? "…" : ""), unsettled);
    }

    private static async Task SettleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, string account, int partnerId, long payment, List<BankAgentRules.OpenDoc> docs)
    {
        await DebtSettlementEndpoints.Lock(conn, tx, companyId, partnerId);
        await DebtSettlementEndpoints.SaveItemsAsync(conn, tx, companyId, userId, account, partnerId, docs.Select(d => new SettlementItem(payment, d.VoucherId, d.OpeningInvoiceId, d.Unsettled)).ToList());
    }

    private sealed record PickLine(long LineId, string? Account, int? PartnerId);
    private sealed record PickInput(List<PickLine>? Lines);
    private static readonly JsonSerializerOptions InJson = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<AgentDecision> ApproveAsync(AgentDecisionContext c)
    {
        if (c.Kind == "settle")
        {
            if (!c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync(c.Ct);
            await using var tx = await conn.BeginTransactionAsync(c.Ct);
            var pay = await conn.ExecuteScalarAsync<long?>("select v.id from agent_items i join vouchers v on v.id = i.voucher_id and v.status = 'posted' where i.id = @ItemId", new { c.ItemId }, tx)
                ?? throw new ErpException("Giấy báo không còn.", 404);
            var docs = c.Payload.GetProperty("docs").Deserialize<List<BankAgentRules.OpenDoc>>(InJson)!;
            try { await SettleAsync(conn, tx, c.CompanyId, c.UserId, c.Payload.GetProperty("account").GetString()!, c.Payload.GetProperty("partner_id").GetInt32(), pay, docs); }
            catch (PostgresException e) { throw new ErpException($"Chưa đối trừ được: {e.MessageText}", 409); }
            await tx.CommitAsync(c.Ct);
            return new("Đã đối trừ với hoá đơn.", pay);
        }
        if (c.Kind != "bank") throw new ErpException("Sao kê này lập ở màn Đối chiếu ngân hàng — bấm Mở màn.");
        if (!c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
        var picks = (c.Input is { ValueKind: JsonValueKind.Object } j ? j.Deserialize<PickInput>(InJson)?.Lines : null) ?? [];
        if (picks.Count == 0) throw new ErpException("Chưa chọn dòng nào.");
        var id = c.Payload.GetProperty("statement_id").GetInt32();
        var rows = (await RowsAsync(c.CompanyId, id, c.Ct)).Rows?.ToDictionary(r => r.LineId) ?? [];
        var use = picks.GroupBy(p => p.LineId).Select(g => g.Last()).Select(p =>
        {
            var r = rows.GetValueOrDefault(p.LineId) ?? throw new ErpException("Có dòng đã có chứng từ — tải lại danh sách.", 409);
            if (r.Manual) throw new ErpException($"Dòng {r.Date:dd'/'MM} {DebtSettlementEndpoints.Vnd(r.Amount)}: {r.Reason}");
            if (string.IsNullOrWhiteSpace(p.Account)) throw new ErpException($"Dòng {r.Date:dd'/'MM} {DebtSettlementEndpoints.Vnd(r.Amount)}: chưa nhập tài khoản đối ứng.");
            var same = p.Account.Trim() == r.Account && p.PartnerId == r.PartnerId;
            return r with { Account = p.Account.Trim(), PartnerId = p.PartnerId, Docs = same ? r.Docs : [], Picked = r.Account is not null && !same };
        }).ToList();
        (int Count, string Nos, int Unsettled) made;
        try { made = await CreateAsync(c.CompanyId, c.UserId, id, use); }
        catch (PostgresException e) when (e.SqlState == "ER001") { throw new ErpException(e.MessageText); }
        await RefreshAsync(c.CompanyId, id, null, null, c.Ct);
        return new($"Đã lập và ghi sổ {made.Count} chứng từ: {made.Nos}.{Left(made.Unsettled)}") { KeepOpen = rows.Count > use.Count };
    }

    // ---------------- AI gợi ý cho dòng chưa tìm được căn cứ ----------------
    private const string Prompt = """
        Bạn giúp kế toán Việt Nam chọn tài khoản đối ứng cho dòng sao kê ngân hàng chưa có chứng từ (số tiền dương là tiền vào, âm là tiền ra).
        Với mỗi dòng trong "lines": chọn account trong danh sách "accounts"; nếu diễn giải chỉ ra đối tượng có trong "partners" thì trả partner_code. Không chắc thì để null.
        Khuôn trả lời: {"lines": [{"id": mã dòng, "account": mã tài khoản hoặc null, "partner_code": mã hoặc null, "reason": lý do, tối đa 20 từ}]}
        """;

    private async Task<(List<Row> Rows, string? Note)> AskAsync(NpgsqlConnection conn, int companyId, int userId, int statementId, List<Row> rows, CancellationToken ct)
    {
        var blank = rows.Where(r => r.Account is null && !r.Manual).ToList();
        if (blank.Count == 0) return (rows, null);
        // Dòng đã hỏi ở lượt trước: giữ gợi ý, không hỏi lại.
        var old = await conn.ExecuteScalarAsync<string?>("select payload::text from agent_items where company_id = @companyId and agent = @Code and item_key = @key and status = 'open'", new { companyId, Code, key = Key(statementId) });
        var known = new Dictionary<long, (string? Account, int? Partner, string Reason)>();
        if (old is not null)
        {
            using var d = JsonDocument.Parse(old);
            if (d.RootElement.TryGetProperty("lines", out var ls))
                foreach (var x in ls.EnumerateArray().Where(x => x.TryGetProperty("ai", out var a) && a.ValueKind == JsonValueKind.True))
                    known[x.GetProperty("line_id").GetInt64()] = (x.GetProperty("account").GetString(), x.GetProperty("partner_id") is { ValueKind: JsonValueKind.Number } p ? p.GetInt32() : null, x.GetProperty("reason").GetString() ?? "");
        }
        var partners = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from partners where company_id = @companyId and is_active", new { companyId })).ToList();
        var ask = blank.Where(r => !known.ContainsKey(r.LineId)).Take(40).ToList();
        string? note = null;
        if (ask.Count > 0)
        {
            var accounts = (await conn.QueryAsync<(string Code, string Name)>("""
                select a.code, a.name from accounts a where a.company_id = @companyId and a.is_active and a.code ~ '^(131|136|138|141|331|334|338|341|344|515|635|641|642|711|811)'
                  and not exists(select 1 from accounts x where x.company_id = a.company_id and x.parent_code = a.code) order by a.code limit 100
                """, new { companyId })).ToList();
            var words = ask.SelectMany(r => BankRecon.Norm($"{r.Description} {r.Counterparty}").Split(' ')).Where(w => w.Length >= 3).ToHashSet();
            var near = partners.Where(p => BankAgentRules.CoreName(p.Name).Split(' ').Any(w => w.Length >= 3 && words.Contains(w))).Take(40).ToList();
            try
            {
                var a = await ai.AskAsync(conn, companyId, userId, Prompt, new
                {
                    accounts = accounts.Select(x => new { code = x.Code, name = x.Name }), partners = near.Select(p => new { code = p.Code, name = p.Name }),
                    lines = ask.Select(r => new { id = r.LineId, date = r.Date.ToString("yyyy-MM-dd"), amount = r.Amount, description = r.Description, counterparty = r.Counterparty }),
                }, ct);
                if (a is { } ans && ans.Json.TryGetProperty("lines", out var got) && got.ValueKind == JsonValueKind.Array)
                    foreach (var x in got.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number))
                    {
                        if (ask.All(r => r.LineId != x.GetProperty("id").GetInt64())) continue;
                        string? S(string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
                        if (S("account") is not { } acc || accounts.All(z => z.Code != acc)) continue;
                        var partner = S("partner_code") is { } pc && near.FirstOrDefault(p => string.Equals(p.Code, pc, StringComparison.OrdinalIgnoreCase)) is { Id: > 0 } hit ? hit.Id : (int?)null;
                        known[x.GetProperty("id").GetInt64()] = (acc, partner, "AI gợi ý: " + AgentRules.Cut(ans.Masker.Unmask(S("reason") ?? "không nêu lý do"), 200));
                    }
            }
            catch (ErpException e) { note = e.Message; }
        }
        return (rows.Select(r => r.Account is null && !r.Manual && known.TryGetValue(r.LineId, out var k)
            ? r with { Account = k.Account, PartnerId = k.Partner, PartnerName = partners.FirstOrDefault(p => p.Id == k.Partner).Name, Reason = k.Reason, Ai = true } : r).ToList(), note);
    }
}
