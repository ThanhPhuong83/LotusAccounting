-- 261: chứng từ do agent lập (nháp hoặc tự ghi sổ) — để đo tỷ lệ kế toán phải sửa, xoá trước khi chọn mức tự ghi sổ. Không khoá ngoại tới vouchers: chứng từ bị xoá vẫn được đếm.
create table if not exists agent_vouchers (
    voucher_id   bigint      primary key,
    company_id   int         not null references companies(id) on delete cascade,
    agent        varchar(30) not null,
    voucher_type varchar(4)  not null,
    voucher_no   varchar(30) not null,
    picked       boolean     not null default false,   -- người duyệt đã đổi gợi ý (mặt hàng, tài khoản, đối tượng) trước khi lập
    log_id       bigint      not null,                 -- change_log.id lúc lập xong: thay đổi về sau mới là người sửa
    created_at   timestamptz not null default now()
);
create index if not exists ix_agent_vouchers_company on agent_vouchers (company_id, agent, created_at);
