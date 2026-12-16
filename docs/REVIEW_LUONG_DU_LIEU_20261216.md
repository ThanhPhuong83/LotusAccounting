# Bàn giao kiểm tra và sửa luồng dữ liệu kế toán · 16/12/2026

Mốc rà soát là `ed905e3` trên nhánh `erp-dot1-4`, gồm sáu commit từ `9ce4fd4` đến `ed905e3` và phần chuyển lỗ TNDN có sẵn. Đối chiếu lại mã hiện tại trước khi sửa vì có thể có thay đổi sau mốc này. Các đường dẫn mã bên dưới tính từ `src/ScarletSails.Erp.Api/`.

**Trạng thái ban đầu** — Đã tái hiện LD01, LD02 và LD04 bằng hàm nghiệp vụ với dữ liệu giả. Sáu mục còn lại là phát hiện khi đọc code, cần kiểm thử xác nhận. Chưa chạy kịch bản live cho chín tình huống này. Kết quả 1.754 kiểm thử .NET đạt và TypeScript đạt ở mốc review chưa bao phủ các tình huống dưới đây.

## Theo dõi xử lý

Ưu tiên P0 trước khi triển khai tự ghi sổ. Khi xử lý từng mục, bổ sung tên bài thử, kết quả và commit vào dòng tương ứng. Nếu mã hiện tại đã xử lý, ghi bằng chứng kiểm thử để tránh sửa trùng. Hai trường hợp LD06 cần được kiểm tra riêng.

- [x] P0 LD01 — Hạn mức tự ghi sổ và số tiền thực ghi. Đã sửa: thuế tính theo dòng khác thuế trên hoá đơn thì cảnh báo, không tự ghi; mức tiền xét số lớn hơn giữa hoá đơn và chứng từ sẽ lập. Thử: InvoicePostRulesTests, t308 (HĐ 36–38).
- [x] P0 LD02 — Khớp sai khách khi lịch sử mâu thuẫn với sao kê. Đã sửa: căn cứ trên chính dòng sao kê xét trước lịch sử; lịch sử gắn đối tượng mà dòng không nêu đối tượng đó thì không chọn sẵn. Thử: BankAgentRulesTests, t309.
- [x] P0 LD03 — Mất đơn vị quy đổi khi nhập kho từ XML. Đã sửa cho agent, nhập tay hoá đơn mua, hoá đơn bán từ XML, phiếu nhập từ ảnh. Chưa có hệ số: hỏi người dùng, lưu vào đơn vị quy đổi. Thử: t308 (HĐ 61–64, 5001), ui/erp-320. Phiếu nhập từ ảnh dùng cùng hàm, chưa có bài thử riêng cho đơn vị.
- [x] P0 LD04 — Lỗ thực trừ khác phụ lục và số dư năm sau. Đã sửa: số đã chuyển từng năm là số thực trừ, tính lại khi sửa năm cũ; phụ lục 03-2A luôn bằng C3a. Năm chưa dùng phần mềm trọn năm lấy số đã khai. Thử: t314, t041.
- [x] P0 LD05 — Thư báo thành công sau khi hoàn tác lưu hóa đơn. Đã sửa: chỉ đếm khi đã lưu cả hoá đơn và PDF; lỗi thì giữ nguyên thư, có việc chờ, tự thử lại tối đa 5 lượt (256). Thử: t307.
- [x] P1 LD06 — Đóng nhầm việc qua tháng và bỏ sót hóa đơn sau lượt 200. Đã sửa cả hai: việc đang mở ngoài khoảng ngày vẫn xét; hoá đơn chưa xét đi trước việc đang chờ. Thử: t308.
- [x] P1 LD07 — Đối trừ thất bại nhưng không có việc xử lý tiếp. Đã sửa: mỗi giấy báo chưa đối trừ là một việc, có nút Đối trừ lại, không lập giấy báo thứ hai. Thử: t309 (tự động và duyệt tay).
- [x] P1 LD08 — Tiền trả muộn hoặc ngày tương lai được tính là đúng hẹn. Đã sửa: chỉ tính tiền về đến ngày hẹn, bỏ phiếu thu đã huỷ. Thử: t310.
- [x] P1 LD09 — Cập nhật nháp đồng thời với đánh dấu nộp. Đã sửa: khoá dòng tờ khai khi cập nhật, đánh dấu nộp, huỷ, xoá. Thử hai kết nối: t312 (màn thuế và agent).

**Kết quả 16/12/2026** — Cả chín điểm đều tái hiện được trên bản trước khi sửa và đã sửa, cùng một commit `fix(erp): sua 9 loi luong du lieu LD01-LD09`.

## LD01 · Hạn mức tự ghi sổ

**Điểm kiểm tra** — `Domain/InvoicePosting.cs` (`Check`, `WhyNotAuto`), `Features/InvoicePostAgent.cs` dòng 160–170, `Features/PurchaseXmlEndpoints.cs` dòng 483–513, `Domain/Trade.cs` (`ComputeLine`).

