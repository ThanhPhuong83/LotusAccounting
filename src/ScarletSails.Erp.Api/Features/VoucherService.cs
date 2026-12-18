using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record VoucherInput(
    string VoucherType,
    string? VoucherNo,
    DateTime VoucherDate,
    DateTime? PostingDate,
    int? PartnerId,
    string? PartnerName,
    string? PartnerAddress,
    string? ContactPerson,
    string? Description,
    string? Currency,
    decimal? ExchangeRate,
    int? BankAccountId,
    string? HeaderAccount,
    int? AttachmentsCount,
    bool Post,
    List<VoucherLineInput> Lines,
    DateTime? DueDate = null,
    int? ContractId = null,
    int? MaintenanceOrderId = null);

public sealed class VoucherService(Db db)
{
    /// <summary>Dữ liệu từ người dùng: bỏ các trường chỉ dùng nội bộ (VND cố định, dòng chênh lệch tỷ giá tự sinh).</summary>
    private static VoucherInput FromUser(VoucherInput input)
        => input with { Lines = (input.Lines ?? []).Where(l => !l.FxAdjust).Select(l => l with { AmountVnd = null, FxContra = null }).ToList() };

    public async Task<long> CreateAsync(int companyId, int userId, VoucherInput input)
    {
        input = FromUser(input);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var id = await SaveAsync(conn, tx, companyId, userId, null, input);
        await tx.CommitAsync();
        return id;
    }

