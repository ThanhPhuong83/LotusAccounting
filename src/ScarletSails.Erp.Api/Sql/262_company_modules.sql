-- 262: phân hệ đơn vị đang dùng. null = dùng tất cả (kể cả phân hệ làm thêm sau này); có danh sách = chỉ các mã trong danh sách (Domain/AppModules.cs), phần lõi luôn bật.
alter table companies add column if not exists modules text[];
