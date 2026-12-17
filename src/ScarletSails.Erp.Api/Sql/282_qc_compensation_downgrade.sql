-- =====================================================================
-- 282_qc_compensation_downgrade: xử lý hàng không đạt theo chế độ kế toán (TT 99/2025, giữ nội dung TT 200 về TK 138, 154).
--   * qc_dispositions 'downgrade': hạ cấp sang mã hàng khác — lệnh lắp ráp một linh kiện ra mã mới cùng số lượng, giá nhập luôn bằng giá xuất (giữ giá gốc).
--   * qc_dispositions.compensation_voucher_id: xuất huỷ có người bồi thường — phiếu kế toán Nợ 1388 / 334 / Có TK chi phí đã ghi khi xuất huỷ
--     (kết quả: Nợ 1388, 334, phần còn lại vào chi phí / Có TK hàng tồn kho).
--   * ncrs.compensation_voucher_id: sản phẩm hỏng không sửa chữa được trong sản xuất có người bồi thường — Nợ 1388 / 334 / Có 154 theo vụ việc của lệnh.
-- =====================================================================
alter table qc_dispositions drop constraint qc_dispositions_kind_check;
alter table qc_dispositions add constraint qc_dispositions_kind_check check (kind in ('return', 'concession', 'scrap', 'transfer', 'rework', 'downgrade'));
alter table qc_dispositions
    add column to_item_id int references items(id),
    add column assembly_order_id int references assembly_orders(id) on delete set null,
    add column compensation_voucher_id bigint references vouchers(id) on delete set null,
    add constraint qc_dispositions_downgrade check ((kind = 'downgrade') = (to_item_id is not null));
alter table ncrs add column compensation_voucher_id bigint references vouchers(id) on delete set null;
