-- 172: Rà lại thông báo hoá đơn điện tử đã lập sai 04/SS-HĐĐT theo Nghị định 70/2025/NĐ-CP (Phụ lục IA, từ 01/6/2025) và
-- Thông tư 91/2026/TT-BTC (Phụ lục III, từ 01/7/2026): cột (8) "Thông báo/ Giải trình" — thêm tính chất 'notify' (thông báo).
-- Giữ cancel / adjust / replace cho thông báo lập trước 01/6/2025 (lịch sử); kiểm tra theo ngày thông báo ở phần mềm.
do $$
declare c text;
begin
    for c in
        select con.conname from pg_constraint con
        where con.conrelid = 'einvoice_error_notice_lines'::regclass and con.contype = 'c' and pg_get_constraintdef(con.oid) like '%nature%'
    loop
        execute format('alter table einvoice_error_notice_lines drop constraint %I', c);
    end loop;
end $$;

alter table einvoice_error_notice_lines
    add constraint ck_einvoice_error_notice_lines_nature check (nature in ('notify', 'explain', 'cancel', 'adjust', 'replace'));
