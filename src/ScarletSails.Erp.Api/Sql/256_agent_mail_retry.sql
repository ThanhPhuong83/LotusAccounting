-- 256: thư có hoá đơn chưa lưu được do lỗi khi lưu: số lần còn tự thử lại ở các lượt sau (0 = không thử lại).
alter table agent_mails add column retry smallint not null default 0;
