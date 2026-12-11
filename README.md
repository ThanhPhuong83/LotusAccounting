# Scarlet Sails ERP

Phần mềm ERP / kế toán doanh nghiệp, cùng họ sản phẩm với Scarlet Sails HRM
(cùng công nghệ, font Roboto và bảng màu xanh rêu). CSDL PostgreSQL riêng.

| Thành phần | Công nghệ | Thư mục |
|---|---|---|
| API | .NET 10 minimal API + Npgsql + Dapper, JWT | `src/ScarletSails.Erp.Api` |
| Web | React 19 + Vite 8 + TypeScript, lucide-react | `web` |
| Test | xUnit (quy tắc chứng từ, bảng cân đối phát sinh) | `tests/ScarletSails.Erp.Tests` |
| CSDL | PostgreSQL 17, migration SQL nhúng trong dll | `src/ScarletSails.Erp.Api/Sql` |

## Chạy trên máy dev

1. **PostgreSQL** — cụm riêng cho ERP (không đụng cụm khác trên máy):
   ```bash
   "C:/Program Files/PostgreSQL/17/bin/initdb" -D C:/temp/erp-pg -U postgres -A trust -E UTF8 --locale=C
   "C:/Program Files/PostgreSQL/17/bin/pg_ctl" -D C:/temp/erp-pg -o "-p 55700" -l C:/temp/erp-pg.log start
   "C:/Program Files/PostgreSQL/17/bin/psql" -p 55700 -U postgres -c "create database erp_dev"
   ```
   Lần sau chỉ cần lệnh `pg_ctl ... start`.
2. **API** (cổng 5190): chép `src/ScarletSails.Erp.Api/appsettings.Development.example.json` thành `appsettings.Development.json`
   (tệp này không đưa vào git), điền `Jwt:Key` bằng chuỗi ngẫu nhiên ≥ 32 ký tự, rồi
   `cd src/ScarletSails.Erp.Api && dotnet run --launch-profile http`
   - Lần đầu tự tạo bảng, tài khoản `admin` / `Admin@123` (chỉ ở Development), một đơn vị
     với hệ thống tài khoản mẫu và dữ liệu mẫu (`Seed:DemoData`).
3. **Web** (cổng 5180): `cd web && npm install && npm run dev` → http://localhost:5180
4. **Test**: `dotnet test tests/ScarletSails.Erp.Tests`; kiểm kiểu web: `cd web && npx tsc -b`.

## Máy chủ (production)

Không có cấu hình bí mật trong repo. Đặt bằng biến môi trường:

- `ConnectionStrings__Erp` — chuỗi kết nối Postgres
- `Jwt__Key` — khoá ký token, tối thiểu 32 ký tự
- `Cors__Origins__0` — tên miền web (nếu web và API khác tên miền)
- `Seed__AdminPassword` — mật khẩu admin lần đầu (bỏ trống → sinh ngẫu nhiên, in ra log một lần)

Web build (`npm run build` → `web/dist`) đặt sau reverse proxy, chuyển `/api` sang API.

Hướng dẫn đóng gói, cài đặt, cập nhật, sao lưu / khôi phục trên máy chủ Linux: [deploy/README.md](deploy/README.md).

## Nghiệp vụ đợt 1 (lõi kế toán)

- **Hệ thống**: nhiều đơn vị, người dùng, vai trò & 8 mã quyền, nhật ký thao tác, khoá sổ theo tháng.
- **Danh mục**: hệ thống tài khoản (cây nhiều cấp, mỗi đơn vị một bản), khách hàng / nhà cung cấp /
  nhân viên, tài khoản ngân hàng, vụ việc, loại tiền & tỷ giá, số dư đầu kỳ.
- **Chứng từ**: phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán; nháp / ghi sổ;
  tự cấp số `PT26120001`; ngoại tệ quy đổi theo tỷ giá; in phiếu kèm số tiền bằng chữ.
- **Sổ sách & báo cáo**: sổ nhật ký chung, sổ chi tiết tài khoản, sổ quỹ tiền mặt, sổ tiền gửi,
  bảng kê chứng từ, bảng cân đối phát sinh (tách dư Nợ/Có theo đối tượng), tổng hợp và sổ chi tiết
  công nợ phải thu / phải trả, trang tổng quan.
