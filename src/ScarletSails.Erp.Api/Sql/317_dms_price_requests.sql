-- 317: đề nghị giá tại điểm bán (DMS): nhân viên nhập giá đề nghị + lý do trên dòng đơn; lệch quá ngưỡng của đơn vị thì đơn để nháp chờ người phụ trách khu vực / người
--   thiết lập duyệt: duyệt → đơn mở theo giá đó, từ chối → đơn huỷ, nhân viên được báo. Giá đề nghị = đơn giá cuối trước thuế (dòng không cộng chiết khấu, khuyến mại).
alter table dms_settings add column price_request boolean not null default true;
alter table dms_settings add column price_tolerance numeric(5,2) not null default 0 check (price_tolerance between 0 and 100);

create table dms_price_requests (
    id            serial primary key,
    company_id    int          not null references companies(id) on delete cascade,
    order_id      int          not null unique references orders(id) on delete cascade,
    visit_id      bigint       references dms_visits(id) on delete cascade,
    user_id       int          not null references users(id),
    partner_id    int          not null references partners(id),
    -- auto = trong ngưỡng, không phải duyệt (ghi lại để xem); cancelled = đơn bị huỷ trước khi duyệt
    status        varchar(10)  not null default 'pending' check (status in ('pending', 'auto', 'approved', 'rejected', 'cancelled')),
    decided_by    int references users(id),
    decided_at    timestamptz,
    decision_note varchar(500),
    created_at    timestamptz  not null default now()
);
create index ix_dms_price_requests on dms_price_requests (company_id, status, created_at);

create table dms_price_request_lines (
    request_id    int           not null references dms_price_requests(id) on delete cascade,
    line_no       int           not null,
    item_id       int           not null references items(id),
    quantity      numeric(18,3) not null,
    uom           varchar(20),
    -- giá quy định sau chiết khấu / khuyến mại, trước thuế, theo đơn vị của dòng; 0 = mặt hàng chưa có giá
    list_price    numeric(18,2) not null,
    price         numeric(18,2) not null check (price > 0),
    reason        varchar(300)  not null,
    primary key (request_id, line_no)
);

create function dms_price_pending(p_order int) returns boolean language sql stable as $$
    select exists (select 1 from dms_price_requests where order_id = p_order and status = 'pending')
$$;

-- Đơn có giá chờ duyệt: không mở / hoàn thành bằng tay, không lập phiếu giao, hoá đơn; huỷ đơn thì đề nghị huỷ theo (áp cho mọi đường ghi).
create function orders_price_request_check() returns trigger language plpgsql as $$
begin
    if new.status in ('open', 'done') and dms_price_pending(new.id) then
        raise exception using errcode = 'ER001',
            message = format('Đơn %s có giá đề nghị chờ duyệt — duyệt hoặc từ chối ở màn Ghé thăm, đơn hiện trường, thẻ Giá đề nghị.', new.order_no);
    end if;
    if new.status = 'cancelled' then
        update dms_price_requests set status = 'cancelled', decided_at = now() where order_id = new.id and status = 'pending';
    end if;
    return new;
end
$$;
create trigger trg_orders_price_request before update of status on orders
    for each row when (new.status is distinct from old.status) execute function orders_price_request_check();

create function vouchers_price_request_check() returns trigger language plpgsql as $$
begin
    if dms_price_pending(new.order_id) then
        raise exception using errcode = 'ER001',
            message = format('Đơn %s có giá đề nghị chờ duyệt, chưa lập chứng từ giao hàng / hoá đơn được.', (select order_no from orders where id = new.order_id));
    end if;
    return null;
end
$$;
create trigger trg_vouchers_price_request_ins after insert on vouchers
    for each row when (new.order_id is not null) execute function vouchers_price_request_check();
create trigger trg_vouchers_price_request_upd after update of order_id on vouchers
    for each row when (new.order_id is not null and new.order_id is distinct from old.order_id) execute function vouchers_price_request_check();
