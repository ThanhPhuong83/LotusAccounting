-- 116: phê duyệt tự động.
--   - Hạn mức từng cấp: approval_steps.max_amount — khoản ≤ hạn mức duyệt xong ở cấp đó (không cần các cấp sau); lúc gửi duyệt tính số cấp cần (levels).
--   - approval_rules.auto_submit: lưu chứng từ có ghi sổ mà cần duyệt → lưu nháp và gửi duyệt luôn (đề nghị thu / chi: gửi duyệt khi lưu).
--   - approval_rules.skip_submitter: cấp mà người gửi là người duyệt (trực tiếp, không qua uỷ quyền) tự qua.
--   - approval_rules.auto_recurring: chứng từ lập từ chứng từ định kỳ (đúng số tiền mẫu) tự duyệt; sửa tăng tiền phải duyệt lại.
--   - approval_actions.action 'auto' (tự duyệt — ghi lý do); trigger chặn ghi sổ trả mã quy trình trong HINT.
alter table approval_steps add column if not exists max_amount numeric(18,2) check (max_amount is null or max_amount >= 0);
alter table approval_request_steps add column if not exists max_amount numeric(18,2);
alter table approval_rules add column if not exists auto_submit boolean not null default false;
alter table approval_rules add column if not exists skip_submitter boolean not null default false;
alter table approval_rules add column if not exists auto_recurring boolean not null default false;
alter table approval_actions drop constraint if exists approval_actions_action_check;
alter table approval_actions add constraint approval_actions_action_check check (action in ('submit', 'approve', 'reject', 'recall', 'auto'));

create or replace function vouchers_approval_check() returns trigger
language plpgsql as $$
declare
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
    -- Phiếu thu / chi lập từ đề nghị thu / chi đã duyệt: không duyệt lại.
    if exists (select 1 from cash_requests c where c.voucher_id = v.id and c.amount >= v.total_amount_vnd) then
        return null;
    end if;
    raise exception using errcode = 'ER001',
        message = format('Chứng từ %s cần được duyệt theo quy trình "%s" trước khi ghi sổ — lưu nháp rồi bấm Gửi duyệt.',
                         v.voucher_no, (select name from approval_rules where id = rid)),
        hint = 'approval_rule:' || rid || ':voucher:' || v.id;
end
$$;