- **Giao diện**: tìm nhanh chức năng Ctrl+K, ghim "Hay dùng", lưới lọc từng cột, sắp xếp,
  dòng tổng, khoá cột, kéo độ rộng, menu chuột phải, kết xuất CSV, mẫu điều kiện lọc lưu theo người dùng.

## Nghiệp vụ đợt 2 (mua, bán, kho)

- **Danh mục**: mặt hàng / vật tư / dịch vụ, nhóm hàng, kho, tồn kho đầu kỳ (đối chiếu số dư TK hàng).
- **Bán hàng**: đơn đặt hàng, hoá đơn bán hàng, hàng bán bị trả lại; chiết khấu, thuế GTGT từng dòng;
  lập hoá đơn từ đơn, lập phiếu thu / giấy báo có từ hoá đơn; sổ chi tiết bán hàng có lãi gộp.
- **Mua hàng**: đơn mua hàng, hoá đơn mua hàng (hàng hoá và dịch vụ), trả lại hàng mua; bảng kê mua vào.
- **Tồn kho**: phiếu nhập, xuất, chuyển kho; giá vốn bình quân (tạm tính khi ghi sổ, tính lại cuối tháng);
  không cho xuất âm kho; tổng hợp nhập xuất tồn, thẻ kho.
- Mọi chứng từ tự sinh bút toán vào sổ cái, nên sổ sách và báo cáo của đợt 1 cập nhật theo.

## Nghiệp vụ đợt 3 (cuối kỳ, báo cáo tài chính, thuế, tài sản, giá thành)

- **Thực hiện cuối kỳ**: khấu hao TSCĐ, phân bổ CCDC, giá thành, tính giá xuất kho, khấu trừ thuế GTGT,
  kết chuyển lãi lỗ. Xem trước, chạy lại, huỷ; báo khi cần chạy lại.
- **Tài sản**: TSCĐ, CCDC / chi phí trả trước, bảng tính khấu hao cả năm.
- **Giá thành** giản đơn: tập hợp 621/622/627 → 154, chia theo hệ số, tự nhập kho thành phẩm.
- **Báo cáo tài chính** B01, B02, B03 (trực tiếp) có cột so sánh, in, kiểm tra cân đối.
- **Thuế GTGT**: bảng kê bán ra / mua vào, tờ khai 01/GTGT bản nháp.

## Nghiệp vụ đợt 4a (dự án, ngân sách, CRM, tiền lương, Excel)

- **Dự án**: lãi lỗ theo dự án / vụ việc, chi tiết bút toán, % ghi nhận so với giá trị hợp đồng.
- **Ngân sách** năm theo tháng, TK, dự án; gợi ý từ năm trước; so sánh ngân sách – thực hiện.
- **CRM**: cơ hội bán hàng (bảng giai đoạn kéo thả), hoạt động chăm sóc, tạo khách hàng, lập đơn đặt hàng từ cơ hội.
- **Tiền lương**: bảng tổng hợp lương theo bộ phận (nhập tay / Excel / HRM gửi) → chứng từ LG.
- **Xuất Excel (.xlsx)** từ máy chủ ở mọi lưới.

### HRM gửi bảng lương

Tạo khoá ở **Hệ thống › Khoá API tích hợp** (chỉ hiện một lần), rồi:

```http
POST /api/integrations/payroll
X-Api-Key: ssk_...
Content-Type: application/json

{ "year": 2026, "month": 1, "lines": [
  { "department": "Xưởng sản xuất", "headcount": 40, "gross": 320000000,
    "emp_si": 25600000, "emp_hi": 4800000, "emp_ui": 3200000, "pit": 1500000, "other_deduct": 0,
    "co_si": 56000000, "co_hi": 9600000, "co_ui": 3200000, "co_union": 6400000, "emp_union": 0, "net": 284900000 } ] }
```

Bộ phận phải được gắn TK chi phí ở **Tiền lương › Bộ phận → TK chi phí lương**. Gửi lại cùng tháng sẽ thay chứng từ cũ
(kỳ kế toán phải đang mở). `net` có thể bỏ; nếu gửi thì phải bằng `gross` trừ các khoản khấu trừ. `emp_union` (đoàn phí người lao động,
Có 3388) có thể bỏ. HRM Scarlet Sails gửi sẵn từ màn Hạch toán lương › Gửi sang ERP (bộ phận = mã trung tâm chi phí).

