-- Quy tắc chăm sóc khách theo nhóm: xoá nhóm đối tượng đang được quy tắc dùng thì chặn (như khuyến mại), không để quy tắc
-- âm thầm chuyển thành áp dụng cho mọi khách (trước đây on delete set null).
alter table crm_care_rules drop constraint if exists crm_care_rules_partner_group_id_fkey;
alter table crm_care_rules add constraint crm_care_rules_partner_group_id_fkey
    foreign key (partner_group_id) references partner_groups(id);
