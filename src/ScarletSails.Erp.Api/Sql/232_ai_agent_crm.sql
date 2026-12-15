-- 234: Trợ lý AI đề xuất thao tác CRM chờ duyệt — tạo việc chăm sóc khách hàng (crm_activity_create, kết quả crm_activities.id)
--   và phiếu yêu cầu / khiếu nại (crm_case_create, kết quả crm_cases.id + mã). Quyền nghiệp vụ crm.edit; phạm vi CRM kiểm lại bằng quyền người duyệt lúc duyệt.
alter table ai_actions drop constraint if exists ai_actions_kind_check;
alter table ai_actions add constraint ai_actions_kind_check
    check (kind in ('voucher_draft', 'voucher_update', 'trade_draft', 'trade_update', 'order_draft', 'order_update', 'partner_create', 'item_create',
                    'crm_activity_create', 'crm_case_create'));
comment on column ai_actions.result_id is 'Chứng từ / đơn hàng / đối tượng / mặt hàng / việc chăm sóc / phiếu yêu cầu được lập (theo kind)';