    /// <summary>Lập chứng từ trong giao dịch có sẵn (nghiệp vụ cuối kỳ dùng, kể cả loại hệ thống).</summary>
    internal Task<long> SaveInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, VoucherInput input)
        => SaveAsync(conn, tx, companyId, userId, null, input);

    /// <summary>Sửa chứng từ trong giao dịch có sẵn (dữ liệu do phần mềm dựng — giữ VND từng dòng; phiếu đối ứng nội bộ 167).</summary>
    internal Task<long> UpdateInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long id, VoucherInput input)
        => SaveAsync(conn, tx, companyId, userId, id, input);

    public async Task UpdateAsync(int companyId, int userId, long id, VoucherInput input)
    {
        input = FromUser(input);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await EnsureNotAssemblyCost(conn, tx, id);
        await SaveAsync(conn, tx, companyId, userId, id, input);
        await tx.CommitAsync();
    }

    public async Task DeleteAsync(int companyId, int userId, long id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await DeleteInTxAsync(conn, tx, companyId, userId, id);
        await tx.CommitAsync();
    }

    /// <summary>Xoá chứng từ trong giao dịch có sẵn (cùng kiểm tra như xoá tay: không phải chứng từ hàng hoá / hệ thống / phiếu tự sinh, kỳ chưa khoá).</summary>
    internal static async Task DeleteInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long id)
    {
        var v = await LoadHeaderForUpdate(conn, tx, companyId, id);
        RejectTrade(v.VoucherType);
        await EnsureNotAssemblyCost(conn, tx, id);
        await EnsurePeriodOpen(conn, tx, companyId, v.PostingDate);
        await conn.ExecuteAsync("delete from vouchers where id = @id", new { id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "voucher", id, $"{v.VoucherType} {v.VoucherNo}");
    }

    /// <summary>Ghi sổ (post=true) hoặc bỏ ghi sổ (post=false).</summary>
    public async Task SetPostedAsync(int companyId, int userId, long id, bool post)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        // Phiếu chi phí của lệnh lắp ráp / gia công: ghi sổ cả bộ phiếu của lần thực hiện.
        if (post && await LinkedPosting.PostAsync(conn, tx, companyId, userId, id))
        {
            await tx.CommitAsync();
            return;
        }
        var v = await LoadHeaderForUpdate(conn, tx, companyId, id);
        RejectTrade(v.VoucherType);
        await EnsureNotAssemblyCost(conn, tx, id);
        await EnsurePeriodOpen(conn, tx, companyId, v.PostingDate);

        await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @id", new { id }, tx);
        if (post)
        {
            await WriteLedger(conn, tx, id);
            await conn.ExecuteAsync(
                "update vouchers set status = 'posted', posted_by = @userId, posted_at = now() where id = @id",
                new { id, userId }, tx);
        }
        else
        {
            await conn.ExecuteAsync(
                "update vouchers set status = 'draft', posted_by = null, posted_at = null where id = @id", new { id }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, post ? "post" : "unpost", "voucher", id, $"{v.VoucherType} {v.VoucherNo}");
        await tx.CommitAsync();
    }

    /// <summary>Số kế tiếp để hiện sẵn trên form (không giữ chỗ; số thật được cấp khi lưu).</summary>
    public async Task<string> PeekNextNumberAsync(int companyId, string type, DateTime date)
    {
        var def = VoucherTypes.Get(type);
        await using var conn = await db.OpenAsync();
        var last = await conn.ExecuteScalarAsync<int?>("""
            select last_no from voucher_sequences
            where company_id = @companyId and voucher_type = @type and period = @period
            """, new { companyId, type = def.Code, period = date.ToString("yyMM") }) ?? 0;
        return VoucherRules.FormatNumber(def.Code, date, last + 1);
    }

    // ------------------------------------------------------------------

    private async Task<long> SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long? id, VoucherInput input)
    {
        var def = VoucherTypes.Get(input.VoucherType);
        var voucherDate = input.VoucherDate.Date;
        var postingDate = (input.PostingDate ?? input.VoucherDate).Date;
        var currency = string.IsNullOrWhiteSpace(input.Currency) ? "VND" : input.Currency.Trim().ToUpperInvariant();
        var rate = currency == "VND" ? 1m : input.ExchangeRate ?? 0m;

        var company = await conn.QuerySingleAsync<(DateTime StartDate, string BaseCurrency)>(
            "select start_date::timestamp, base_currency from companies where id = @companyId", new { companyId }, tx);
        if (postingDate < company.StartDate)
            throw new ErpException($"Ngày hạch toán trước ngày bắt đầu sử dụng ({company.StartDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}). Số liệu trước ngày này nhập ở Số dư đầu kỳ.");
        var currencyKind = await conn.ExecuteScalarAsync<string?>("select kind from currencies where code = @currency", new { currency }, tx)
                           ?? throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        // Hạn thanh toán / hạn hoàn ứng (tuổi nợ, nhắc hoàn ứng tạm ứng): trống = theo số ngày được nợ của đối tượng / số ngày hoàn ứng của đơn vị.
        var dueDate = input.DueDate?.Date;
        if (dueDate is DateTime due && due < voucherDate) throw new ErpException("Hạn thanh toán / hoàn ứng không được trước ngày chứng từ.");

        if (id is long existingId)
        {
            var old = await LoadHeaderForUpdate(conn, tx, companyId, existingId);
            if (old.VoucherType != def.Code) throw new ErpException("Không được đổi loại chứng từ.");
            // Bút toán huỷ ngoại tệ giữ đúng số VND từng dòng của chứng từ gốc; sửa trên màn tính lại theo tỷ giá → không còn huỷ trọn.
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where id = @existingId and reversal_of is not null and currency <> 'VND')", new { existingId }, tx))
                throw new ErpException("Bút toán huỷ ngoại tệ không sửa được (sẽ lệch số VND với chứng từ gốc) — xoá bút toán huỷ rồi lập lại.");
            await EnsurePeriodOpen(conn, tx, companyId, old.PostingDate);
        }
        await EnsurePeriodOpen(conn, tx, companyId, postingDate);

        // TK tiền đầu phiếu: phiếu ngân hàng lấy theo TK ngân hàng đã chọn.
        var headerAccount = input.HeaderAccount;
        if (def.UsesBank)
        {
            if (input.BankAccountId is null) throw new ErpException("Chưa chọn tài khoản ngân hàng.");
            var bank = await conn.QuerySingleOrDefaultAsync<(string Gl, string Code, string Currency, string Kind)?>("""
                select b.gl_account, b.code, trim(b.currency), c.kind from bank_accounts b join currencies c on c.code = b.currency
                where b.id = @bid and b.company_id = @companyId and b.is_active
                """, new { bid = input.BankAccountId, companyId }, tx)
                ?? throw new ErpException("Tài khoản ngân hàng không hợp lệ.");
            // Tài khoản gửi vàng: chứng từ phải ghi đúng loại vàng của tài khoản (khối lượng).
            if (bank.Kind == "gold" && currency != bank.Currency)
                throw new ErpException($"Tài khoản ngân hàng {bank.Code} gửi vàng {bank.Currency} — chứng từ phải ghi loại tiền {bank.Currency}.");
            // Tài khoản ngoại tệ: ghi bằng loại tiền khác thì số dư nguyên tệ của tài khoản sai (đối chiếu sao kê, đánh giá tỷ giá). Chứng từ hệ thống ghi VND nên không xét.
            if (bank.Kind != "gold" && bank.Currency != "VND" && currency != bank.Currency && !def.System)
                throw new ErpException($"Tài khoản ngân hàng {bank.Code} là tài khoản {bank.Currency} — chứng từ phải ghi loại tiền {bank.Currency}.");
            headerAccount = string.IsNullOrWhiteSpace(headerAccount) ? bank.Gl : headerAccount;
        }

        var accounts = await LoadAccounts(conn, tx, companyId);
        var lines = VoucherRules.NormalizeLines(def, headerAccount, input.PartnerId, currency, rate, input.Lines, accounts);
        // Vàng tiền tệ (1113 / 1123) ghi bằng loại vàng; chứng từ hệ thống (đánh giá tỷ giá…) ghi VNĐ nên không xét.
        if (!def.System && GoldRules.VoucherProblem(lines.Select(l => (l.DebitAccount, l.CreditAccount)), currency, currencyKind == "gold") is { } goldProblem)
            throw new ErpException(goldProblem);
        await EnsureRefsBelongToCompany(conn, tx, companyId, input.PartnerId, lines);
        await EnsureLineInvoicesUnique(conn, tx, companyId, id, lines);
        // Khế ước ngoại tệ: giải ngân / trả gốc (dòng TK 341) ghi bằng đúng loại tiền khế ước để theo dõi dư nợ nguyên tệ. Chứng từ hệ thống (đánh giá
        // lại tỷ giá cuối kỳ từng khế ước) ghi VNĐ, nguyên tệ = 0 nên không xét.
        static bool Principal(string a) => a.StartsWith("341") || a.StartsWith("128") || a.StartsWith("228");
        var loanLines = def.System ? [] : lines.Where(l => l.LoanId is not null && (Principal(l.DebitAccount) || Principal(l.CreditAccount)))
            .Select(l => l.LoanId!.Value).Distinct().ToArray();
        if (loanLines.Length > 0 && await conn.QueryFirstOrDefaultAsync<(string Code, string Currency)?>("""
                select code, trim(currency) from loan_contracts where id = any(@loanLines) and trim(currency) <> 'VND' and trim(currency) <> @currency limit 1
                """, new { loanLines, currency }, tx) is { } badLoan)
            throw new ErpException($"Khế ước {badLoan.Code} bằng {badLoan.Currency} — dòng gốc vay / cho vay phải lập chứng từ loại tiền {badLoan.Currency}.");
        // Tỷ giá ghi sổ (tuỳ chọn đơn vị): chi tiền / thu hồi phải thu / trả nợ phải trả theo tỷ giá ghi sổ, chênh lệch ghi ngay 515 / 635.
        // Bỏ qua chứng từ hệ thống và chứng từ đã chỉ định VND từng dòng (bút toán huỷ).
        if (currency != "VND" && !def.System && !input.Lines.Any(l => l.AmountVnd is not null)
            && (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode == "book")
            lines = await ApplyBookRatesAsync(conn, tx, companyId, id, currency, postingDate, lines);

        var partner = input.PartnerId is int pid
            ? await conn.QuerySingleOrDefaultAsync<PartnerRef>(
                "select name as \"Name\", address as \"Address\" from partners where id = @pid and company_id = @companyId",
                new { pid, companyId }, tx)
            : null;
        // Hợp đồng (109): phiếu thu / chi, báo có / báo nợ của đối tượng hợp đồng — tiền ứng trước / thanh toán theo hợp đồng.
        if (input.ContractId is not null)
        {
            if (!Contracts.PaymentTypes.Contains(def.Code)) throw new ErpException($"{def.Name} không gắn hợp đồng.");
            var previousContract = id is long pc ? await conn.ExecuteScalarAsync<int?>("select contract_id from vouchers where id = @pc", new { pc }, tx) : null;
            await ContractEndpoints.EnsureLinkAsync(conn, tx, companyId, input.ContractId, null, input.PartnerId, previousContract, anyKind: true);
        }

        // Sửa chứng từ mà để trống số → giữ số cũ (không cấp số mới).
        var voucherNo = input.VoucherNo?.Trim();
        if (string.IsNullOrEmpty(voucherNo) && id is long keep)
            voucherNo = await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @keep", new { keep }, tx);
        if (string.IsNullOrEmpty(voucherNo))
            voucherNo = await AllocateNumber(conn, tx, companyId, def.Code, voucherDate);

        var header = new
        {
            companyId, voucherType = def.Code, voucherNo, voucherDate, postingDate,
            partnerId = input.PartnerId,
            partnerName = Clean(input.PartnerName) ?? partner?.Name,
            partnerAddress = Clean(input.PartnerAddress) ?? partner?.Address,
            contactPerson = Clean(input.ContactPerson),
            description = Clean(input.Description),
            currency, exchangeRate = rate,
            bankAccountId = def.UsesBank ? input.BankAccountId : null,
            headerAccount = def.Side == HeaderSide.None ? null : (def.Side == HeaderSide.Debit ? lines[0].DebitAccount : lines[0].CreditAccount),
            totalAmount = lines.Sum(l => l.Amount),
            totalAmountVnd = lines.Where(l => !l.FxAdjust).Sum(l => l.AmountVnd),
            attachmentsCount = Math.Max(0, input.AttachmentsCount ?? 0),
            dueDate,
            contractId = input.ContractId,
            userId,
        };

        long voucherId;
        if (id is long updateId)
        {
            voucherId = updateId;
            await conn.ExecuteAsync("""
                update vouchers set voucher_no = @voucherNo, voucher_date = @voucherDate::date, posting_date = @postingDate::date,
                    partner_id = @partnerId, partner_name = @partnerName, partner_address = @partnerAddress,
                    contact_person = @contactPerson, description = @description, currency = @currency,
                    exchange_rate = @exchangeRate, bank_account_id = @bankAccountId, header_account = @headerAccount,
                    total_amount = @totalAmount, total_amount_vnd = @totalAmountVnd, attachments_count = @attachmentsCount,
                    due_date = @dueDate::date, contract_id = @contractId, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { header.voucherNo, header.voucherDate, header.postingDate, header.partnerId, header.partnerName,
                    header.partnerAddress, header.contactPerson, header.description, header.currency, header.exchangeRate,
                    header.bankAccountId, header.headerAccount, header.totalAmount, header.totalAmountVnd,
                    header.attachmentsCount, header.dueDate, header.contractId, userId, id = updateId }, tx);
            await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @id", new { id = updateId }, tx);
            await conn.ExecuteAsync("delete from voucher_lines where voucher_id = @id", new { id = updateId }, tx);
        }
        else
        {
            voucherId = await conn.ExecuteScalarAsync<long>("""
                insert into vouchers(company_id, voucher_type, voucher_no, voucher_date, posting_date, partner_id, partner_name,
                    partner_address, contact_person, description, currency, exchange_rate, bank_account_id, header_account,
                    total_amount, total_amount_vnd, attachments_count, due_date, contract_id, status, created_by)
                values (@companyId, @voucherType, @voucherNo, @voucherDate::date, @postingDate::date, @partnerId, @partnerName,
                    @partnerAddress, @contactPerson, @description, @currency, @exchangeRate, @bankAccountId, @headerAccount,
                    @totalAmount, @totalAmountVnd, @attachmentsCount, @dueDate::date, @contractId, 'draft', @userId)
                returning id
                """, header, tx);
        }

        foreach (var l in lines)
        {
            await conn.ExecuteAsync("""
                insert into voucher_lines(voucher_id, line_no, debit_account, credit_account, amount, amount_vnd, description, partner_id, job_id,
                                          vat_rate, vat_base, credit_job_split, credit_job_id, loan_id, fx_adjust, fx_contra, fx_base_vnd,
                                          invoice_series, invoice_no, invoice_date, invoice_partner_name, invoice_tax_code, expense_item_id, stat_code_id)
                values (@voucherId, @LineNo, @DebitAccount, @CreditAccount, @Amount, @AmountVnd, @Description, @PartnerId, @JobId,
                        @VatRate, @VatBaseVnd, @CreditJobSplit, @CreditJobId, @LoanId, @FxAdjust, @FxContra, @FxBaseVnd,
                        @InvSeries, @InvNo, @InvDate::date, @InvName, @InvTaxCode, @ExpenseItemId, @StatCodeId)
                """, new { voucherId, l.LineNo, l.DebitAccount, l.CreditAccount, l.Amount, l.AmountVnd, l.Description, l.PartnerId, l.JobId, l.ExpenseItemId, l.StatCodeId,
                    l.VatRate, l.VatBaseVnd, l.CreditJobSplit, l.CreditJobId, l.LoanId, l.FxAdjust, l.FxContra, l.FxBaseVnd,
                    InvSeries = l.Invoice?.Series, InvNo = l.Invoice?.No, InvDate = l.Invoice?.Date, InvName = l.Invoice?.PartnerName,
                    InvTaxCode = l.Invoice?.TaxCode }, tx);
        }
        // Chứng từ nộp thuế đã ghi loại thuế, kỳ (243).
        if (id is not null) await TaxAllocations.EnsureFitsAsync(conn, tx, voucherId);
        // Bảo trì thiết bị (160): phiếu chi / báo nợ / phiếu kế toán chi phí thuê ngoài, chi phí khác theo lệnh bảo trì.
        await MaintenanceStore.LinkAsync(conn, tx, companyId, voucherId, def.Code, input.MaintenanceOrderId);

        if (input.Post)
        {
            await WriteLedger(conn, tx, voucherId);
            await conn.ExecuteAsync("""
                update vouchers set status = 'posted', posted_by = @userId, posted_at = coalesce(posted_at, now()) where id = @voucherId
                """, new { voucherId, userId }, tx);
        }
        else
        {
            await conn.ExecuteAsync(
                "update vouchers set status = 'draft', posted_by = null, posted_at = null where id = @voucherId", new { voucherId }, tx);
        }

        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "voucher", voucherId,
            $"{def.Code} {voucherNo} {header.totalAmountVnd:0}");
        return voucherId;
    }

    /// <summary>Sinh 2 dòng sổ cái (bên Nợ, bên Có) cho mỗi dòng hạch toán.</summary>
    internal static Task WriteLedger(IDbConnection conn, IDbTransaction tx, long voucherId)
        => conn.ExecuteAsync("""
            insert into ledger_entries(company_id, voucher_id, line_id, voucher_type, voucher_no, voucher_date, posting_date,
                account, contra_account, debit, credit, debit_fc, credit_fc, currency, partner_id, job_id, description, loan_id, expense_item_id, stat_code_id)
            select v.company_id, v.id, l.id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date,
                   s.account, s.contra, s.debit, s.credit, s.debit_fc, s.credit_fc,
                   -- Dòng không có nguyên tệ trong chứng từ ngoại tệ (chi phí mua VND, giá vốn) là số VND thuần:
                   -- ghi VND để bước đánh giá tỷ giá không coi là chênh lệch đã thực hiện. Dòng chênh lệch tỷ giá ghi sổ (fx_adjust) thì giữ loại tiền
                   -- (là một phần giá trị VND của số dư ngoại tệ).
                   case when v.currency <> 'VND' and l.amount = 0 and not l.fx_adjust then 'VND' else v.currency end,
                   coalesce(l.partner_id, v.partner_id),
                   -- Bên Có có thể ghi vụ việc riêng (phân bổ chi phí chung vào giá thành từng vụ việc).
                   case when s.is_credit and l.credit_job_split then l.credit_job_id else l.job_id end,
                   coalesce(l.description, v.description),
                   -- Khế ước chỉ ghi ở bên TK vay / lãi vay; khế ước cho vay (121): TK cho vay 128x / 228x, lãi 515, lãi dự thu 1388.
                   case when s.account like '341%' or s.account like '635%' or s.account like '335%'
                          or s.account like '128%' or s.account like '228%' or s.account like '515%' or s.account like '1388%' then l.loan_id end,
                   l.expense_item_id, l.stat_code_id
            from vouchers v
            join voucher_lines l on l.voucher_id = v.id
            cross join lateral (values
                (l.debit_account,  l.credit_account, l.amount_vnd, 0::numeric,
                 case when v.currency = 'VND' then 0 else l.amount end, 0::numeric, false),
                (l.credit_account, l.debit_account,  0::numeric, l.amount_vnd,
                 0::numeric, case when v.currency = 'VND' then 0 else l.amount end, true)
            ) as s(account, contra, debit, credit, debit_fc, credit_fc, is_credit)
            where v.id = @voucherId
            """, new { voucherId }, tx);

    internal static async Task<string> AllocateNumber(IDbConnection conn, IDbTransaction tx, int companyId, string type, DateTime date)
    {
        // Bỏ qua số đã bị người dùng gõ tay trùng trước đó.
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, @type, @period, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1
                returning last_no
                """, new { companyId, type, period = date.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber(type, date, seq);
            var taken = await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from vouchers where company_id = @companyId and voucher_type = @type and voucher_no = @no)",
                new { companyId, type, no }, tx);
            if (!taken) return no;
        }
        throw new ErpException("Không cấp được số chứng từ, hãy nhập số tay.");
    }

    internal static async Task<Dictionary<string, AccountInfo>> LoadAccounts(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var rows = await conn.QueryAsync<AccountInfo>("""
            select a.code as "Code", a.name as "Name",
                   not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) as "IsDetail",
                   a.track_partner as "TrackPartner", a.is_active as "IsActive"
            from accounts a where a.company_id = @companyId
            """, new { companyId }, tx);
        return rows.ToDictionary(a => a.Code);
    }

    /// <summary>
    /// Hoá đơn riêng của dòng thuế (có số + MST) không kê hai lần: dòng thuế cùng phía (đầu vào / đầu ra) ở chứng từ khác (trừ chứng từ đã huỷ
    /// bằng bút toán huỷ), hoặc — đầu vào — hoá đơn mua hàng của nhà cung cấp cùng MST. Cùng một hoá đơn nhiều thuế suất trong chứng từ này: được.
    /// </summary>
    private static async Task EnsureLineInvoicesUnique(IDbConnection conn, IDbTransaction tx, int companyId, long? id, List<NormalizedLine> lines)
    {
        foreach (var l in lines.Where(l => l.Invoice is { No: not null, TaxCode: not null }).DistinctBy(l => (l.Invoice!.Series, l.Invoice.No, l.Invoice.TaxCode)))
        {
            var inv = l.Invoice!;
            var input = l.DebitAccount.StartsWith("133", StringComparison.Ordinal);
            var dup = await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_no from voucher_lines x join vouchers v on v.id = x.voucher_id
                where v.company_id = @companyId and v.id <> coalesce(@id, 0) and x.invoice_tax_code = @TaxCode
                  and ltrim(x.invoice_no, '0') = ltrim(@No, '0') and upper(trim(coalesce(x.invoice_series, ''))) = upper(trim(coalesce(@Series, '')))
                  and (x.debit_account like '133%') = @input
                  and v.reversal_of is null and not exists(select 1 from vouchers r where r.reversal_of = v.id)
                union all
                select v.voucher_no from vouchers v join partners p on p.id = v.partner_id
                where @input and v.company_id = @companyId and v.voucher_type = 'MH' and p.tax_code = @TaxCode
                  and ltrim(coalesce(v.invoice_no, ''), '0') = ltrim(@No, '0') and upper(trim(coalesce(v.invoice_series, ''))) = upper(trim(coalesce(@Series, '')))
                limit 1
                """, new { companyId, id, inv.TaxCode, inv.No, inv.Series, input }, tx);
            if (dup is not null)
                throw new ErpException($"Hoá đơn {(inv.Series is null ? "" : inv.Series + "-")}{inv.No} của MST {inv.TaxCode} (dòng {l.LineNo}) đã kê ở chứng từ {dup}.");
        }
    }

    internal static async Task EnsureRefsBelongToCompany(IDbConnection conn, IDbTransaction tx, int companyId, int? headerPartner, List<NormalizedLine> lines)
    {
        var partnerIds = lines.Select(l => l.PartnerId).Append(headerPartner).OfType<int>().Distinct().ToArray();
        if (partnerIds.Length > 0)
        {
            var count = await conn.ExecuteScalarAsync<int>(
                "select count(*) from partners where company_id = @companyId and id = any(@partnerIds)", new { companyId, partnerIds }, tx);
            if (count != partnerIds.Length) throw new ErpException("Có đối tượng không thuộc đơn vị đang làm việc.");
        }
        var loanIds = lines.Select(l => l.LoanId).OfType<int>().Distinct().ToArray();
        if (loanIds.Length > 0)
        {
            var count = await conn.ExecuteScalarAsync<int>(
                "select count(*) from loan_contracts where company_id = @companyId and id = any(@loanIds)", new { companyId, loanIds }, tx);
            if (count != loanIds.Length) throw new ErpException("Có khế ước không thuộc đơn vị đang làm việc.");
            // Khế ước đúng chiều với TK của dòng (121): vay — 341 / 635 / 335; cho vay — 128x / 228x / 515 / 1388.
            var dir = (await conn.QueryAsync<(int Id, string Code, string Dir)>("select id, code, direction from loan_contracts where id = any(@loanIds)", new { loanIds }, tx))
                .ToDictionary(x => x.Id);
            static bool BorrowAcc(string? a) => a is not null && (a.StartsWith("341") || a.StartsWith("635") || a.StartsWith("335"));
            static bool LendAcc(string? a) => a is not null && (a.StartsWith("128") || a.StartsWith("228") || a.StartsWith("515") || a.StartsWith("1388"));
            foreach (var l in lines.Where(l => l.LoanId is not null))
            {
                var d = dir[l.LoanId!.Value];
                var ok = d.Dir == "lend" ? LendAcc(l.DebitAccount) || LendAcc(l.CreditAccount) : BorrowAcc(l.DebitAccount) || BorrowAcc(l.CreditAccount);
                if (!ok)
                    throw new ErpException(d.Dir == "lend"
                        ? $"Khế ước cho vay {d.Code} chỉ ghi ở dòng TK 128x / 228x (gốc cho vay), 515 (lãi), 1388 (lãi dự thu)."
                        : $"Khế ước vay {d.Code} chỉ ghi ở dòng TK 341 (vay), 635 (lãi vay), 335 (lãi phải trả).");
            }
        }
        var itemIds = lines.Select(l => l.ExpenseItemId).OfType<int>().Distinct().ToArray();
        if (itemIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from expense_items where company_id = @companyId and id = any(@itemIds)", new { companyId, itemIds }, tx) != itemIds.Length)
            throw new ErpException("Có khoản mục phí không thuộc đơn vị đang làm việc.");
        var statIds = lines.Select(l => l.StatCodeId).OfType<int>().Distinct().ToArray();
        if (statIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from stat_codes where company_id = @companyId and id = any(@statIds)", new { companyId, statIds }, tx) != statIds.Length)
            throw new ErpException("Có mã thống kê không thuộc đơn vị đang làm việc.");
        var jobIds = lines.Select(l => l.JobId).OfType<int>().Distinct().ToArray();
        if (jobIds.Length > 0)
        {
            var count = await conn.ExecuteScalarAsync<int>(
                "select count(*) from jobs where company_id = @companyId and id = any(@jobIds)", new { companyId, jobIds }, tx);
            if (count != jobIds.Length) throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        }
    }

    internal static async Task EnsurePeriodOpen(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime date)
    {
        var locked = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from fiscal_periods
                          where company_id = @companyId and year = @y and month = @m and is_locked)
            """, new { companyId, y = date.Year, m = date.Month }, tx);
        if (locked) throw new ErpException($"Kỳ {date.ToString("MM/yyyy", CultureInfo.InvariantCulture)} đã khoá sổ, không thể thêm/sửa/xoá chứng từ.");
    }

    /// <summary>Chứng từ hàng hoá có dòng hàng + kho: chỉ thao tác qua /trade-vouchers.</summary>
    private static void RejectTrade(string type)
    {
        if (TradeTypes.IsTrade(type))
            throw new ErpException("Đây là chứng từ mua, bán, kho — hãy mở ở phân hệ Bán hàng / Mua hàng / Kho để sửa, xoá, ghi sổ.");
        if (type == "LG")
            throw new ErpException("Đây là chứng từ hạch toán lương do phần mềm lập — hãy nhận lại bảng lương hoặc huỷ ở màn Hạch toán lương.");
        if (type == "NS")
            throw new ErpException("Đây là chứng từ chi phí nhân sự do HRM gửi — hãy gửi lại từ HRM hoặc huỷ ở màn Chi phí nhân sự từ HRM.");
        if (type is "TS" or "GG" or "DL")
            throw new ErpException("Đây là chứng từ ghi tăng / ghi giảm / đánh giá lại tài sản — hãy huỷ ở danh mục Tài sản cố định / Công cụ dụng cụ.");
        if (VoucherTypes.All.FirstOrDefault(t => t.Code == type)?.System == true)
            throw new ErpException("Đây là chứng từ cuối kỳ do phần mềm tự lập — hãy chạy lại hoặc huỷ ở màn Thực hiện cuối kỳ.");
    }

    /// <summary>
    /// Tỷ giá ghi sổ: dòng có bên Nợ phải trả / bên Có tiền ngoại tệ hoặc phải thu lấy VND theo tỷ giá ghi sổ (số dư VND / nguyên tệ cùng loại tiền đến ngày
    /// hạch toán, không tính chính chứng từ đang sửa; tiền: cả TK, công nợ: theo đối tượng); chênh lệch thành dòng tự sinh 515 / 635 (FxBookRules.Split).
    /// Dòng vào: AmountVnd = VND theo tỷ giá chứng từ (giữ lại ở FxBaseVnd); Amount = nguyên tệ (0 = dòng VND thuần, bỏ qua). Dùng cả cho bút toán chứng từ
    /// mua, bán (TradeService) và tính lại (FxBookEndpoints).
    /// </summary>
    internal static async Task<List<NormalizedLine>> ApplyBookRatesAsync(IDbConnection conn, IDbTransaction tx, int companyId, long? voucherId, string currency,
        DateTime date, List<NormalizedLine> lines)
    {
        var cache = new Dictionary<(string, int?), decimal?>();
        async Task<decimal?> RateOf(string account, int? partnerId)
        {
            var money = FxBookRules.IsFcMoney(account);
            var key = (account, money ? null : partnerId);
            if (cache.TryGetValue(key, out var hit)) return hit;
            var b = await conn.QuerySingleAsync<(decimal Vnd, decimal Fc)>("""
                select coalesce(sum(d), 0), coalesce(sum(f), 0) from (
                    select debit - credit as d, debit_fc - credit_fc as f from opening_balances
                    where company_id = @companyId and account = @account and trim(currency) = @currency and (@money or partner_id is not distinct from @partnerId)
                    union all
                    select debit - credit, debit_fc - credit_fc from ledger_entries
                    where company_id = @companyId and account = @account and trim(currency) = @currency and posting_date <= @date::date
                      and voucher_id <> coalesce(@voucherId, 0) and (@money or partner_id is not distinct from @partnerId)
                      -- Bút toán huỷ của chính chứng từ này (huỷ cùng ngày) không tính vào số dư của nó.
                      and voucher_id is distinct from (select r.id from vouchers r where r.reversal_of = @voucherId)
                ) x
                """, new { companyId, account, currency, date, voucherId, money, partnerId }, tx);
            var rate = FxBookRules.CreditNature(account) ? FxBookRules.Rate(-b.Vnd, -b.Fc) : FxBookRules.Rate(b.Vnd, b.Fc);
            cache[key] = rate;
            return rate;
        }
        static decimal R(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

        var result = new List<NormalizedLine>(lines.Count);
        var extra = new List<NormalizedLine>();
        foreach (var l in lines)
        {
            if (l.FxAdjust || l.Amount == 0) { result.Add(l); continue; }
            decimal? debitBook = FxBookRules.BookOnDebit(l.DebitAccount) && await RateOf(l.DebitAccount, l.PartnerId) is decimal dr ? R(l.Amount * dr) : null;
            decimal? creditBook = FxBookRules.BookOnCredit(l.CreditAccount) && await RateOf(l.CreditAccount, l.PartnerId) is decimal cr ? R(l.Amount * cr) : null;
            var (main, adj) = FxBookRules.Split(l.DebitAccount, l.CreditAccount, l.AmountVnd, debitBook, creditBook);
            result.Add(l with { AmountVnd = main, FxBaseVnd = l.AmountVnd });
            if (adj is not null)
                extra.Add(new NormalizedLine(0, adj.Debit, adj.Credit, 0, adj.Vnd, "Chênh lệch tỷ giá ghi sổ", l.PartnerId, l.JobId,
                    LoanId: VoucherRules.IsLoanAccount(l.CreditAccount) ? l.LoanId : null, FxAdjust: true, FxContra: l.DebitAccount));
        }
        return result.Concat(extra).Select((l, i) => l with { LineNo = i + 1 }).ToList();
    }

    /// <summary>Phiếu chi phí thêm do lệnh lắp ráp / tháo dỡ lập: giá trị đã cộng vào hàng nhập kho — sửa / xoá / bỏ ghi sổ qua lệnh (huỷ thực hiện).</summary>
    private static async Task EnsureNotAssemblyCost(IDbConnection conn, IDbTransaction tx, long id)
    {
        if (await conn.ExecuteScalarAsync<string?>("select order_no from assembly_orders where cost_voucher_id = @id limit 1", new { id }, tx) is { } no)
            throw new ErpException($"Phiếu này do lệnh lắp ráp / tháo dỡ {no} lập — hãy huỷ thực hiện ở màn Lắp ráp, tháo dỡ.");
        if (await conn.QuerySingleOrDefaultAsync<(int Y, int M)>("select year, month from period_jobs where voucher3_id = @id", new { id }, tx) is { Y: > 0 } c)
            throw new ErpException($"Phiếu này ghi phần vật tư vượt mức của lần tính giá thành tháng {c.M:00}/{c.Y}. Muốn đổi thì huỷ và tính lại ở màn Tính giá thành.");
        if (await conn.ExecuteScalarAsync<DateTime?>("select period_start::timestamp from resource_tax_returns where voucher_id = @id limit 1", new { id }, tx) is DateTime rp)
            throw new ErpException($"Phiếu này lập từ tờ khai thuế tài nguyên tháng {rp:MM'/'yyyy} — sửa / xoá ở màn Thuế tài nguyên.");
        if (await conn.ExecuteScalarAsync<DateTime?>("select period_start::timestamp from excise_deductions where voucher_id = @id limit 1", new { id }, tx) is DateTime ep)
            throw new ErpException($"Phiếu này là bút toán khấu trừ thuế TTĐB nguyên liệu tháng {ep:MM'/'yyyy} — lập lại / xoá ở màn Thuế tiêu thụ đặc biệt.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bad_debt_writeoffs where voucher_id = @id)", new { id }, tx))
            throw new ErpException("Phiếu này xoá nợ phải thu khó đòi — huỷ ở màn Xoá nợ phải thu khó đòi.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bad_debt_recoveries where voucher_id = @id)", new { id }, tx))
            throw new ErpException("Phiếu này thu hồi khoản nợ đã xoá — huỷ ở màn Xoá nợ phải thu khó đòi.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from inventory_provisions where voucher_id = @id)", new { id }, tx))
            throw new ErpException("Phiếu này trích lập / hoàn nhập dự phòng giảm giá hàng tồn kho — huỷ ở màn Dự phòng giảm giá hàng tồn kho.");
        await MaintenanceStore.EnsureVoucherFreeAsync(conn, tx, id);
        await SubcontractEndpoints.EnsureVoucherFreeAsync(conn, tx, id);
        await PlantTransferEndpoints.EnsureVoucherFreeAsync(conn, tx, id);
        await TollStore.EnsureVoucherFreeAsync(conn, tx, id);
    }

    private sealed record PartnerRef(string Name, string? Address);

    private sealed record HeaderRow(long Id, string VoucherType, string VoucherNo, DateTime PostingDate, string Status);

    private static async Task<HeaderRow> LoadHeaderForUpdate(IDbConnection conn, IDbTransaction tx, int companyId, long id)
    {
        await RecalcLock.FailFastWhileRecalcAsync(conn, tx, companyId);
        return await conn.QuerySingleOrDefaultAsync<HeaderRow>("""
                   select id as "Id", voucher_type as "VoucherType", voucher_no as "VoucherNo",
                          posting_date::timestamp as "PostingDate", status as "Status" from vouchers
                   where id = @id and company_id = @companyId for update
                   """, new { id, companyId }, tx)
               ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
