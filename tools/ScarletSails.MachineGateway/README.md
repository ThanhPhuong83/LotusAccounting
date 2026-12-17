# Bộ thu số liệu máy

Chương trình chạy trên một máy tính nhỏ đặt ở xưởng (máy tính Windows, máy công nghiệp, hoặc máy Linux như Raspberry Pi), nối mạng với máy, PLC hoặc máy chủ MQTT. Nó đọc bộ đếm và tín hiệu chạy / dừng, gộp theo phút, rồi gửi về ERP. Mất mạng thì số được giữ ở đĩa và gửi bù khi có mạng.

Hỗ trợ:

- **Modbus TCP**: đọc bộ đếm ở thanh ghi holding hoặc input (16 hoặc 32 bit), tín hiệu chạy ở coil, discrete input hoặc một bit của thanh ghi.
- **MQTT 3.1.1**: nhận số đếm (cộng dồn hoặc tăng thêm) và trạng thái chạy qua chủ đề (topic), số có thể nằm trong một trường JSON. Có thể dùng TLS và đăng nhập.

Máy không có tín hiệu chạy thì bộ thu coi máy đang chạy khi bộ đếm còn tăng.

## Chuẩn bị

1. Trong ERP: **Điều hành xưởng › Kết nối máy**, quản trị bấm **Thêm bộ thu**, ghi lại **mã bộ thu**. Mã chỉ hiện một lần; mất thì bấm **Cấp lại mã**.
2. Bấm **Gắn máy** cho từng trạm. Địa chỉ IP, cổng, địa chỉ thanh ghi hoặc chủ đề MQTT lấy từ tài liệu máy hoặc người lập trình PLC.
3. Máy chạy bộ thu phải mở được kết nối tới máy (cổng Modbus thường là 502, MQTT là 1883 hoặc 8883) và tới địa chỉ ERP (https).

## Cài đặt

Cần .NET 10 runtime, hoặc bản đã đóng gói kèm runtime. Đóng gói từ mã nguồn:

```
dotnet publish tools/ScarletSails.MachineGateway -c Release -r win-x64 --self-contained -o publish/gateway
dotnet publish tools/ScarletSails.MachineGateway -c Release -r linux-arm64 --self-contained -o publish/gateway-arm64
```

Đặt cấu hình bằng biến môi trường. Không ghi mã bộ thu vào tệp:

| Biến | Ý nghĩa | Mặc định |
|---|---|---|
| `Gateway__ErpUrl` | Địa chỉ ERP, ví dụ `https://erp.congty.vn` | |
| `Gateway__Token` | Mã bộ thu do ERP cấp | |
| `Gateway__DataDir` | Thư mục hàng đợi trên đĩa | `data` |
| `Gateway__FlushSeconds` | Bao nhiêu giây gửi một lần | `15` |
| `Gateway__ConfigRefreshMinutes` | Bao nhiêu phút lấy lại cấu hình máy từ ERP | `5` |
| Tên biến ghi ở ô *Biến môi trường chứa mật khẩu* | Mật khẩu MQTT | |

**Windows** (chạy thành dịch vụ, khởi động cùng máy):

```
sc create ScarletSailsGateway binPath= "C:\gateway\ScarletSails.MachineGateway.exe" start= auto
```

Đặt các biến môi trường ở mức hệ thống (System Properties › Environment Variables), rồi `sc start ScarletSailsGateway`.

**Linux** (systemd), tệp `/etc/systemd/system/erp-gateway.service`:

```
[Unit]
Description=ScarletSails machine gateway
After=network-online.target

[Service]
Type=notify
WorkingDirectory=/opt/gateway
ExecStart=/opt/gateway/ScarletSails.MachineGateway
EnvironmentFile=/etc/erp-gateway.env
Restart=always

[Install]
WantedBy=multi-user.target
```

Tệp `/etc/erp-gateway.env` chứa `Gateway__ErpUrl=...` và `Gateway__Token=...`. Chỉ cho root đọc tệp này (`chmod 600`). Sau đó chạy `systemctl enable --now erp-gateway`.

## Kiểm tra

- ERP, **Kết nối máy**: bộ thu có *Liên lạc lần cuối* trong vài phút gần đây; từng máy có *Số liệu lần cuối*, *Trạng thái*, *Đếm hôm nay*. Cột *Lỗi bộ thu báo* nêu lỗi đọc máy (sai địa chỉ, máy tắt, không kết nối được).
- *Đang chờ gửi* lớn dần nghĩa là bộ thu không gửi được về ERP: kiểm tra mạng, địa chỉ ERP, mã bộ thu.
- Nhật ký của chương trình: Windows Event Log (dịch vụ) hoặc `journalctl -u erp-gateway`.

## Cách gửi số

- Mỗi máy, mỗi phút một dòng: số lần đếm tăng thêm, số giây máy chạy. Phút đang chạy dở cũng gửi để màn hình xưởng thấy gần ngay; khi phút hết thì gửi số đủ thay vào.
- Lúc máy chuyển chạy / dừng gửi kèm thời điểm. ERP dùng thời điểm này để tự ghi dừng máy khi dừng quá ngưỡng đã khai.
- Bộ đếm quay vòng (16 bit sau 65.535) hoặc bị đặt lại về 0 vẫn tính đúng phần tăng thêm.
- Hàng đợi `data/queue.jsonl` giữ các phút đã hết và lần chuyển trạng thái cho đến khi ERP nhận. Gửi lại một phút đã có thì ERP thay số, không cộng hai lần.
