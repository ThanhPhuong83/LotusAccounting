using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.IntraGroup;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Giao dịch nội bộ (167): xử lý hàng đợi chứng từ (trigger sổ cái) → lập / cập nhật / xoá phiếu kế toán nháp đối ứng ở đơn vị bên kia, theo dõi liên kết
/// nguồn – đích; đối chiếu số dư TK nội bộ hai bên.
/// </summary>
public sealed class IntraService(Db db, VoucherService vouchers, ILogger<IntraService> log)
{
    public sealed class Relation
    {
        public int Id { get; set; }
        public string Kind { get; set; } = "";
        public int CompanyAId { get; set; }
        public int CompanyBId { get; set; }
        public string CompanyACode { get; set; } = "";
        public string CompanyBCode { get; set; } = "";
        public string CompanyAName { get; set; } = "";
        public string CompanyBName { get; set; } = "";
        public int PartnerAId { get; set; }
        public int PartnerBId { get; set; }
        public string PartnerACode { get; set; } = "";
        public string PartnerBCode { get; set; } = "";
        public string? CapitalAccount { get; set; }
        public DateTime FromDate { get; set; }
        public bool AutoDraft { get; set; }
        public bool IsActive { get; set; }
        public string? Note { get; set; }
        public int? UpdatedBy { get; set; }

        public string SideOf(int companyId) => companyId == CompanyAId ? "a" : companyId == CompanyBId ? "b"
            : throw new ErpException("Đơn vị đang làm việc không thuộc quan hệ nội bộ này.", 404);
        public int Company(string side) => side == "a" ? CompanyAId : CompanyBId;
        public int Partner(string side) => side == "a" ? PartnerAId : PartnerBId;
        public string Code(string side) => side == "a" ? CompanyACode : CompanyBCode;
        public string Name(string side) => side == "a" ? CompanyAName : CompanyBName;
    }

    private const string RelationSql = """
        select r.id, r.kind, r.company_a_id, r.company_b_id, ca.code as company_a_code, cb.code as company_b_code, ca.name as company_a_name,
               cb.name as company_b_name, r.partner_a_id, r.partner_b_id, pa.code as partner_a_code, pb.code as partner_b_code, r.capital_account,
               r.from_date::timestamp as from_date, r.auto_draft, r.is_active, r.note, r.updated_by
        from intra_relations r join companies ca on ca.id = r.company_a_id join companies cb on cb.id = r.company_b_id
        join partners pa on pa.id = r.partner_a_id join partners pb on pb.id = r.partner_b_id
        """;

