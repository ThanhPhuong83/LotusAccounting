# Bộ thu số liệu máy

Chương trình chạy trên một máy tính nhỏ đặt ở xưởng (máy tính Windows, máy công nghiệp, hoặc máy Linux như Raspberry Pi), nối mạng với máy, PLC hoặc máy chủ MQTT. Nó đọc bộ đếm và tín hiệu chạy / dừng, gộp theo phút, rồi gửi về ERP. Mất mạng thì số được giữ ở đĩa và gửi bù khi có mạng.

Hỗ trợ:

- **Modbus TCP**: đọc bộ đếm ở thanh ghi holding hoặc input (16 hoặc 32 bit), tín hiệu chạy ở coil, discrete input hoặc một bit của thanh ghi.
- **OPC UA**: theo dõi (subscription) điểm bộ đếm và điểm trạng thái chạy; chế độ bảo mật mặc định SignAndEncrypt, Basic256Sha256; đăng nhập ẩn danh, tên + mật khẩu, hoặc chứng thư người dùng X.509 (bộ thu tự tạo, hoặc tệp PFX đơn vị cấp).
- **MQTT 3.1.1**: nhận số đếm (cộng dồn hoặc tăng thêm) và trạng thái chạy qua chủ đề (topic), số có thể nằm trong một trường JSON. Có thể dùng TLS và đăng nhập.

Máy không có tín hiệu chạy thì bộ thu coi máy đang chạy khi bộ đếm còn tăng.

Bộ đếm cộng dồn của máy tụt xuống được xử lý theo cách khai ở ERP: **quay vòng** (cộng phần còn lại tới giá trị lớn nhất đã khai — không cho người vận hành reset bộ đếm), hoặc **chỉ cộng phần tăng** (bỏ qua lần tụt, ví dụ máy reset về 0 khi đổi ca hay mất điện).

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
| `Gateway__ConfigRefreshSeconds` | Bao nhiêu giây lấy lại cấu hình máy, chứng thư đã tin cậy từ ERP | `300` |
| `Gateway__MaxQueueItems` | Số dòng tối đa của hàng đợi trên đĩa; `0` = không giới hạn | `0` |
| `Gateway__QueueFullPolicy` | Hàng đợi đầy: `drop_oldest` (bỏ dòng cũ nhất) hoặc `drop_newest` (bỏ dòng mới) | `drop_oldest` |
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

## Chứng thư OPC UA

- Lần đầu chạy, bộ thu tự tạo chứng thư của mình ở `data/pki/own`. Dấu vân tay hiện ở ERP (Kết nối máy, chọn bộ thu); đưa người quản trị máy để máy chủ OPC UA tin cậy chứng thư này.
- Chứng thư máy chủ OPC UA chưa tin cậy được đưa vào `data/pki/rejected` và báo về ERP. Đối chiếu dấu vân tay với người quản trị máy rồi bấm **Tin cậy** ở ERP. Bộ thu chuyển chứng thư sang `data/pki/trusted` ở lần lấy cấu hình sau. Bộ thu không tự chấp nhận chứng thư lạ.

### Đăng nhập máy chủ bằng chứng thư người dùng (X.509)

- Ở ERP, ô **Đăng nhập máy chủ** chọn **Chứng thư người dùng (X.509)**. Máy chủ OPC UA phải mở cách đăng nhập này ở điểm cuối đã chọn; không thì bộ thu báo những cách máy chủ nhận.
- **Bộ thu tự tạo**: lần đầu kết nối, bộ thu tạo chứng thư người dùng RSA 2048, SHA-256, hạn 5 năm: khoá riêng `data/pki/user/private/user.pfx` (chỉ nằm trên máy bộ thu), phần công khai `data/pki/user/certs/user.der`. Dấu vân tay hiện ở ERP (chọn bộ thu). Đưa tệp `user.der` cho người quản trị máy chủ OPC UA để gán vào người dùng được phép đọc. Muốn tạo chứng thư mới (gần hết hạn, lộ khoá): dừng bộ thu, xoá hai tệp trên, chạy lại, gửi lại tệp mới.
- **Tệp PFX trên máy bộ thu**: chứng thư do tổ chức chứng thực của đơn vị cấp. Chép tệp `.pfx` / `.p12` vào máy bộ thu, khai đường dẫn đầy đủ ở ERP; mật khẩu tệp đặt vào biến môi trường (tên biến khai ở ERP, ví dụ `OPCUA_CERT_PASS`). ERP không lưu khoá riêng hay mật khẩu.
- Máy chủ không nhận chứng thư thì ERP báo lỗi kèm dấu vân tay chứng thư bộ thu đã dùng.

## Kiểm tra

- ERP, **Kết nối máy**: bộ thu có *Liên lạc lần cuối* trong vài phút gần đây; từng máy có *Số liệu lần cuối*, *Trạng thái*, *Đếm hôm nay*. Cột *Lỗi bộ thu báo* nêu lỗi đọc máy (sai địa chỉ, máy tắt, không kết nối được).
- *Đang chờ gửi* lớn dần nghĩa là bộ thu không gửi được về ERP: kiểm tra mạng, địa chỉ ERP, mã bộ thu.
- Nhật ký của chương trình: Windows Event Log (dịch vụ) hoặc `journalctl -u erp-gateway`.

## Cách gửi số

- Mỗi máy, mỗi phút một dòng: số lần đếm tăng thêm, số giây máy chạy. Phút đang chạy dở cũng gửi để màn hình xưởng thấy gần ngay; khi phút hết thì gửi số đủ thay vào.
- Lúc máy chuyển chạy / dừng gửi kèm thời điểm. ERP dùng thời điểm này để tự ghi dừng máy khi dừng quá ngưỡng đã khai.
- Bộ đếm quay vòng (16 bit sau 65.535) hoặc bị đặt lại về 0 vẫn tính đúng phần tăng thêm.
- Mỗi lần gửi kèm **số cộng dồn** của bộ thu và mốc thời gian. ERP lấy số tại lúc kết thúc trừ số tại lúc bắt đầu lượt làm, nên sai lệch tối đa một chu kỳ gửi ở mỗi đầu. Số cộng dồn lưu ở `data/odometer.json`, khởi động lại vẫn tiếp tục.
- Hàng đợi `data/queue.jsonl` giữ phút đã hết, lần chuyển trạng thái, số cộng dồn cho đến khi ERP nhận. Gửi lại một phút đã có thì ERP thay số, không cộng hai lần. Mất mạng, ERP lỗi tạm thời thì giữ lại gửi sau. Lô bị ERP từ chối vì dữ liệu sai được chuyển sang `data/quarantine.jsonl` để không chặn các lô sau; ERP báo số dòng cách ly.
- Đặt `MaxQueueItems` thì khi đầy bỏ dòng theo `QueueFullPolicy`; số dòng bị bỏ báo về ERP.
