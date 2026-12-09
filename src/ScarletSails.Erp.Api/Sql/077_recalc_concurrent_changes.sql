-- 077: Lưu chứng từ trong lúc đang tính lại (giá xuất kho 069, tỷ giá ghi sổ 072) không làm mất dấu "cần tính lại".
-- Trước đây: phiên tính (giao dịch dài) đọc dấu ở cuối rồi xoá phần nằm trong khoảng vừa tính — chứng từ lưu lùi ngày trong lúc đó
-- (đánh dấu bỏ qua vì dấu cũ đã sớm hơn, hoặc chưa commit) bị xoá dấu theo dù phiên tính chưa thấy dữ liệu của nó.
-- Nay:
--  * Phiên tính giữ khoá advisory loại riêng (77001 giá xuất kho, 77002 tỷ giá ghi sổ; khoá thứ hai = id đơn vị) suốt giao dịch.
--  * Đánh dấu (trigger) lấy khoá chia sẻ cùng loại: được → không có phiên tính, đánh dấu như cũ (và phiên tính mới phải chờ giao dịch lưu này
--    commit — thấy đủ dữ liệu). Không được → đang có phiên tính: ghi một dòng *_pending; ràng buộc hoãn (deferred) áp dòng đó vào trạng thái
--    lúc giao dịch lưu commit: dirty_from = min, conc_seq + 1, conc_from = min. Không giữ khoá dòng trạng thái suốt giao dịch lưu → không deadlock
--    với phiên tính.
--  * Cuối phiên tính: conc_seq khác lúc bắt đầu → có thay đổi đồng thời → giữ dấu từ conc_from (min với phần còn lại sau khoảng tính).
--    Giao dịch lưu commit SAU phiên tính → dòng chờ áp lên trạng thái mới → dấu đúng.
alter table cost_recalc_state add column conc_seq bigint not null default 0, add column conc_from date;
alter table fx_book_state add column conc_seq bigint not null default 0, add column conc_from date;

create table cost_recalc_pending (
    id         bigint generated always as identity primary key,
    company_id int not null,
    d          date not null
);
create table fx_book_pending (
    id         bigint generated always as identity primary key,
    company_id int not null,
    d          date not null
);

create function trg_cost_pending_apply() returns trigger language plpgsql as $$
begin
    if exists (select 1 from companies where id = new.company_id) then
        insert into cost_recalc_state(company_id, dirty_from, conc_seq, conc_from) values (new.company_id, new.d, 1, new.d)
        on conflict (company_id) do update
        set dirty_from = least(coalesce(cost_recalc_state.dirty_from, excluded.dirty_from), excluded.dirty_from),
            conc_seq = cost_recalc_state.conc_seq + 1,
            conc_from = least(coalesce(cost_recalc_state.conc_from, excluded.conc_from), excluded.conc_from);
    end if;
    delete from cost_recalc_pending where id = new.id;
    return null;
end $$;

create function trg_fx_pending_apply() returns trigger language plpgsql as $$
begin
    if exists (select 1 from companies where id = new.company_id) then
        insert into fx_book_state(company_id, dirty_from, conc_seq, conc_from) values (new.company_id, new.d, 1, new.d)
        on conflict (company_id) do update
        set dirty_from = least(coalesce(fx_book_state.dirty_from, excluded.dirty_from), excluded.dirty_from),
            conc_seq = fx_book_state.conc_seq + 1,
            conc_from = least(coalesce(fx_book_state.conc_from, excluded.conc_from), excluded.conc_from);
    end if;
    delete from fx_book_pending where id = new.id;
    return null;
end $$;

create constraint trigger cost_recalc_pending_apply after insert on cost_recalc_pending
    deferrable initially deferred for each row execute function trg_cost_pending_apply();
create constraint trigger fx_book_pending_apply after insert on fx_book_pending
    deferrable initially deferred for each row execute function trg_fx_pending_apply();

create or replace function mark_cost_dirty(p_company int, p_date date) returns void language plpgsql as $$
declare running boolean;
begin
    if p_company is null or p_date is null or coalesce(current_setting('erp.cost_recalc', true), '') = 'on' then
        return;
    end if;
    -- Khoá chia sẻ không lấy được = đang có phiên "Tính giá xuất kho" của đơn vị (giữ khoá riêng).
    running := not pg_try_advisory_xact_lock_shared(77001, p_company);
    -- Đọc trước, không khoá: đã đánh dấu từ ngày sớm hơn thì thôi (lưu chứng từ liên tục không phải chờ khoá dòng).
    if not running and exists (select 1 from cost_recalc_state where company_id = p_company and dirty_from <= p_date) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    if running then
        insert into cost_recalc_pending(company_id, d) values (p_company, p_date);
        return;
    end if;
    insert into cost_recalc_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where cost_recalc_state.dirty_from is null or cost_recalc_state.dirty_from > excluded.dirty_from;
end $$;

create or replace function mark_fx_book_dirty(p_company int, p_date date, p_vouchers bigint[]) returns void language plpgsql as $$
declare running boolean;
begin
    if p_company is null or p_date is null or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return;
    end if;
    -- Khoá chia sẻ không lấy được = đang có phiên "Tính lại tỷ giá ghi sổ" của đơn vị.
    running := not pg_try_advisory_xact_lock_shared(77002, p_company);
    -- Đọc trước, không khoá: đã đánh dấu từ ngày sớm hơn thì thôi.
    if not running and exists (select 1 from fx_book_state where company_id = p_company and dirty_from <= p_date) then
        return;
    end if;
    if not exists (select 1 from company_settings where company_id = p_company and fx_rate_mode = 'book') then
        return;
    end if;
    -- Chỉ khi đã có chứng từ ngoại tệ khác (không kể chứng từ tự lập cuối kỳ) từ ngày đó trở đi.
    -- Danh sách loại tự lập = VoucherTypes.All có System = true (Domain/Vouchers.cs).
    if not exists (select 1 from vouchers v
                   where v.company_id = p_company and v.currency <> 'VND' and v.posting_date >= p_date
                     and v.id <> all(coalesce(p_vouchers, '{}'::bigint[]))
                     and v.voucher_type not in ('KH', 'PB', 'GT', 'TG', 'KT', 'LV', 'KC', 'LG', 'NS', 'LN', 'TS', 'GG', 'DL')) then
        return;
    end if;
    -- Đang xoá cả đơn vị (xoá dây chuyền): không ghi lại.
    if not exists (select 1 from companies where id = p_company) then
        return;
    end if;
    if running then
        insert into fx_book_pending(company_id, d) values (p_company, p_date);
        return;
    end if;
    insert into fx_book_state(company_id, dirty_from) values (p_company, p_date)
    on conflict (company_id) do update set dirty_from = excluded.dirty_from
    where fx_book_state.dirty_from is null or fx_book_state.dirty_from > excluded.dirty_from;
end $$;
