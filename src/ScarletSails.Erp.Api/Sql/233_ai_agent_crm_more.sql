-- 235: Trợ lý AI đề xuất thêm thao tác CRM chờ duyệt — chuyển giai đoạn cơ hội (crm_opp_stage, target = cơ hội, dấu = updated_at),
--   trao đổi / ghi chú / đổi trạng thái phiếu yêu cầu (crm_case_update, target = phiếu, dấu = sự kiện cuối của phiếu), tạo khách tiềm năng (crm_lead_create).
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'trade_update', 'order_draft', 'order_update', 'partner_create', 'item_create',
                    'crm_activity_create', 'crm_case_create', 'crm_opp_stage', 'crm_case_update', 'crm_lead_create'));
comment on column ai_actions.target_id is 'voucher_update / trade_update: chứng từ; order_update: đơn hàng; crm_opp_stage: cơ hội; crm_case_update: phiếu yêu cầu';
comment on column ai_actions.target_stamp is 'Dấu thời điểm đối tượng lúc đề xuất (chứng từ / đơn / cơ hội: updated_at hoặc created_at; phiếu yêu cầu: sự kiện cuối) — duyệt so lại';
