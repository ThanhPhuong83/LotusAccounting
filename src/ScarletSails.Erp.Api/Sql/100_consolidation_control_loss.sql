-- =====================================================================
-- 100_consolidation_control_loss: lần thay đổi tỷ lệ sở hữu đánh dấu MẤT QUYỀN KIỂM SOÁT (thoái vốn) — từ ngày đó báo cáo hợp nhất không cộng công ty
-- con; lãi / lỗ thoái vốn tính lại theo hợp nhất; phần còn giữ ≥ 20% theo phương pháp vốn chủ sở hữu (công ty liên kết), dưới 20% là đầu tư khác.
-- Tỷ lệ còn giữ được bằng 0 (bán hết) chỉ khi mất quyền kiểm soát. Mỗi quan hệ tối đa một lần, phải là lần thay đổi cuối cùng (kiểm ở API).
-- =====================================================================

alter table consolidation_link_changes add column loses_control boolean not null default false;
alter table consolidation_link_changes drop constraint if exists consolidation_link_changes_ownership_percent_check;
alter table consolidation_link_changes add constraint consolidation_link_changes_ownership_percent_check
    check (ownership_percent >= 0 and ownership_percent <= 100 and (ownership_percent > 0 or loses_control));
create unique index consolidation_link_changes_one_loss on consolidation_link_changes(link_id) where loses_control;
