# App điện thoại ERP (Android, iOS, Web ESS)

Một mã Flutter dựng ra 3 bản: app Android, app iOS và bản web **Web ESS** (phục vụ ở `https://<máy chủ ERP>/ess/`).
Đăng nhập bằng tài khoản ERP (gồm xác thực 2 lớp, đổi mật khẩu bắt buộc), gọi cùng API `/api` với web ERP — quyền, phạm vi dữ liệu, quy trình duyệt giữ nguyên như trên web.

Hướng dẫn người dùng: [docs/HUONG_DAN_APP_DIEN_THOAI.md](../docs/HUONG_DAN_APP_DIEN_THOAI.md) (trong app: Tôi › Hướng dẫn sử dụng).

## Chức năng đợt 1

| Thẻ | Nội dung | API |
|---|---|---|
| Tổng quan | Số dư tiền / phải thu / phải trả, doanh thu – chi phí 6 tháng, việc cần làm, thông báo | `/reports/dashboard`, `/todo`, `/notifications` |
| Duyệt | Chờ tôi duyệt / Tôi đã gửi, xem chứng từ + tệp đính kèm, duyệt / từ chối (từng cái hoặc nhiều), rút lại, uỷ quyền khi vắng | `/approvals*`, `/approval-delegations` |
| Đề nghị | Lập đề nghị thu / chi, chụp ảnh chứng từ đính kèm, gửi duyệt | `/cash-requests*` |
| Tra cứu | Công nợ đối tượng (131 / 331, hạn mức), tồn kho theo kho, giá bán | `/mobile/partners`, `/mobile/items`, `/prices/lookup` |
| Hiện trường | Trang /#/ban (dùng chung phiên của app), /#/kho, /#/xuong (mã máy / mã trạm) trong trình duyệt nhúng (`webview_flutter`); Web ESS mở thẻ mới cùng máy chủ. Quyền vị trí, máy ảnh xin khi trang cần (Android: `permission_handler` 12 — bản 13 đòi Android SDK 37) | `/auth/me`, `/data-scope/me` |
| Tôi | Đổi đơn vị, khoá vân tay / khuôn mặt, thông báo đẩy, hướng dẫn, đăng xuất | `/push/devices*` |

Thông báo đẩy (Firebase Cloud Messaging): máy chủ gửi khi chứng từ chờ người duyệt cấp hiện tại và khi chứng từ được duyệt / bị từ chối (`Infrastructure/PushSender.cs`).

## Cấu trúc

```
lib/
  main.dart, app.dart (giao diện, khoá vân tay), router.dart (đường dẫn), shell.dart (thanh thẻ, nhận thông báo)
  core/      api.dart (Dio, mã máy), session.dart (đăng nhập, đơn vị, quyền), push.dart, lock.dart, format.dart, widgets.dart
  features/  auth/ home/ approvals/ requests/ lookup/ me/
tool/make_icons.py   sinh biểu tượng Android / iOS / web từ assets/images/logo.png
```

## Môi trường

- Flutter stable (đã thử 3.44), Android SDK + JDK 17 cho Android; iOS cần máy Mac + Xcode **hoặc** dịch vụ dựng đám mây (tệp `codemagic.yaml` ở gốc repo).
- Chạy thử với API dev: `flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000` (máy ảo Android gọi máy tính qua 10.0.2.2).
- Kiểm: `flutter analyze` và `flutter test`.

### Tham số dựng (`--dart-define`)

| Tên | Ý nghĩa |
|---|---|
| `API_BASE_URL` | Địa chỉ máy chủ ERP (không có `/api`). Mặc định `https://erp.canhbuomdo.com`. Bản web luôn dùng chính địa chỉ đang mở. |
| `FIREBASE_PROJECT_ID`, `FIREBASE_SENDER_ID`, `FIREBASE_API_KEY` | Dự án Firebase của ERP |
| `FIREBASE_ANDROID_APP_ID` | Mã app Android trong Firebase (`1:…:android:…`) |
| `FIREBASE_IOS_APP_ID`, `FIREBASE_IOS_BUNDLE_ID` | Mã app iOS (`1:…:ios:…`), bundle `vn.canhbuomdo.erp` |

