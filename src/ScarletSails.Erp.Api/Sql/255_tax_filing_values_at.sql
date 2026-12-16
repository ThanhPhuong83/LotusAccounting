-- 255: lúc chụp số liệu của tờ khai (lập hoặc cập nhật nháp). Agent Thuế dùng để chỉ ra chứng từ thêm, sửa sau khi đã lấy số liệu lên tờ khai.
alter table tax_filings add column values_at timestamptz;
update tax_filings set values_at = created_at;
alter table tax_filings alter column values_at set not null, alter column values_at set default now();

-- Mức độ của việc agent nêu (số chứng từ, số tiền): việc đã bỏ qua chỉ hiện lại khi mức độ tăng.
alter table agent_items add column weight numeric(20, 2) not null default 0;
update agent_items set weight = coalesce((payload->>'count')::numeric, 0) where jsonb_typeof(payload->'count') = 'number';