Có thể gửi kèm (hoặc thay cho `lines`) chi tiết từng nhân viên — ERP cộng theo bộ phận để hạch toán (nếu gửi cả `lines` thì phải khớp) và dùng cho
bảng thanh toán tiền lương, tổng hợp lương nhân viên, khấu trừ thuế TNCN:

```
"employees": [ { "employee_code": "NV001", "employee_name": "Nguyễn Văn An", "tax_code": "8001234567", "id_card_no": "001090012345",
  "department": "Xưởng sản xuất", "residency": "contract",            // contract | casual (không HĐLĐ / < 3 tháng) | nonresident
  "work_days": 26, "base_salary": 9000000, "gross": 12000000, "taxable": 11270000, "emp_si": 720000, "emp_hi": 135000, "emp_ui": 90000,
  "emp_union": 0, "dependents": 1, "family_deduction": 21700000, "assessable": 0, "pit": 0, "other_deduct": 0, "net": 11055000,
  "co_si": 1575000, "co_hi": 270000, "co_ui": 90000, "co_union": 180000 } ]
```
`taxable` bỏ = `gross`; `assessable` bỏ = `taxable` − bảo hiểm NLĐ − `family_deduction` (không âm); `net` bỏ = tự tính.

Chi phí nhân sự khác (cùng khoá API, phạm vi payroll) — mỗi tháng × loại một chứng từ NS, gửi lại = thay:

```
POST /api/integrations/hr-costs
X-Api-Key: ssk_…
{ "year": 2026, "month": 11, "category": "canteen",          // canteen | outsourcing | transport
  "lines": [ { "supplier": "Bếp ăn An Bình", "tax_code": "0101234567", "quantity": 1300, "amount": 32500000,
               "description": "Suất ăn theo hoá đơn", "department": "XUONG" } ] }
```

Khai TK cho từng loại (và nếu cần cho từng bộ phận = mã trung tâm chi phí HRM) ở Tiền lương › Chi phí nhân sự từ HRM → TK;
`department` trống hoặc chưa khai thì dùng dòng mặc định của loại. Nhà cung cấp khớp theo mã số thuế, rồi tên, rồi NCC mặc định.

## Nghiệp vụ đợt 4b (hoá đơn điện tử, trợ lý AI)

- **Hoá đơn điện tử** (Bán hàng): lập XML, phát hành, huỷ, tra trạng thái cho hoá đơn bán hàng đã ghi sổ. Mới dựng
  khung — chỉ có nhà cung cấp **Giả lập** (môi trường thử). Cấu hình ở **Bán hàng › Cấu hình hoá đơn điện tử**;
  thông tin người bán lấy từ danh mục **Đơn vị** (phải có mã số thuế và địa chỉ).
- **Trợ lý AI** (Trợ lý AI › Hỏi đáp số liệu): hỏi số liệu bằng lời, trợ lý tra sổ sách chỉ đọc rồi trả lời.
  Câu hỏi và số liệu tra được gửi tới Claude API (Anthropic). Quyền `ai.use`.

- **Xuất PDF** ở mọi lưới / báo cáo dạng bảng và bản thể hiện PDF của hoá đơn điện tử.

### Thư viện bên thứ ba và giấy phép

| Thư viện | Giấy phép | Ghi chú |
|---|---|---|
| ClosedXML | MIT | Excel |
| PDFsharp-MigraDoc **6.2.4** | MIT | PDF — **không nâng lên 6.5+** (AGPL-3.0) nếu chưa mua giấy phép thương mại |
| Roboto (font nhúng) | Apache 2.0 | `src/ScarletSails.Erp.Api/Fonts/LICENSE-Roboto.txt` |
| Anthropic (C# SDK) | MIT | Trợ lý AI |
| PdfPig | Apache 2.0 | Chỉ dùng trong test |

### Bật trợ lý AI

Đặt khoá Claude API cho tiến trình API (không ghi vào repo):

```powershell
$env:ANTHROPIC_API_KEY = "sk-ant-..."          # hoặc Assistant__ApiKey
dotnet run --project src/ScarletSails.Erp.Api
```

Máy dev có thể đăng nhập bằng `ant auth login` thay cho khoá. Tuỳ chọn: `Assistant__Enabled=false` để tắt,
`Assistant__Model` (mặc định `claude-opus-5-5`), `Assistant__Effort` (mặc định `medium`), `Assistant__MaxToolRounds`.

Lộ trình các đợt sau: [docs/KE_HOACH_ERP.md](docs/KE_HOACH_ERP.md).