Thiếu tham số Firebase thì app vẫn chạy đủ chức năng, chỉ không nhận thông báo đẩy (mục Tôi › Thông báo đẩy ghi "Bản này chưa cấu hình thông báo đẩy"). Không ghi các giá trị này vào repo — đặt ở biến môi trường của máy dựng.

## Dựng

```powershell
# Android (khoá ký: android/key.properties — xem dưới)
flutter build apk --release --dart-define=API_BASE_URL=https://erp.canhbuomdo.com --dart-define=FIREBASE_PROJECT_ID=... (đủ các tham số trên)
flutter build appbundle --release ...          # tệp .aab nộp CH Play

# Web ESS — chạy trong PowerShell (Git Bash đổi /ess/ thành đường dẫn Windows)
flutter build web --release --base-href /ess/ --no-web-resources-cdn
# kết quả build/web → deploy/build.ps1 chép vào gói phát hành web/ess
```

`--no-web-resources-cdn` để bản web không tải gì từ máy chủ ngoài (phông, CanvasKit đều đi kèm).

### Khoá ký Android

Tạo một lần, giữ cẩn thận (mất khoá thì không cập nhật được app trên CH Play):

```
keytool -genkey -v -keystore erp-release.jks -keyalg RSA -keysize 2048 -validity 10000 -alias erp
```

`android/key.properties` (không đưa vào repo):

```
storeFile=D:/khoa/erp-release.jks
storePassword=...
keyAlias=erp
keyPassword=...
```

Không có tệp này thì bản release ký bằng khoá debug — chỉ để thử, không nộp CH Play được.

### iOS

`codemagic.yaml` có 2 luồng: `erp-ios-verify` (dựng không ký để kiểm mã) và `erp-ios-testflight` (ký, đưa lên TestFlight).
Cần: tài khoản Apple Developer, app `vn.canhbuomdo.erp` trên App Store Connect, khoá API App Store Connect tên `ErpAscKey` trong dịch vụ dựng,
nhóm biến `erp_firebase` (các tham số Firebase ở trên). Bản phát hành đưa lên App Store: đổi `aps-environment` trong `ios/Runner/Runner.entitlements` thành `production`
(hồ sơ ký App Store tự dùng môi trường production).

### Biểu tượng

`python tool/make_icons.py [ảnh_vuông.png]` sinh lại toàn bộ biểu tượng. Logo hiện có 128 px — nên thay ảnh 1024 × 1024 px trước khi nộp cửa hàng.

## Bật thông báo đẩy

1. Tạo dự án Firebase riêng cho ERP (console.firebase.google.com).
2. Thêm app Android, tên gói `vn.canhbuomdo.erp`; thêm app iOS, bundle `vn.canhbuomdo.erp`. Lấy các mã ở Cài đặt dự án → điền tham số dựng.
3. iOS: Cài đặt dự án → Cloud Messaging → tải khoá APNs (.p8, tạo ở tài khoản Apple Developer).
4. Máy chủ: Cài đặt dự án → Tài khoản dịch vụ → tạo khoá riêng (JSON) → chép lên máy chủ `/etc/scarletsails-erp/firebase-erp.json`
   (quyền 640, chủ root, nhóm của dịch vụ ERP), thêm vào `/etc/scarletsails-erp/erp.env`:
   `Push__FcmServiceAccountFile=/etc/scarletsails-erp/firebase-erp.json` rồi khởi động lại dịch vụ. Nhật ký dịch vụ ghi "Thông báo đẩy bật (dự án Firebase …)".

Khoá tài khoản dịch vụ là bí mật — không đưa vào repo, không gửi qua kênh chat.

## Thử nghiệm đầu cuối Web ESS

Dựng web, phục vụ `build/web` ở `/ess/` và chuyển `/api` về API dev (máy chủ tĩnh + proxy nhỏ, hoặc nginx như production), rồi chạy kịch bản trình duyệt
(Playwright) với tài khoản thử. Ô nhập Flutter web cần bấm chuột thật rồi gõ phím (`keyboard.type`), không dùng `fill()`.
