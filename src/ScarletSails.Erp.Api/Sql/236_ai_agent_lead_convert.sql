-- 238: Trợ lý AI đề xuất chuyển khách tiềm năng thành khách hàng / cơ hội (crm_lead_convert, target = khách tiềm năng, dấu = updated_at của lead).
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'trade_update', 'order_draft', 'order_update', 'partner_create', 'item_create',
                    'crm_activity_create', 'crm_case_create', 'crm_opp_stage', 'crm_case_update', 'crm_lead_create', 'crm_lead_convert'));
comment on column ai_actions.target_id is 'voucher_update / trade_update: chứng từ; order_update: đơn hàng; crm_opp_stage: cơ hội; crm_case_update: phiếu yêu cầu; crm_lead_convert: khách tiềm năng';
