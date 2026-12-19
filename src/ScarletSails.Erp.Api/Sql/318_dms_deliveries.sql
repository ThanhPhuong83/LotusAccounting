-- =====================================================================
-- 318: xác nhận giao hàng tại điểm bán (DMS). Văn phòng giao phiếu giao hàng (XK, 141) hoặc hoá đơn bán của điểm bán cho người giao (quyền dms.deliver);
--   người giao ghi trên điện thoại số thực nhận, lý do lệch (danh mục), người nhận, ảnh.
--   Phiếu giao chưa lập hoá đơn: hoá đơn chỉ lập theo số đã nhận; phần thiếu nhập lại kho bằng phiếu nhập gắn dòng phiếu giao (Nợ 15x / Có 157).
--   Đã có hoá đơn: phần lệch thành đề nghị trả hàng (dms_returns) để văn phòng lập phiếu hàng bán bị trả lại.
-- =====================================================================
alter table dms_settings add column delivery_photo boolean not null default false;

-- Danh mục lý do dùng chung: no_order = không đặt hàng khi ghé (như trước), delivery = giao thiếu / khách không nhận.
alter table dms_reasons add column kind varchar(10) not null default 'no_order' check (kind in ('no_order', 'delivery'));

create table dms_deliveries (
    id                serial primary key,
    company_id        int          not null references companies(id) on delete cascade,
    voucher_id        bigint       not null unique references vouchers(id) on delete cascade,
    user_id           int          not null references users(id),
    plan_date         date         not null,
    note              varchar(300),
    status            varchar(10)  not null default 'assigned' check (status in ('assigned', 'confirmed')),
    assigned_by       int references users(id),
    assigned_at       timestamptz  not null default now(),
    client_id         uuid unique,
    confirmed_by      int references users(id),
    confirmed_at      timestamptz,
    receiver          varchar(100),
    confirm_note      varchar(500),
    -- phiếu nhập lại kho phần khách không nhận (chỉ phiếu giao chưa lập hoá đơn)
    return_voucher_id bigint references vouchers(id) on delete set null,
    check ((status = 'confirmed') = (confirmed_at is not null))
);
create index ix_dms_deliveries on dms_deliveries (company_id, status, plan_date);
create index ix_dms_deliveries_user on dms_deliveries (user_id, status);
create index ix_dms_deliveries_return on dms_deliveries (return_voucher_id) where return_voucher_id is not null;

create table dms_delivery_lines (
    delivery_id   int           not null references dms_deliveries(id) on delete cascade,
    line_no       int           not null,
    trade_line_id bigint        not null references trade_lines(id) on delete cascade,
    item_id       int           not null references items(id),
    shipped       numeric(18,3) not null check (shipped > 0),
    received      numeric(18,3) not null check (received >= 0),
    reason_id     int references dms_reasons(id),
    note          varchar(300),
    primary key (delivery_id, line_no),
    check (received <= shipped),
    check (received = shipped or reason_id is not null)
);
create index ix_dms_delivery_lines on dms_delivery_lines (trade_line_id);

-- Ảnh giao hàng (biên nhận có chữ ký, hàng hỏng): chứng cứ giao nhận, không xoá theo thời hạn lưu của lần ghé.
alter table attachments add column dms_delivery_id int references dms_deliveries(id) on delete cascade;
alter table attachments drop constraint attachments_one_owner;
alter table attachments add constraint attachments_one_owner
    check (num_nonnulls(voucher_id, order_id, asset_id, loan_id, partner_id, cash_request_id, job_id, qc_inspection_id, close_task_id, bom_id, ncr_id,
                        dms_visit_id, dms_request_id, dms_outlet_id, dms_delivery_id) = 1);
create index ix_attachments_dms_delivery on attachments (dms_delivery_id) where dms_delivery_id is not null;

-- Đề nghị trả hàng: từ lần ghé, hoặc từ lần giao có hoá đơn mà khách nhận thiếu.
alter table dms_returns alter column visit_id drop not null;
alter table dms_returns add column delivery_id int unique references dms_deliveries(id) on delete cascade;
alter table dms_returns add constraint dms_returns_one_source check (num_nonnulls(visit_id, delivery_id) = 1);

-- Phiếu nhập lại hàng giao không nhận (NK, is_delivery, dòng nguồn = dòng phiếu giao) gắn dòng đơn bán: trừ vào số đã giao của đơn.
create or replace function trade_order_qty(voucher_type text, quantity numeric) returns numeric
    language sql immutable as $$ select case when voucher_type in ('TM', 'NK') then -quantity else quantity end $$;

-- Số của dòng phiếu giao được lập hoá đơn: đã xác nhận giao thì theo số thực nhận; chưa thì số giao trừ phần đã nhập lại kho.
create function dms_delivery_accepted(p_line bigint, p_qty numeric) returns numeric language sql stable as $$
    select least(
        coalesce((select l.received from dms_delivery_lines l join dms_deliveries d on d.id = l.delivery_id where l.trade_line_id = p_line and d.status = 'confirmed'), p_qty),
        p_qty - coalesce((select sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id
                          where t.source_line_id = p_line and v.voucher_type = 'NK' and v.is_delivery), 0))
$$;
