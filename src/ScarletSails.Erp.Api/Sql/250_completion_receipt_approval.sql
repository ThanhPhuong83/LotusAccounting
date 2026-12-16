-- 250: phiếu nhập thành phẩm lập khi báo hoàn thành theo quy trình duyệt phiếu nhập kho của đơn vị (nếu có): lưu nháp, gửi duyệt, duyệt xong mới ghi sổ.
create or replace function vouchers_approval_check() returns trigger
language plpgsql as $$declare
    v record;
    rid int;
begin
    if coalesce(current_setting('erp.cost_recalc', true), '') = 'on' or coalesce(current_setting('erp.fx_recalc', true), '') = 'on' then
        return null;
    end if;
    -- Kiểm trạng thái cuối cùng của dòng lúc commit (giữa giao dịch có thể ghi sổ rồi trả về nháp).
    select id, company_id, voucher_type, voucher_no, status, total_amount_vnd into v from vouchers where id = new.id;
    if not found or v.status <> 'posted' then
        return null;
    end if;
    rid := approval_rule_for(v.company_id, 'voucher', v.voucher_type, v.total_amount_vnd);
    if rid is null then
        return null;
    end if;
    if exists (select 1 from approval_requests a where a.voucher_id = v.id and a.status = 'approved' and a.amount >= v.total_amount_vnd) then
        return null;
    end if;
    -- Tính giá thành thay giá tạm tính trên phiếu nhập thành phẩm đã ghi sổ từ trước (250): số lượng không đổi, giá do phần mềm tính — không duyệt lại.
    if coalesce(current_setting('erp.receipt_reprice', true), '') = 'on' and exists (select 1 from production_completions c where c.receipt_voucher_id = v.id) then
        return null;
    end if;
    -- Phiếu thu / chi lập từ đề nghị thu / chi đã duyệt: không duyệt lại.
    if exists (select 1 from cash_requests c where c.voucher_id = v.id and c.amount >= v.total_amount_vnd) then
        return null;
    end if;
    raise exception using errcode = 'ER001',
        message = format('Chứng từ %s cần được duyệt theo quy trình "%s" trước khi ghi sổ — lưu nháp rồi bấm Gửi duyệt.',
                         v.voucher_no, (select name from approval_rules where id = rid)),
        hint = 'approval_rule:' || rid || ':voucher:' || v.id;
end$$;
