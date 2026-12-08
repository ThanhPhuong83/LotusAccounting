-- =====================================================================
-- 017_einvoice_replace_adjust: hoá đơn điện tử thay thế / điều chỉnh, gửi email người mua.
--  * kind: original | replace (thay thế, cùng chứng từ HD) | adjust (điều chỉnh, từ HD bổ sung hoặc TL hàng trả lại / giảm giá).
--  * related_id: hoá đơn bị thay thế / bị điều chỉnh. Hoá đơn thay thế phát hành → hoá đơn cũ trạng thái 'replaced'.
--  * Mỗi chứng từ một hoá đơn còn hiệu lực (trừ bản thay thế đang lập); mỗi hoá đơn tối đa một bản thay thế chưa huỷ.
-- =====================================================================

alter table einvoices add column kind varchar(10) not null default 'original' check (kind in ('original', 'replace', 'adjust'));
alter table einvoices add column related_id bigint references einvoices(id);
alter table einvoices add column emailed_at timestamptz;

alter table einvoices drop constraint einvoices_status_check;
alter table einvoices add constraint einvoices_status_check
    check (status in ('draft', 'sent', 'issued', 'accepted', 'error', 'cancelled', 'replaced'));

drop index ux_einvoices_live;
create unique index ux_einvoices_live on einvoices(voucher_id) where status not in ('cancelled', 'replaced') and kind <> 'replace';
create unique index ux_einvoices_replace on einvoices(related_id) where kind = 'replace' and status <> 'cancelled';
create index ix_einvoices_related on einvoices(related_id);