**Tái hiện** — Một dòng 2 × 2.300.000, thuế suất dòng 10%, XML ghi tiền hàng 4.600.000, thuế 368.000, tổng 4.968.000 đồng. Giả lập chữ ký hợp lệ, nhà cung cấp đã có 5 hóa đơn, mã hàng chắc chắn, có đơn mua, hạn mức 5 triệu. Kiểm tra đầu vào trả 0 lỗi, 0 cảnh báo và cho phép tự ghi. Hàm tính dòng cho ra 5.060.000 đồng. Khi tạo chứng từ, chênh lệch chỉ được thêm vào danh sách cảnh báo.

**Tiêu chí đạt** — Kiểm tra lại tiền hàng, thuế và tổng theo cách tính của chứng từ trước khi cho tự ghi. Trường hợp trên phải chờ kiểm tra, chưa phát sinh sổ cái hay nhập kho đã ghi sổ. Thử thêm hóa đơn hợp lệ dưới ngưỡng, đúng ngưỡng và vượt ngưỡng. Giữ nguyên quy trình duyệt của đơn vị.

## LD02 · Lịch sử ngân hàng lấn át số tài khoản và hóa đơn

**Điểm kiểm tra** — `Domain/BankAgent.cs` (`Pattern`, `Suggest`), `Features/BankMatchAgent.cs` (`RowsAsync`, `RunAsync`), `web/src/screens/assistant/AgentParts.tsx` ở gốc repo (đánh dấu sẵn theo `sure`).

**Tái hiện** — Hai giao dịch trước của A có dạng `THANH TOAN HD 1201 111222333`. Dòng tiền vào mới là `THANH TOAN HD 8888 444555666`, 1.000.000 đồng, không có tên đối tác. Tài khoản 444555666 và hóa đơn 8888 còn nợ đúng số tiền thuộc B. Hai mẫu đều thành `thanh toan hd`. Không có lịch sử thì chọn B, có `Habit("131", 1, 2)` của A thì chọn A, `Sure = true`, không kèm hóa đơn.

**Tiêu chí đạt** — Không chọn sẵn hoặc tự ghi cho A. Kiểm tra căn cứ trực tiếp trước lịch sử, chuyển người dùng xem khi còn mâu thuẫn. Kiểm tra cả tiền ra TK 331 và trường hợp phí ngân hàng lặp lại.

## LD03 · Quy đổi đơn vị nhập kho

**Điểm kiểm tra** — `Features/InvoicePostAgent.cs` (`LinesAsync`, `OrdersAsync`), `Features/PurchaseXmlEndpoints.cs` dòng 483–487, `Features/TradeService.cs` (`ResolveUnitsAsync`). XML có `Unit` nhưng khi tạo `TradeLineInput` thiếu `Uom`. Bước khớp đơn cũng so sánh số lượng thô.

**Thử và xác nhận** — Mã hàng tồn theo chai, 1 thùng = 24 chai trong `item_units`. Nhập XML 10 thùng, tổng tiền hàng 2.400.000 đồng. Kỳ vọng nhập 240 chai, giá 10.000 đồng/chai, giữ nguyên tiền hàng. Đơn chỉ còn 20 chai không thể khớp đủ 10 thùng. Nếu thiếu hệ số, yêu cầu người dùng xác nhận trước khi ghi. Kiểm tra cả đường nhập tay từ XML và agent.

## LD04 · Số chuyển lỗ TNDN

**Điểm kiểm tra** — `Features/TaxCitEndpoints.cs` (`LossDataAsync`, `CheckLossAsync`), `Domain/CitRules.cs` (`Compute`, `LossSchedule`, `LossAvailable`), `Features/TaxCitAnnualEndpoints.cs` dòng 109–122, 219–220 và `Features/CitAnnualPrint.cs`.

**Tái hiện** — Lỗ 2024 là 100 triệu, năm 2025 khai chuyển 100 triệu nhưng chỉ có 40 triệu thu nhập trước chuyển lỗ, không có điều chỉnh khác. `Compute` giới hạn C3a ở 40 triệu. `LossSchedule` nhận số khai từ `cit_adjustments` nên phân bổ 100 triệu. `LossAvailable` cho năm 2026 trả 0. Màn quyết toán có cảnh báo sửa tay.

**Tiêu chí đạt** — Không để hồ sơ chốt hoặc xuất có C3a khác số đã chuyển trong phụ lục 03-2A. Với số thực trừ 40 triệu, còn 60 triệu cho 2026. Kiểm tra giao diện, Excel, PDF và tính lại khi sửa năm cũ. Xác minh quy định nghiệp vụ trước khi chọn cách chặn hoặc điều chỉnh. Không tự sửa số đã khai của đơn vị.

## LD05 · Hoàn tác lưu hóa đơn nhưng bộ đếm vẫn tăng

