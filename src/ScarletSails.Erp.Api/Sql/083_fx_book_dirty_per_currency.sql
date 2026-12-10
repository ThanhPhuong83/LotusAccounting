-- 083: Tỷ giá ghi sổ — dấu "cần tính lại từ ngày" lưu RIÊNG từng loại tiền (fx_book_dirty).
-- Tỷ giá ghi sổ lấy số dư theo tài khoản + loại tiền: các loại tiền độc lập (082). Trước đây chỉ một ngày cho cả đơn vị → sửa lùi chứng từ USD tháng 01
-- thì chứng từ EUR từ tháng 01 cũng phải tính lại. Nay: tính lại được riêng một loại tiền, mỗi loại tiền từ ngày của nó.
--  * fx_book_dirty(company, currency): dirty_from + conc_seq / conc_from (thay đổi đồng thời trong lúc tính — như 077, theo loại tiền).
--  * fx_book_state.dirty_from giữ = ngày sớm nhất các loại tiền (kiểm tra trước khoá sổ, việc cần làm đọc như cũ); recalc_at / recalc_by như cũ.
--  * fx_book_pending thêm currency (dòng chờ khi đang có phiên tính).
create table fx_book_dirty (
    company_id int  not null references companies(id) on delete cascade,
    currency   text not null,
    dirty_from date,
    conc_seq   bigint not null default 0,
    conc_from  date,
    primary key (company_id, currency)
);

-- Dấu cũ (một ngày cho cả đơn vị) → mọi loại tiền có chứng từ từ ngày đó trở đi (an toàn: tính thừa, không sót).
insert into fx_book_dirty(company_id, currency, dirty_from)
select s.company_id, trim(v.currency), s.dirty_from
from fx_book_state s join vouchers v on v.company_id = s.company_id and v.currency <> 'VND' and v.posting_date >= s.dirty_from
where s.dirty_from is not null
group by s.company_id, trim(v.currency), s.dirty_from;

alter table fx_book_pending add column currency text;

create or replace function trg_fx_pending_apply() returns trigger language plpgsql as $$
begin
    if exists (select 1 from companies where id = new.company_id) then
        if new.currency is not null then
            insert into fx_book_dirty(company_id, currency, dirty_from, conc_seq, conc_from) values (new.company_id, new.currency, new.d, 1, new.d)
            on conflict (company_id, currency) do update
            set dirty_from = least(coalesce(fx_book_dirty.dirty_from, excluded.dirty_from), excluded.dirty_from),
                conc_seq = fx_book_dirty.conc_seq + 1,
                conc_from = least(coalesce(fx_book_dirty.conc_from, excluded.conc_from), excluded.conc_from);
        end if;
        insert into fx_book_state(company_id, dirty_from, conc_seq, conc_from) values (new.company_id, new.d, 1, new.d)
        on conflict (company_id) do update
        set dirty_from = least(coalesce(fx_book_state.dirty_from, excluded.dirty_from), excluded.dirty_from),
            conc_seq = fx_book_state.conc_seq + 1,
            conc_from = least(coalesce(fx_book_state.conc_from, excluded.conc_from), excluded.conc_from);
    end if;
    delete from fx_book_pending where id = new.id;
    return null;
end $$;

create or replace function mark_fx_book_dirty(p_company int, p_date date, p_vouchers bigint[], p_currency text) returns void language plpgsql as $$
declare running boolean; cur text := trim(p_currency);
begin
    if p_company is null or p_date is null or cur is null or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return;
    end if;
    -- Khoá chia sẻ không lấy được = đang có phiên "Tính lại tỷ giá ghi sổ" của đơn vị.
    running := not pg_try_advisory_xact_lock_shared(77002, p_company);
    -- Đọc trước, không khoá: loại tiền này đã đánh dấu từ ngày sớm hơn thì thôi.
    if not running and exists (select 1 from fx_book_dirty where company_id = p_company and currency = cur and dirty_from <= p_date) then
        return;
    end if;
    if not exists (select 1 from company_settings where company_id = p_company and fx_rate_mode = 'book') then
        return;
    end if;
    -- Chỉ khi đã có chứng từ khác cùng loại tiền (không kể chứng từ tự lập cuối kỳ) từ ngày đó trở đi.
    -- Danh sách loại tự lập = VoucherTypes.All có System = true (Domain/Vouchers.cs).
    if not exists (select 1 from vouchers v
                   where v.company_id = p_company and v.currency <> 'VND' and v.posting_date >= p_date
                     and trim(v.currency) = cur
                     and v.id <> all(coalesce(p_vouchers, '{}'::bigint[]))
                     and v.voucher_type not in ('KH', 'PB', 'GT', 'TG', 'KT', 'LV', 'KC', 'LG', 'NS', 'LN', 'TS', 'GG', 'DL')) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    if running then
        insert into fx_book_pending(company_id, d, currency) values (p_company, p_date, cur);
        return;
    end if;
    insert into fx_book_dirty(company_id, currency, dirty_from) values (p_company, cur, p_date)
    on conflict (company_id, currency) do update set dirty_from = excluded.dirty_from
    where fx_book_dirty.dirty_from is null or fx_book_dirty.dirty_from > excluded.dirty_from;
    insert into fx_book_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where fx_book_state.dirty_from is null or fx_book_state.dirty_from > excluded.dirty_from;
end $$;