    internal static async Task<List<Relation>> RelationsAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int? companyId, bool activeOnly)
        => (await conn.QueryAsync<Relation>(RelationSql + "\n" + """
             where (@companyId::int is null or @companyId in (r.company_a_id, r.company_b_id)) and (not @activeOnly or r.is_active)
             order by r.id
             """, new { companyId, activeOnly }, tx)).ToList();

    internal static async Task<Relation> RelationAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int id)
        => await conn.QuerySingleOrDefaultAsync<Relation>(RelationSql + " where r.id = @id", new { id }, tx)
           ?? throw new ErpException("Không tìm thấy quan hệ nội bộ.", 404);

    internal static async Task<(List<MapRow> Accounts, List<MapRow> Contra)> MapsAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int relationId)
    {
        var acc = (await conn.QueryAsync<(string Side, string Prefix, string Target)>(
            "select from_side, source_prefix, target_account from intra_account_map where relation_id = @relationId order by from_side, source_prefix",
            new { relationId }, tx)).Select(r => new MapRow(r.Side, r.Prefix, r.Target)).ToList();
        var contra = (await conn.QueryAsync<(string Side, string Prefix, string Target, string Dir)>(
            "select from_side, source_prefix, target_account, source_dir from intra_contra_map where relation_id = @relationId order by from_side, source_prefix, source_dir",
            new { relationId }, tx)).Select(r => new MapRow(r.Side, r.Prefix, r.Target, r.Dir)).ToList();
        return (acc, contra);
    }

    // ---------------------------------------------------------------- hàng đợi

    /// <summary>Xử lý hàng đợi (mỗi chứng từ một giao dịch, khoá bỏ qua dòng đang xử lý ở tiến trình khác). Trả số chứng từ đã xử lý.</summary>
    public async Task<int> ProcessQueueAsync(int max = 2000, CancellationToken ct = default)
    {
        var n = 0;
        await using var conn = await db.OpenAsync();
        while (n < max && !ct.IsCancellationRequested)
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            var item = await conn.QueryFirstOrDefaultAsync<(long VoucherId, int CompanyId)?>(
                "select voucher_id, company_id from intra_queue order by queued_at, voucher_id limit 1 for update skip locked", transaction: tx);
            if (item is not { } q)
            {
                await tx.RollbackAsync(ct);
                break;
            }
            try
            {
                await SyncVoucherAsync(conn, tx, q.VoucherId, q.CompanyId, null);
                await conn.ExecuteAsync("delete from intra_queue where voucher_id = @id", new { id = q.VoucherId }, tx);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await tx.RollbackAsync(ct);
                log.LogError(ex, "Giao dịch nội bộ: lỗi xử lý chứng từ {Voucher}.", q.VoucherId);
                await conn.ExecuteAsync("delete from intra_queue where voucher_id = @id", new { id = q.VoucherId });
            }
            n++;
        }
        return n;
    }

    /// <summary>Đưa lại vào hàng đợi mọi chứng từ ghi sổ từ ngày áp dụng của quan hệ có đối tượng nội bộ (sau khi lập / sửa quan hệ, bảng ánh xạ).</summary>
    internal static Task<int> RequeueAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, Relation r)
        => conn.ExecuteAsync("""
            insert into intra_queue(voucher_id, company_id)
            select distinct l.voucher_id, l.company_id from ledger_entries l
            where ((l.company_id = @a and l.partner_id = @pa) or (l.company_id = @b and l.partner_id = @pb)) and l.posting_date >= @from::date
            union
            select k.source_voucher_id, k.source_company_id from intra_links k where k.relation_id = @id
            on conflict (voucher_id) do nothing
            """, new { a = r.CompanyAId, b = r.CompanyBId, pa = r.PartnerAId, pb = r.PartnerBId, from = r.FromDate, id = r.Id }, tx);

    /// <summary>Vướng mắc giao dịch nội bộ của một đơn vị (là bên lập hoặc bên nhận), chứng từ gốc ngày [from .. to]:
    /// Drafts = phiếu đối ứng còn nháp ở đơn vị này; Errors = chưa lập được / chưa lập (tắt tự lập); Changed = gốc đổi / huỷ sau khi bên kia đã ghi sổ,
    /// phiếu đối ứng bị xoá. Relations = số quan hệ đang hoạt động (0 → đơn vị không có giao dịch nội bộ).</summary>
    internal sealed record Issues(int Relations, int Drafts, int Errors, int Changed, DateTime? Oldest)
    {
        public int Total => Drafts + Errors + Changed;
    }

    internal static async Task<Issues> IssuesAsync(System.Data.IDbConnection conn, int companyId, DateTime? from, DateTime? to)
    {
        var relations = await conn.ExecuteScalarAsync<int>(
            "select count(*)::int from intra_relations where is_active and @c in (company_a_id, company_b_id)", new { c = companyId });
        if (relations == 0) return new(0, 0, 0, 0, null);
        var r = await conn.QuerySingleAsync<(int Drafts, int Errors, int Changed, DateTime? Oldest)>("""
            select count(*) filter (where k.state = 'ok' and t.status = 'draft' and k.target_company_id = @c)::int,
                   count(*) filter (where k.state in ('error', 'pending'))::int,
                   count(*) filter (where k.state in ('changed', 'source_deleted', 'target_deleted')
                                       or (k.state = 'ok' and k.target_voucher_id is null))::int,
                   min(k.source_date) filter (where k.state not in ('ok', 'ignored') or k.target_voucher_id is null
                                                  or (t.status = 'draft' and k.target_company_id = @c))::timestamp
            from intra_links k left join vouchers t on t.id = k.target_voucher_id
            where @c in (k.source_company_id, k.target_company_id) and k.state <> 'ignored'
              and (@from::date is null or k.source_date >= @from::date) and (@to::date is null or k.source_date <= @to::date)
            """, new { c = companyId, from, to });
        return new(relations, r.Drafts, r.Errors, r.Changed, r.Oldest);
    }

    private sealed class SourceVoucher
    {
        public long Id { get; set; }
        public int CompanyId { get; set; }
        public string VoucherType { get; set; } = "";
        public string VoucherNo { get; set; } = "";
        public DateTime PostingDate { get; set; }
        public string Currency { get; set; } = "VND";
        public decimal ExchangeRate { get; set; }
        public string Status { get; set; } = "";
        public string? Description { get; set; }
        public int? Actor { get; set; }
    }

    private sealed class LinkRow
    {
        public long Id { get; set; }
        public int RelationId { get; set; }
        public long SourceVoucherId { get; set; }
        public int SourceCompanyId { get; set; }
        public int TargetCompanyId { get; set; }
        public long? TargetVoucherId { get; set; }
        public string Mode { get; set; } = "auto";
        public string State { get; set; } = "";
        public string? Signature { get; set; }
        public string? TargetStatus { get; set; }
        public string? TargetNo { get; set; }
    }

    private const string LinkSql = """
        select k.id, k.relation_id, k.source_voucher_id, k.source_company_id, k.target_company_id, k.target_voucher_id, k.mode, k.state, k.signature,
               t.status as target_status, t.voucher_no as target_no
        from intra_links k left join vouchers t on t.id = k.target_voucher_id
        """;

    /// <summary>
    /// Đồng bộ một chứng từ: phiếu đối ứng (đích của liên kết) không lập ngược — nếu nguồn đã đổi mà phiếu đối ứng vừa bỏ ghi sổ thì đưa nguồn vào hàng đợi
    /// để cập nhật; phiếu bù trừ bỏ qua; còn lại xét từng quan hệ đang dùng của đơn vị. <paramref name="date"/>: ngày lập phiếu đối ứng (lập lại khi kỳ
    /// bên kia đã khoá).
    /// </summary>
    internal async Task SyncVoucherAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId, int companyId, DateTime? date, int? onlyRelation = null,
        bool force = false)
    {
        var asTarget = await conn.QueryFirstOrDefaultAsync<LinkRow>(LinkSql + " where k.target_voucher_id = @voucherId", new { voucherId }, tx);
        if (asTarget is not null)
        {
            if (asTarget is { State: "changed", Mode: "auto", TargetStatus: "draft" })
                await conn.ExecuteAsync("insert into intra_queue(voucher_id, company_id) values (@s, @c) on conflict do nothing",
                    new { s = asTarget.SourceVoucherId, c = asTarget.SourceCompanyId }, tx);
            return;
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from intra_offsets where voucher_id = @voucherId)", new { voucherId }, tx)) return;

        var v = await conn.QuerySingleOrDefaultAsync<SourceVoucher>("""
            select id, company_id, voucher_type, voucher_no, posting_date::timestamp as posting_date, trim(currency) as currency, exchange_rate, status, description,
                   coalesce(posted_by, updated_by, created_by) as actor
            from vouchers where id = @voucherId
            """, new { voucherId }, tx);
        var lines = v is { Status: "posted" }
            ? (await conn.QueryAsync<(int LineNo, string Debit, string Credit, decimal Amount, decimal AmountVnd, int? PartnerId, string? Description)>("""
                select l.line_no, l.debit_account, l.credit_account, l.amount, l.amount_vnd, coalesce(l.partner_id, v.partner_id), coalesce(l.description, v.description)
                from voucher_lines l join vouchers v on v.id = l.voucher_id where l.voucher_id = @voucherId and not l.fx_adjust order by l.line_no
                """, new { voucherId }, tx)).Select(x => new SrcLine(x.LineNo, x.Debit, x.Credit, x.Amount, x.AmountVnd, x.PartnerId, x.Description)).ToList()
            : [];

        var relations = (await RelationsAsync(conn, tx, companyId, false))
            .Where(r => onlyRelation is null || r.Id == onlyRelation).ToList();
        var links = (await conn.QueryAsync<LinkRow>(LinkSql + " where k.source_voucher_id = @voucherId", new { voucherId }, tx)).ToList();
        foreach (var r in relations)
        {
            var link = links.FirstOrDefault(l => l.RelationId == r.Id);
            if (!r.IsActive && link is null) continue;
            var side = r.SideOf(companyId);
            var (accMap, contraMap) = await MapsAsync(conn, tx, r.Id);
            var q = v is not null && r.IsActive && v.PostingDate >= r.FromDate ? Qualifying(lines, r.Partner(side), accMap, side) : [];
            if (q.Count == 0)
            {
                if (link is not null) await DropAsync(conn, tx, link, v is null ? "Chứng từ gốc đã bị xoá" : "Chứng từ gốc đã bỏ ghi sổ / không còn dòng nội bộ", ActorOf(v, r));
                continue;
            }
            await ApplyAsync(conn, tx, r, side, v!, q, accMap, contraMap, link, date, force);
        }
    }

    private static int ActorOf(SourceVoucher? v, Relation r) => v?.Actor ?? r.UpdatedBy ?? 0;

    private static async Task DropAsync(NpgsqlConnection conn, NpgsqlTransaction tx, LinkRow link, string why, int actor)
    {
        if (link.TargetVoucherId is null || link.State == "ignored")
        {
            await conn.ExecuteAsync("delete from intra_links where id = @id", new { id = link.Id }, tx);
            return;
        }
        if (link is { Mode: "auto", TargetStatus: "draft" })
        {
            await tx.SaveAsync("intra_drop");
            try
            {
                await VoucherService.DeleteInTxAsync(conn, tx, link.TargetCompanyId, actor, link.TargetVoucherId.Value);
                await conn.ExecuteAsync("delete from intra_links where id = @id", new { id = link.Id }, tx);
                return;
            }
            catch (ErpException e)
            {
                await tx.RollbackAsync("intra_drop");
                await SetStateAsync(conn, tx, link.Id, "source_deleted", $"{why}; không xoá được phiếu nháp đối ứng {link.TargetNo}: {e.Message}");
                return;
            }
        }
        await SetStateAsync(conn, tx, link.Id, "source_deleted",
            $"{why} nhưng {(link.Mode == "manual" ? "chứng từ ghép" : "phiếu đối ứng")} {link.TargetNo} đã ghi sổ — huỷ / điều chỉnh bên kia rồi bỏ liên kết.");
    }

    private static Task SetStateAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, long id, string state, string? message)
        => conn.ExecuteAsync("update intra_links set state = @state, message = @message, updated_at = now() where id = @id", new { id, state, message }, tx);

    private async Task ApplyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Relation r, string side, SourceVoucher v, List<SrcLine> q,
        List<MapRow> accMap, List<MapRow> contraMap, LinkRow? link, DateTime? date, bool force)
    {
        var sig = Signature(v.PostingDate, v.Currency, v.ExchangeRate, q);
        var amount = q.Sum(l => l.AmountVnd);
        var target = r.Company(IntraGroup.Other(side));
        if (link is null)
        {
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into intra_links(relation_id, source_company_id, source_voucher_id, source_type, source_no, source_date, target_company_id, state, amount)
                values (@rel, @src, @vid, @type, @no, @date::date, @target, 'pending', @amount) returning id
                """, new { rel = r.Id, src = v.CompanyId, vid = v.Id, type = v.VoucherType, no = v.VoucherNo, date = v.PostingDate, target, amount }, tx);
            link = new LinkRow { Id = id, RelationId = r.Id, SourceVoucherId = v.Id, SourceCompanyId = v.CompanyId, TargetCompanyId = target, State = "pending" };
        }
        else
            await conn.ExecuteAsync("""
                update intra_links set source_type = @type, source_no = @no, source_date = @date::date, amount = @amount, updated_at = now() where id = @id
                """, new { id = link.Id, type = v.VoucherType, no = v.VoucherNo, date = v.PostingDate, amount }, tx);

        if (link.State == "ignored")
        {
            await conn.ExecuteAsync("update intra_links set signature = @sig where id = @id", new { id = link.Id, sig }, tx);
            return;
        }
        if (link.Mode == "manual" || link.TargetVoucherId is not null && link.TargetStatus == "posted")
        {
            if (link.TargetVoucherId is null)
                await SetStateAsync(conn, tx, link.Id, "target_deleted", "Chứng từ đối ứng đã bị xoá.");
            else if (link.Signature == sig)
                await SetStateAsync(conn, tx, link.Id, "ok", null);
            else
                await SetStateAsync(conn, tx, link.Id, "changed",
                    $"Chứng từ gốc đã đổi sau khi {(link.Mode == "manual" ? "ghép với" : "ghi sổ phiếu đối ứng")} {link.TargetNo} — bỏ ghi sổ phiếu đối ứng để phần mềm cập "
                    + "nhật, hoặc điều chỉnh bên kia rồi bấm Xác nhận đã xử lý.");
            return;
        }
        if (link.TargetVoucherId is null && link.State is "ok" or "target_deleted" && link.Signature is not null && !force)
        {
            // Phiếu đối ứng đã bị người dùng xoá: không tự lập lại (bấm Lập lại hoặc Bỏ qua).
            if (link.State == "ok" || link.Signature != sig)
                await SetStateAsync(conn, tx, link.Id, "target_deleted", "Phiếu đối ứng đã bị xoá — bấm Lập lại hoặc Bỏ qua (ghi lý do).");
            await conn.ExecuteAsync("update intra_links set signature = @sig where id = @id", new { id = link.Id, sig }, tx);
            return;
        }
        if (link.TargetVoucherId is null && !r.AutoDraft && !force)
        {
            await conn.ExecuteAsync("update intra_links set state = 'pending', message = @m, signature = null where id = @id",
                new { id = link.Id, m = "Quan hệ không bật tự lập phiếu đối ứng — bấm Lập phiếu đối ứng." }, tx);
            return;
        }
        if (link.TargetVoucherId is not null && link.Signature == sig && !force)
        {
            await SetStateAsync(conn, tx, link.Id, "ok", null);
            return;
        }

        // Lập mới / cập nhật phiếu nháp đối ứng.
        var accounts = await VoucherService.LoadAccounts(conn, tx, target);
        var (tl, errors) = Build(q, side, accMap, contraMap, a => accounts.TryGetValue(a, out var i) && i.IsDetail && i.IsActive);
        if (errors.Count > 0)
        {
            await conn.ExecuteAsync("update intra_links set state = 'error', message = @m, signature = null where id = @id",
                new { id = link.Id, m = string.Join(" ", errors.Distinct()) }, tx);
            return;
        }
        var partner = r.Partner(IntraGroup.Other(side));
        var desc = $"Đối ứng {r.Code(side)} {v.VoucherNo}" + (string.IsNullOrWhiteSpace(v.Description) ? "" : ": " + v.Description);
        if (desc.Length > 500) desc = desc[..500];
        var postingDate = (date ?? v.PostingDate).Date;
        var input = new VoucherInput("PK", null, postingDate, postingDate, partner, null, null, null, desc, v.Currency, v.ExchangeRate, null, null, 0, false,
            tl.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount, l.Description, partner, null, AmountVnd: l.AmountVnd)).ToList());
        var actor = ActorOf(v, r);
        await tx.SaveAsync("intra_apply");
        try
        {
            long tid;
            if (link.TargetVoucherId is long existing)
            {
                await vouchers.UpdateInTxAsync(conn, tx, target, actor, existing, input);
                tid = existing;
            }
            else
                tid = await vouchers.SaveInTxAsync(conn, tx, target, actor, input);
            await conn.ExecuteAsync("""
                update intra_links set target_voucher_id = @tid, state = 'ok', signature = @sig, updated_at = now(),
                       message = case when @updated then 'Đã cập nhật phiếu nháp theo chứng từ gốc.' else null end where id = @id
                """, new { id = link.Id, tid, sig, updated = link.TargetVoucherId is not null }, tx);
            await Audit.WriteAsync(conn, tx, target, actor, link.TargetVoucherId is null ? "intra-create" : "intra-update", "voucher", tid,
                $"Phiếu đối ứng nội bộ của {r.Code(side)} {v.VoucherType} {v.VoucherNo}");
        }
        catch (ErpException e)
        {
            await tx.RollbackAsync("intra_apply");
            await conn.ExecuteAsync("update intra_links set state = 'error', message = @m, signature = null, updated_at = now() where id = @id",
                new { id = link.Id, m = "Chưa lập được phiếu đối ứng: " + e.Message }, tx);
        }
    }

    /// <summary>Chữ ký hiện tại phần nội bộ của chứng từ nguồn theo quan hệ (null = không còn dòng nội bộ / chưa ghi sổ).</summary>
    internal static async Task<string?> CurrentSignatureAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, Relation r, long voucherId, int companyId)
    {
        var v = await conn.QuerySingleOrDefaultAsync<SourceVoucher>("""
            select id, company_id, voucher_type, voucher_no, posting_date::timestamp as posting_date, trim(currency) as currency, exchange_rate, status, description
            from vouchers where id = @voucherId
            """, new { voucherId }, tx);
        if (v is not { Status: "posted" } || v.PostingDate < r.FromDate) return null;
        var lines = (await conn.QueryAsync<(int LineNo, string Debit, string Credit, decimal Amount, decimal AmountVnd, int? PartnerId, string? Description)>("""
            select l.line_no, l.debit_account, l.credit_account, l.amount, l.amount_vnd, coalesce(l.partner_id, v.partner_id), coalesce(l.description, v.description)
            from voucher_lines l join vouchers v on v.id = l.voucher_id where l.voucher_id = @voucherId and not l.fx_adjust order by l.line_no
            """, new { voucherId }, tx)).Select(x => new SrcLine(x.LineNo, x.Debit, x.Credit, x.Amount, x.AmountVnd, x.PartnerId, x.Description)).ToList();
        var side = r.SideOf(companyId);
        var (acc, _) = await MapsAsync(conn, tx, r.Id);
        var q = Qualifying(lines, r.Partner(side), acc, side);
        return q.Count == 0 ? null : Signature(v.PostingDate, v.Currency, v.ExchangeRate, q);
    }

    // ---------------------------------------------------------------- đối chiếu

    public sealed record SideBalance(string Account, string? Name, decimal Opening, decimal Debit, decimal Credit, decimal Balance);

    public sealed record Unresolved(long? LinkId, string Kind, int CompanyId, string CompanyCode, long VoucherId, string VoucherType, string VoucherNo,
        DateTime Date, decimal Amount, string State, string StateName, string? Message, long? TargetVoucherId, string? TargetNo, string? TargetStatus);

    public sealed record ReconData(Relation Relation, DateTime From, DateTime AsOf, List<SideBalance> A, List<SideBalance> B, decimal ABalance, decimal BBalance,
        decimal Diff, List<Unresolved> Items, List<MapRow> AccountMap);

    /// <summary>Số liệu đối chiếu tại <paramref name="asOf"/>. <paramref name="excludeRecon"/>: bỏ phiếu bù trừ đã lập theo biên bản đó (so với số liệu lúc lập biên bản).</summary>
    internal static async Task<ReconData> ReconAsync(System.Data.IDbConnection conn, Relation r, DateTime from, DateTime asOf, int? excludeRecon = null)
    {
        var (acc, _) = await MapsAsync(conn, null, r.Id);
        async Task<List<SideBalance>> Side(string side)
        {
            var prefixes = IntraAccounts(acc, side);
            var rows = await conn.QueryAsync<(string Account, decimal Opening, decimal Debit, decimal Credit, decimal Balance)>("""
                select x.account, sum(case when x.d < @from::date then x.dr - x.cr else 0 end),
                       sum(case when x.d >= @from::date then x.dr else 0 end), sum(case when x.d >= @from::date then x.cr else 0 end), sum(x.dr - x.cr)
                from (
                    select account, debit as dr, credit as cr, date '0001-01-01' as d from opening_balances where company_id = @company and partner_id = @partner
                    union all
                    select account, debit, credit, posting_date from ledger_entries le where company_id = @company and partner_id = @partner and posting_date <= @asOf::date
                      and not exists (select 1 from intra_offsets o where o.voucher_id = le.voucher_id and o.recon_id = @excludeRecon)
                ) x where x.account like any(@likes)
                group by x.account having sum(abs(x.dr) + abs(x.cr)) <> 0 order by 1
                """, new { company = r.Company(side), partner = r.Partner(side), from, asOf, likes = prefixes.Select(p => p + "%").ToArray(), excludeRecon });
            var names = (await conn.QueryAsync<(string Code, string Name)>("select code, name from accounts where company_id = @c", new { c = r.Company(side) }))
                .ToDictionary(x => x.Code, x => x.Name);
            return rows.Select(x => new SideBalance(x.Account, names.GetValueOrDefault(x.Account), x.Opening, x.Debit, x.Credit, x.Balance)).ToList();
        }
        var a = await Side("a");
        var b = await Side("b");
        var items = new List<Unresolved>();
        var links = await conn.QueryAsync("""
            select k.id, k.source_company_id, c.code as company_code, k.source_voucher_id, k.source_type, k.source_no, k.source_date::timestamp as source_date,
                   k.amount, k.state, k.message, k.target_voucher_id, t.voucher_no as target_no, t.status as target_status, k.mode
            from intra_links k join companies c on c.id = k.source_company_id left join vouchers t on t.id = k.target_voucher_id
            where k.relation_id = @id and k.source_date <= @asOf::date
              and (k.state <> 'ok' or k.target_voucher_id is null or t.status <> 'posted')
            order by k.source_date, k.id
            """, new { id = r.Id, asOf });
        foreach (var k in links)
        {
            string state = k.state == "ok" && k.target_voucher_id is null ? "target_deleted" : k.state;
            var kind = state == "ok" ? "draft" : state;
            items.Add(new Unresolved((long)k.id, kind, (int)k.source_company_id, (string)k.company_code, (long)k.source_voucher_id, (string)k.source_type,
                (string)k.source_no, (DateTime)k.source_date, (decimal)k.amount, state,
                state == "ok" ? "Phiếu đối ứng chưa ghi sổ" : States[state], (string?)k.message, (long?)k.target_voucher_id, (string?)k.target_no, (string?)k.target_status));
        }
        // Chứng từ có dòng nội bộ chưa có liên kết (chưa đồng bộ, hoặc đơn vị bên kia lập tay mà chưa ghép).
        foreach (var side in new[] { "a", "b" })
        {
            var prefixes = IntraAccounts(acc, side);
            var orphan = await conn.QueryAsync<(long Id, string Type, string No, DateTime Date, decimal Amount)>("""
                select v.id, v.voucher_type, v.voucher_no, v.posting_date::timestamp, sum(l.debit + l.credit) / 2
                from ledger_entries l join vouchers v on v.id = l.voucher_id
                where l.company_id = @company and l.partner_id = @partner and l.posting_date between @from::date and @asOf::date and l.account like any(@likes)
                  and not exists (select 1 from intra_links k where k.relation_id = @rel and (k.source_voucher_id = v.id or k.target_voucher_id = v.id))
                  and not exists (select 1 from intra_offsets o where o.voucher_id = v.id)
                group by v.id order by v.posting_date, v.voucher_no
                """, new { company = r.Company(side), partner = r.Partner(side), from = r.FromDate > from ? r.FromDate : from, asOf, rel = r.Id,
                       likes = prefixes.Select(p => p + "%").ToArray() });
            foreach (var o in orphan)
                items.Add(new Unresolved(null, "unlinked", r.Company(side), r.Code(side), o.Id, o.Type, o.No, o.Date, o.Amount, "unlinked",
                    "Chưa có đối ứng bên kia (chưa đồng bộ / lập tay chưa ghép)", null, null, null, null));
        }
        var aBal = a.Sum(x => x.Balance);
        var bBal = b.Sum(x => x.Balance);
        return new ReconData(r, from, asOf, a, b, aBal, bBal, aBal + bBal, items.OrderBy(i => i.Date).ThenBy(i => i.VoucherNo).ToList(), acc);
    }

    internal static string Snapshot(ReconData d) => JsonSerializer.Serialize(new
    {
        a = d.A.Select(x => new { account = x.Account, name = x.Name, opening = x.Opening, debit = x.Debit, credit = x.Credit, balance = x.Balance }),
        b = d.B.Select(x => new { account = x.Account, name = x.Name, opening = x.Opening, debit = x.Debit, credit = x.Credit, balance = x.Balance }),
        from = d.From.ToString("yyyy-MM-dd"),
        unresolved = d.Items.Count,
    });

    /// <summary>Số liệu biên bản còn khớp sổ hiện tại (so số dư từng TK hai bên).</summary>
    internal static bool SameBalances(ReconData d, string snapshot)
    {
        using var doc = JsonDocument.Parse(snapshot);
        static string Key(IEnumerable<(string, decimal)> rows) => string.Join("|", rows.OrderBy(x => x.Item1, StringComparer.Ordinal).Select(x => $"{x.Item1}:{x.Item2:0.##}"));
        IEnumerable<(string, decimal)> Of(string side) => doc.RootElement.TryGetProperty(side, out var arr)
            ? arr.EnumerateArray().Select(e => (e.GetProperty("account").GetString()!, e.GetProperty("balance").GetDecimal())) : [];
        return Key(Of("a")) == Key(d.A.Select(x => (x.Account, x.Balance))) && Key(Of("b")) == Key(d.B.Select(x => (x.Account, x.Balance)));
    }
}

/// <summary>Xử lý hàng đợi giao dịch nội bộ (mặc định 15 giây một lần; tắt bằng Intra:Enabled=false).</summary>
public sealed class IntraWorker(IntraService svc, IConfiguration cfg, ILogger<IntraWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["Intra:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var seconds = int.TryParse(cfg["Intra:IntervalSeconds"], out var s) && s > 0 ? s : 15;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await svc.ProcessQueueAsync(ct: stoppingToken);
                if (n > 0) log.LogInformation("Giao dịch nội bộ: đã xử lý {Count} chứng từ.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Giao dịch nội bộ: lỗi xử lý hàng đợi.");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