**Điểm kiểm tra** — `Features/InvoiceFetchAgent.cs` dòng 185–203 và 287–317, `Domain/Agents.cs` (`InvoiceMailRules.Status`). Biến `added` tăng trước khi lưu xong PDF. Hoàn tác về savepoint không hoàn tác biến trong bộ nhớ.

**Thử và xác nhận** — Dùng hộp thư thử, mô phỏng lỗi PostgreSQL khi lưu PDF sau khi chèn XML. So sánh `input_invoices`, `agent_mails`, việc chờ, bộ đếm, UID và trạng thái thư. Khi không có hóa đơn nào được lưu, không báo thành công hay chuyển thư sang thư mục đã xử lý. Thử thêm thư có hai XML, một thành công và một lỗi. Phải nhận biết phần lỗi, thử lại được và không tạo trùng phần thành công.

## LD06 · Phạm vi quét hóa đơn

**Điểm kiểm tra** — `Features/InvoicePostAgent.cs` dòng 84–109, `Features/InputInvoiceEndpoints.cs` (`StatesAsync`).

1. Để trống `Since`, tạo việc thiếu mã ngày cuối tháng rồi chạy lại đầu tháng sau. Không đánh dấu đã xử lý chỉ vì hóa đơn nằm ngoài khoảng quét. Kiểm tra khi mở rộng lại khoảng ngày.
2. Để 200 hóa đơn cũ chờ bổ sung, thêm hóa đơn thứ 201 mới hơn đủ điều kiện. Chạy nhiều lượt liên tiếp. Hóa đơn 201 phải được xét dù 200 việc cũ vẫn mở. Kiểm tra thêm trường hợp cùng ngày và không lập trùng khi chạy lại.

## LD07 · Chưa đối trừ sau khi lập giấy báo

**Điểm kiểm tra** — `Features/BankMatchAgent.cs` (`CreateAsync`, `RefreshAsync`, `ApproveAsync`), `Features/DebtSettlementEndpoints.cs` (`SaveItemsAsync`). Nhánh bắt lỗi chỉ hoàn tác phần đối trừ rồi tiếp tục lưu chứng từ tiền.

**Thử và xác nhận** — Sau khi gợi ý, làm hóa đơn bị chặn thanh toán hoặc đã được đối trừ ở phiên khác. Nếu giữ chứng từ tiền, hiển thị rõ hóa đơn chưa đối trừ, nguyên nhân và việc cần làm tiếp ngay cả khi sao kê đã khớp hết. Thử xử lý lại, xác nhận không lập giấy báo thứ hai. Bao phủ cả tự động và duyệt tay.

## LD08 · Mốc thời gian của lời hẹn trả nợ

**Điểm kiểm tra** — `Features/DebtCollectAgent.cs` (`SettlePromisesAsync`). Truy vấn Có 131 đối ứng 11x có ngày bắt đầu nhưng thiếu mốc kết thúc.

**Thử và xác nhận** — Ghi hẹn ngày 05/12, hẹn trả 10/12, thu đủ 15/12, lần quét tiếp theo 16/12. Không tính khoản trả muộn là đúng hẹn. Thử thu một phần trước hạn, thu đúng ngày, chứng từ tương lai và khoản bị đảo. Tách số thu đúng hạn đến ngày nhỏ hơn giữa ngày kiểm tra và ngày hẹn với số dư hiện tại dùng khi nhắc nợ. Khách đã hết nợ không nhận nhắc nợ mới.

## LD09 · Đồng thời cập nhật và đánh dấu nộp

**Điểm kiểm tra** — `Features/TaxFilingEndpoints.cs` (`LoadRow`, `RefreshAsync`, `/{id}/file`) và `Features/TaxReviewAgent.cs` (`ApproveAsync`). Trạng thái được đọc trước khi tính, câu cập nhật cuối chỉ lọc theo ID.

**Thử và xác nhận** — Dùng hai kết nối thử. A đọc bản nháp và dừng trước khi cập nhật. B đánh dấu nộp rồi commit. Cho A tiếp tục. Nếu B đã nộp thành công, A phải nhận thông báo xung đột và không đổi `values`, `warnings` hay `values_at`. Có thể khóa dòng hoặc cập nhật có điều kiện và kiểm tra số dòng tác động. Kiểm tra cả hai thứ tự thao tác, từ màn thuế và agent.

## Kiểm tra sau sửa

- Bổ sung bài thử hồi quy cho từng mục, xác nhận kết quả trước và sau sửa. Chạy `dotnet test tests/ScarletSails.Erp.Tests` và `cd web && npx tsc -b`.
- Các luồng tích hợp tham khảo `tests/live/t307.py` đến `t312.py`, dùng đơn vị thử riêng và làm theo [hướng dẫn chạy và dọn dữ liệu](LAM_TIEP.md) mục 3. Không dùng đơn vị 01 để tạo hoặc dọn dữ liệu thử.
- Đối chiếu chứng từ, dòng sổ, số lượng và số dư theo từng đối tượng. Tổng Nợ bằng tổng Có vẫn có thể đi kèm sai khách hoặc sai số lượng.
