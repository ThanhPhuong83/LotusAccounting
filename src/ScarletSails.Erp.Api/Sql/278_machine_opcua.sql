-- =====================================================================
-- 278_machine_opcua: kết nối máy qua OPC UA (bộ thu là OPC UA client, theo dõi điểm bộ đếm, điểm trạng thái chạy).
-- =====================================================================
alter table machine_links drop constraint machine_links_protocol_check;
alter table machine_links add constraint machine_links_protocol_check check (protocol in ('modbus', 'mqtt', 'opcua'));
