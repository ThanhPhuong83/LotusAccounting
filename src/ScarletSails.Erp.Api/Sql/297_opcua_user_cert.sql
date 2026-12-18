-- =====================================================================
-- 297_opcua_user_cert: OPC UA đăng nhập máy chủ bằng chứng thư người dùng (X.509 user identity token).
--   * Cấu hình máy (machine_links.config) có user_auth = anonymous | username | certificate; certificate lấy chứng thư bộ thu tự tạo (user_cert_source = auto)
--     hoặc tệp PFX do đơn vị cấp đặt trên máy bộ thu (user_cert_file, mật khẩu trong biến môi trường user_cert_password_env) — khoá riêng không về ERP.
--   * machine_gateways.user_cert: chứng thư người dùng bộ thu tự tạo (dấu vân tay, chủ thể, hạn) để người quản trị máy chủ OPC UA gán quyền.
-- =====================================================================
alter table machine_gateways add column user_cert jsonb;
