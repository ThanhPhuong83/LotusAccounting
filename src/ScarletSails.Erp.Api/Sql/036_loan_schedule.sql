-- Khế ước vay: cách trả nợ gốc để lập lịch trả nợ (gốc + lãi từng kỳ) và trích lãi vay cuối tháng
-- (nghiệp vụ cuối kỳ "Trích lãi vay", chứng từ LV: Nợ 635 / Có 335 theo dư nợ gốc từng ngày).
alter table loan_contracts
    add column repayment_method varchar(16) not null default 'none'
        check (repayment_method in ('none', 'bullet', 'equal_principal', 'annuity')),
    add column term_months      int check (term_months between 1 and 600),
    add column payment_day      int check (payment_day between 1 and 31),
    add column accrue_interest  boolean not null default true;
