-- 321: khoá có hạn dùng chung (lease). Giữ quyền làm một việc (vd duyệt một việc của agent) mà không phải giữ kết nối CSDL trong lúc làm —
-- khoá tư vấn theo phiên buộc giữ kết nối đến khi xong, trong khi việc đó lại tự mở kết nối khác (mỗi lượt chiếm hai kết nối).
-- Hết hạn thì người khác lấy được (máy chủ dừng giữa chừng không khoá mãi). Dùng được khi chạy nhiều máy chủ API.
create table if not exists app_leases (
    lease_key  text primary key,
    holder     text not null,
    expires_at timestamptz not null
);
