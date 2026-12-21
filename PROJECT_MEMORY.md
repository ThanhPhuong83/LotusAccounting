# PROJECT MEMORY — Scarlet Sails ERP

Các điểm cần đối chiếu giữa XML, chứng từ, sổ cái, công nợ và tờ khai được ghi tại [LD01–LD09](docs/REVIEW_LUONG_DU_LIEU_20261216.md).

## Kiến trúc
- Repo riêng, độc lập với HRM (`D:\Aplication\Lotus-System`); chỉ dùng chung công nghệ + bảng màu.
- API .NET 10 minimal API, Npgsql + Dapper (không EF). JSON **snake_case** cả vào lẫn ra
  (trùng tên cột → dòng Dapper động trả thẳng). `DefaultTypeMap.MatchNamesWithUnderscores = true`.
- Npgsql 10 trả cột `date` là `DateOnly`: đọc vào thuộc tính `DateTime` phải ép `::timestamp` trong SQL;
  record dùng constructor → đặt bí danh cột trùng tên tham số (`as "IsDetail"`).
- Migration: `Sql/*.sql` nhúng dll, chạy theo tên, ghi `schema_migrations`, khoá advisory.
- Đa đơn vị: header `X-Company-Id`, nhóm endpoint `.CompanyScope()` kiểm quyền vào đơn vị.
- Quyền: mã quyền trong `roles.permissions` → claim `perm` trong JWT; `.RequirePerm(...)`. `is_admin` có mọi quyền.

## Trạng thái đơn mua / đơn bán tự hoàn thành (18/12/2026, 303)
- Đơn PO / SO Đang thực hiện mà mọi dòng đã nhận / giao đủ và lập hoá đơn đủ (chứng từ đã ghi sổ, cùng cách tính danh sách đơn) → `done`, `auto_done = true`; thiếu lại thì đơn `auto_done` mở lại. Đổi tay (PUT status, đổi trạng thái khi sửa đơn) → `auto_done = false`, không tự đổi nữa.
- Cộng số lượng / giá trị chứng từ theo dòng đơn (`trade_lines.order_line_id`) luôn qua hàm SQL `trade_order_qty(v.voucher_type, t.quantity)` (304): phiếu trả lại hàng mua giao bù (TM, `vouchers.redeliver`) gắn dòng đơn và tính âm. Trả lại không giao bù không gắn đơn.
- Mã mới thêm / sửa / xoá / đổi ghi sổ chứng từ hàng hoá có `order_line_id` phải đi qua `TradeService` (đã gọi `OrderStatusSync`) hoặc tự gọi `OrderStatusSync.SyncAsync` với các đơn bị ảnh hưởng.

## Agent tự động (16/12/2026, 252)
- Thêm agent: khai ở `AgentRules.All`, viết lớp `IAgent`, đăng ký `AddSingleton<IAgent, …>` ở Program.cs, phần giao diện riêng ở `AgentParts.tsx`, hướng dẫn `ai/agents`.
- Agent chỉ dùng `AgentContext.RunAs / User`, không bao giờ tự duyệt, chuyển tiền, nộp tờ khai, khoá sổ. Việc cần người: `AgentItems.PutAsync` với khoá ổn định (không sinh trùng, việc đã bỏ qua không sống lại).
- Agent soát toàn bộ mỗi lượt (Soát sổ, Thuế): gom danh sách rồi gọi `AgentItems.SyncAsync` — tự đóng việc đã hết, mở lại việc tái diễn, việc đã bỏ qua chỉ hiện lại khi `Count` tăng (dùng số chứng từ, số tiền hoặc `TaxReviewRules.Urgency`).
- Dòng từ hoá đơn, phiếu ngoài phần mềm luôn qua `PurchaseXmlEndpoints.UnitAsync` để quy đổi đơn vị tính; không tạo `TradeLineInput` bằng số lượng thô. Bộ đếm trong agent chỉ tăng sau khi savepoint đã giải phóng.
- AI trong agent chỉ gợi ý: mã, tài khoản phải có trong danh sách đã gửi; lời viết phải qua `DebtCollectRules.NumbersKnown` (không có số lạ); người duyệt mới có hiệu lực. Số liệu không đổi thì không hỏi lại.
- Nội dung từ bên ngoài (thư, hoá đơn) là dữ liệu không tin cậy: không tự mở đường dẫn, không đưa vào lệnh hệ thống của AI.

## Phê duyệt nhiều cấp (11/12/2026, 101)
- Chặn ghi sổ nằm ở trigger CSDL hoãn tới commit (`vouchers_approval_check`) — mọi đường ghi sổ đều bị kiểm; mã mới set `vouchers.status = 'posted'`
  không cần tự kiểm. Phiên tính lại cần sửa tổng tiền chứng từ đã ghi sổ phải đặt `erp.cost_recalc` / `erp.fx_recalc` (nếu không, chứng từ khớp quy trình
  mà chưa duyệt sẽ làm hỏng commit). Lỗi SQLSTATE `ER001` → 400.
- Lần gửi chụp lại các cấp (`approval_request_steps`); sửa / xoá quy trình không đổi lần đang chờ. Người gửi không tự duyệt.
- Đề nghị thu / chi: có quy trình khớp → đi qua `ApprovalEndpoints.SubmitAsync / DecideAsync / RecallAsync` (đồng bộ `cash_requests.status`); không → một cấp như cũ.
- (104) Ai được duyệt cấp nào: luôn hỏi hàm SQL `approval_actor_for(request, level, user, ngày)` (người / nhiều người / vai trò của cấp + uỷ quyền còn hiệu
  lực) — không tự join `user_id` / `role_id`. Tên người duyệt hiển thị: `approval_approver_names`. Tự ghi sổ chạy SAU commit việc duyệt.
- (106) Đối tượng duyệt: voucher / cash_request / order — cột `approval_requests` theo `Col(kind)`; đơn chặn ở trigger `vouchers.order_id` (lập hoá đơn) và
  `SaveOrderInTx` (lập đơn từ báo giá) qua `approval_order_ok`. Thêm đối tượng mới: sửa ràng buộc `approval_requests_doc_check`, `LoadDocAsync`, danh sách.
- (116) Tự động: số cấp của lần gửi = `ApprovalRules.LevelsNeeded` (hạn mức cấp, chụp vào `approval_request_steps.max_amount`); hành động `'auto'` tính như
  đã duyệt ở thanh duyệt. Lưu chứng từ có ghi sổ đi qua `SaveWithAutoSubmitAsync` (bắt ER001 + HINT quy trình) — thêm đường lưu mới có ghi sổ thì dùng nó.
  Lập chứng từ trong giao dịch khác (mẫu định kỳ…) phải tự xử lý: cần duyệt → lập nháp, đừng để trigger hỏng commit. Tự qua cấp chỉ khi người gửi là
  người duyệt trực tiếp (không theo uỷ quyền).
- (117) Hoá đơn mua `invoice_later`: thuế GTGT không nằm trên MH mà ở chứng từ NH của lần nhận (`invoice_receipts`); báo cáo thuế đọc MH phải bỏ
  `invoice_later` (bảng kê, 01/TNDN). MH đã nhận (invoice_receipt_id) bị khoá sửa / xoá — xoá lần nhận trước.
- (118) Truy vấn công nợ theo chứng từ (tuổi nợ, đối trừ) gom theo `coalesce(voucher_lines.debt_voucher_id, ledger_entries.voucher_id)` qua `ledger_entries.line_id` —
  chứng từ mới muốn cộng công nợ vào chứng từ khác thì ghi `debt_voucher_id` cho dòng.
- (121) Khế ước cho vay dùng chung bảng `loan_contracts` (`direction`): mọi truy vấn khế ước dùng `Loan.PAcc / IAcc / AAcc / S` thay vì ghi cứng 341 / 635 / 335;
  danh sách / báo cáo / dự báo của khế ước vay phải lọc `direction = 'borrow'`.
- (107) Bảng kê 01/TNDN lấy (đã ghi sổ): MH không số hoá đơn, không nhập khẩu (dòng hàng + chi phí cùng người bán); CP không số hoá đơn; PC / BN / PK ghi Nợ 15x / 21x / 24x / 6xx / 811 cho đối tượng có số CCCD, chứng từ không kê hoá đơn ở dòng nào; người bán: tên / địa chỉ trên chứng từ trước, danh mục sau; `partners.id_card_no` trước MST.
- (244) Tờ khai 01/GTGT: mọi nơi lấy số qua `FinancialEndpoints.VatReturnFullAsync` (phân bổ, điều chỉnh, gợi ý); công thức ở `PeriodEndRules.VatReturn` + `VatExtras`. [37] = GIẢM số còn được khấu trừ (tăng phải nộp), [38] = TĂNG. [22] lấy qua `VatAllocationEndpoints.Prior` (trừ phần tờ khai bổ sung đã khai điều chỉnh). Mốc ngày theo quy định ở `VatAllocationRules`.
- (251) Nhập Excel chứng từ kho: sửa cách lập ở `TradeImportEndpoints.ProcessAsync` (tệp Excel và danh sách Chờ mã hàng cùng dùng), không viết vòng lập thứ hai.
- (16/12) Tiền nộp từ `TaxDebtRules.NoAutoFrom` (01/07/2026) chưa ghi kỳ nằm ở `Result.Unassigned`, không trừ vào kỳ nào: ai đọc `Unpaid` để tính tiền còn phải chi phải trừ thêm
  `Unassigned`. Mã mới lập chứng từ nộp thuế phải ghi kỳ (`TaxAllocations.SaveAsync`).
- (243) Tiền nộp thuế: loại + kỳ ở `tax_payment_allocations` (không nằm trong `voucher_lines`). Đọc số đã nộp theo loại / kỳ qua `TaxAllocations.LoadAsync` (đã bỏ chứng từ bị huỷ); thuế nhà thầu = chứng từ `NT` trên 33311 / 3334, phần chưa nộp lấy `ContractorVatOutstandingAsync`. Loại thuế mới thêm vào `TaxPaymentEndpoints.Kinds`; khoá kỳ `TaxDebtRules.PeriodKey`.
- (242) Nhập kho khi báo hoàn thành (`company_settings.completion_receipt`, mặc định tắt): phiếu NK gắn `production_completions.receipt_voucher_id`, giá tạm tính ở `provisional_cost`. `RunVoucherIds("costing")` gồm cả các phiếu này — mọi chỗ tính dở dang 154 của tháng phải loại chúng. Tính giá thành sửa `trade_lines.unit_price` rồi `RebuildInTxAsync`, sau commit chạy `RecalcCostAsync` của tháng; huỷ thì `RestoreAsync`. Đường mới ghi / xoá `production_completions` phải gọi `CompletionReceipts.CreateAsync` / `DeleteCompletionAsync`.
- (111) Khi tuỳ chọn 242 tắt: lệnh sản xuất không tự nhập kho thành phẩm — thành phẩm nhập kho ở bước tính giá thành (lấy SL hoàn thành trong tháng); báo hoàn thành bị chặn ở tháng đã tính giá thành / khoá sổ; định mức chụp lúc lập lệnh (`production_order_materials`).
- (110) Giá thành theo khoản mục: `costing_elements` gắn `period_jobs` (cascade). Đầu kỳ theo tỷ lệ cuối kỳ lần tính trước gần nhất (không có → 621); cuối kỳ chia theo đúng thành phần của cách đánh giá dở dang; phân bước: bán thành phẩm vào 621. Mọi chỗ ghi `period_jobs` dùng `SaveRun` (trả id).
- (109) Hợp đồng: `vouchers.contract_id` / `orders.contract_id` kiểm bằng `ContractEndpoints.EnsureLinkAsync` (cùng đối tượng, đúng loại, hợp đồng đang thực hiện trừ liên kết cũ); hoá đơn theo đơn thuộc hợp đồng của đơn. Đã thu / còn nợ tính từ tuổi nợ (`DebtEndpoints.AgingAsync`) — không lưu số riêng; phiếu PT / PC / BC / BN gắn hợp đồng: phần chưa trừ vào hoá đơn (`Prepaid`) là ứng trước của hợp đồng.
- (115) Thuế nhà thầu `deduct_when = 'paid'`: chứng từ NT không có dòng 1331; khấu trừ bằng chứng từ NT riêng (`deduct_voucher_id`) theo chứng từ nộp thuế.
- (115) CP có `price_only` = giảm giá hàng mua: chi phí mua âm (đảo dấu khi tính), bút toán âm được `BuildPostings` đảo chiều. Dòng thuế ghi tay gồm cả chiều giảm (Có 133 / Nợ 33311) — kê âm.
- (114) TL có `price_only` = giảm giá hàng bán (TradeKind.SaleAllowance, không kho, Nợ 5213). Báo cáo cộng số lượng hàng bán (HD / TL) phải coi số lượng của TL `price_only` là 0.
- (113) TK kho của dòng hàng = `warehouses.inventory_account` nếu có, không thì TK kho của mặt hàng (`TradeLine.InvAcc`); mọi truy vấn đối chiếu kho – sổ cái phải join `warehouses` theo `warehouse_id` của tồn đầu kỳ / stock_entries. Kho TK riêng bắt buộc `companies.cost_by_warehouse`.
- (112) Thuế nhà thầu ngoại tệ: chứng từ NT theo loại tiền hợp đồng, `AmountVnd` từng dòng cố định (thuế tính trên VNĐ quy đổi); `contractor_taxes.amount` là VNĐ.
- (108) Thuế nhà thầu: chứng từ hệ thống `NT` ghi Có 33311 nhưng KHÔNG phải thuế đầu ra — mọi truy vấn thuế đầu ra từ dòng ghi tay (bảng kê / 01/GTGT, đối chiếu, giảm thuế) phải loại `NT`; Nợ 1331 của NT vẫn là đầu vào.

## Hợp nhất — lãi chưa thực hiện với công ty liên kết (11/12/2026, người dùng chốt)
- Chiều nhóm bán cho công ty liên kết: loại phần sở hữu × lãi TRƯỚC thuế + tài sản thuế hoãn lại theo thuế suất đơn vị bán (262 / B02 52).
- Chiều công ty liên kết bán cho nhóm: loại phần sở hữu × lãi SAU thuế (thuế suất công ty liên kết), không thuế hoãn lại. Gồm hàng tồn kho + TSCĐ.

## Sơ đồ quy trình (11/12/2026)
- `web/src/screens/ProcessFlow.tsx` → `FLOWS[phân hệ]` khai các bước bằng MÃ MÀN registry; thêm / đổi mã màn nhớ sửa sơ đồ (mã mất bị bỏ qua + cảnh báo
  console; `tests/live/ui/erp-132-shot.js` bắt cảnh báo đó). Màn sơ đồ: `<phân hệ>/flow`, sơ đồ tổng thể `overview/flow`.

## Kế toán
- Số dư tại ngày D = `opening_balances` (tại `companies.start_date`) + `ledger_entries` trước D.
  Không có bút toán chuyển số dư năm.
- Ghi sổ: mỗi dòng chứng từ → 2 dòng sổ cái (bên Nợ, bên Có). Nháp không vào sổ cái.
- Chỉ hạch toán vào TK chi tiết (không có TK con). TK `track_partner` bắt buộc đối tượng.
- Bảng cân đối phát sinh tách dư Nợ/Có theo từng đối tượng với TK theo dõi đối tượng, rồi cộng lên TK cha
  (`Domain/TrialBalance.cs`). Lưới web dùng `externalTotals` vì có dòng cha + con.

## Mua, bán, kho (đợt 2)
- "Đã lập hoá đơn" theo đơn hàng (người dùng chốt 15/12/2026) = chỉ hoá đơn / chứng từ mua đã ghi sổ; hoá đơn nháp hiện riêng (draft_invoiced_qty / draft_qty). Khi lập tiếp chứng từ từ đơn hoặc khoá dòng đơn vẫn trừ cả phần trên hoá đơn nháp để không lập trùng. "Đã giao" cũng chỉ chứng từ đã ghi sổ (người dùng 15/12), nháp ở draft_delivered_qty; Lập phiếu giao / hoá đơn bán trừ cả phần nháp.
- Hạn mức nợ (người dùng 15/12): kiểm cả khi tự ghi sổ sau duyệt (AutoPostAsync → EnforceInvoiceAsync, không tự duyệt vượt — vượt thì để nháp, trả post_error). Đơn mở (OpenOrdersAsync) = phần chưa có hoá đơn đã ghi sổ, coi chứng từ đang kiểm (invoicingVoucherId = excludeVoucherId) là đã lập để không cộng hai lần. Mọi đường mới làm hoá đơn bán thành đã ghi sổ phải gọi EnforceInvoiceAsync; mọi đường mở đơn bán (status open) phải gọi EnforceAsync với phần đơn chưa lập hoá đơn.
- Lập hoá đơn từ dữ liệu người dùng nhập (XML, màn mới…) dùng `TradeService.SaveCheckedInTxAsync` (kiểm tồn lô, serial), không dùng `SaveInTxAsync` trần; ghi sổ ngay thì bọc `ApprovalEndpoints.SaveWithAutoSubmitAsync`. Tự chọn lô bán: `LotStore.SellableAsync`.
- Chứng từ hàng hoá dùng chung bảng `vouchers` (loại HD/TL/MH/TM/NK/XK/CK, `Domain/Trade.cs`), dòng hàng ở
  `trade_lines`. Chỉ thao tác qua `/api/trade-vouchers` — `/api/vouchers` từ chối sửa/xoá/ghi sổ loại này.
- `TradeService.RebuildAsync` dựng lại từ dòng hàng: giá vốn → `voucher_lines` (cả nháp, là bút toán dự kiến)
  → khi ghi sổ thêm `stock_entries` + `ledger_entries`. Sửa/ghi sổ/tính giá đều đi qua hàm này.
- Giá vốn bình quân theo mặt hàng toàn đơn vị (mọi kho). Khi ghi sổ: bình quân tức thời đến ngày hạch toán;
  "Tính giá xuất kho": bình quân tháng = (đầu tháng + MH/NK − TM) / SL, áp cho HD/TL/XK/CK đã ghi sổ.
- Tồn không được âm theo từng kho ở bất kỳ ngày nào (`EnsureNoNegativeStock`, cộng theo ngày) — kiểm cả
  khi xoá/bỏ ghi sổ chứng từ nhập và khi sửa tồn đầu kỳ.
- TK mặc định theo loại hàng: kho 1561/152/155/153, doanh thu 5111/5112/5113, giá vốn 632; thuế 33311/1331;
  trả lại hàng bán Nợ 5212. Đợt 2 chỉ VND.
- Web: `screens/trade/*`; mở chứng từ hàng hoá từ sổ sách bằng `openTradeVoucher` (drill `{select}`),
  lập phiếu thu/chi từ hoá đơn bằng drill `{prefill}` vào `VoucherScreen`.

## Cuối kỳ, BCTC, thuế, tài sản (đợt 3)
- **Chứng từ hệ thống KH/PB/GT/KT/KC** (`VoucherTypeDef.System`):
  - Do `PeriodEndService` lập: ngày cuối tháng, ghi sổ ngay.
  - Mỗi (việc, tháng) một dòng `period_jobs`; chạy lại = xoá chứng từ cũ rồi lập lại.
  - `/vouchers` từ chối sửa/xoá/ghi sổ chúng; phiếu NK giá thành (`period_jobs.voucher2_id`) cũng bị
    `/trade-vouchers` từ chối.
- **Trạng thái "cần chạy lại"**: so "dấu vân tay" các dòng bút toán dự kiến (`detail.sig`), không so tổng tiền
  (kết chuyển thêm chi phí thì tổng không đổi). Lần chạy cũ chưa có sig thì so tổng.
- **Khấu hao/phân bổ luỹ kế** = `accumulated_opening` + `depreciation_lines`.
  - Đã chạy tháng sau thì không chạy lại/huỷ được tháng trước.
  - Đã trích thì không đổi loại / ngày bắt đầu / hao mòn trước, cũng không xoá được (nhập ngày ghi giảm).
- **BCTC** = mẫu chỉ tiêu + công thức (`Domain/FinancialReports.cs`): D/C/DP/CP số dư, PD/PC phát sinh (bỏ KC),
  CF/CFO dòng tiền theo TK đối ứng, `[mã]`.
  - Số dư B01 chỉ tách theo đối tượng ở TK `track_partner`, nếu không thì dòng sổ có đối tượng (3331, 511 của
    hoá đơn) và bút toán KT/KC không đối tượng sẽ lệch hai bên.
  - Mẫu chỉ tiêu theo bố cục TT200 phổ biến, chưa rà TT99.
- **Tờ khai GTGT**: thuế đầu vào kỳ trước chuyển sang = dư Nợ 133 trước kỳ; KT/KC không tính là phát sinh thuế.

## Dự án, ngân sách, CRM, lương (đợt 4a)
- **Dự án = `jobs`** (vụ việc). Lãi lỗ dự án đọc `ledger_entries.job_id`, bỏ KC: doanh thu `^(511|515|711)` Có − Nợ,
  chi phí `^(62|63|64|811)` Nợ − Có. Gắn dự án ở cả 621/622/627 lẫn 632 sẽ tính trùng chi phí.
- **Ngân sách**: `budget_lines.account` có thể là TK cấp trên — thực hiện cộng mọi TK bắt đầu bằng mã đó.
  Mỗi (đơn vị, năm) chỉ một bản `is_active`. `BudgetRules.Actual`: TK loại 5, 7 lấy Có − Nợ, còn lại Nợ − Có.
- **Lương → chứng từ LG** (hệ thống, `/vouchers` từ chối sửa): mỗi (đơn vị, năm, tháng) một `payroll_batches`;
  nhận lại = xoá chứng từ cũ (kỳ phải mở) rồi lập lại, khoá advisory. Bộ phận so khớp sau trim + upper.
  Thực lĩnh nếu gửi kèm phải = thu nhập − khấu trừ (lệch > 1đ bị từ chối).
- **HRM gửi lương**: `POST /api/integrations/payroll` không dùng phiên đăng nhập, header `X-Api-Key`
  (`ssk_` + 48 hex, lưu SHA-256, scope `payroll`); đơn vị lấy theo khoá. Thân như `POST /api/payroll/batches`.
- **CRM**: thẻ cơ hội gắn đơn đặt hàng qua drill `sales/orders` `{prefill:{partner_id, description, opportunity_id}}`
  → sau khi lưu đơn gọi `/crm/opportunities/{id}/link-order` (stage won). Không xoá cơ hội đã có đơn.
- **Excel**: `Infrastructure/Excel.cs` (ClosedXML cho đọc / mẫu nhập). Ghi chuỗi luôn dạng văn bản + `IncludeQuotePrefix` khi mở đầu
  `=+-@` (chống chèn công thức); `ReadTable` dò dòng tiêu đề trong 10 dòng đầu, so tên cột bỏ dấu.
  Web: `exportXlsx()` / `download()` / `upload()` trong `lib/api.ts`; DataGrid gửi dòng đang lọc.
  Từ 10/12: `Excel.Write` (kết xuất lưới) ghi theo luồng bằng `XlsxTableWriter` (zip + XmlWriter, chuỗi inline, không ClosedXML) — đổi bố cục bảng kết
  xuất thì sửa ở đó. `/export/xlsx` + `/export/pdf` đọc thân bằng `ExportBody` (MỘT JsonDocument, kiểm số dòng trước khi dựng danh sách; giới hạn
  thân sau giải nén 128 MB qua `RequestSizeLimitAttribute`) — KHÔNG gắn `XlsxRequest` tự động (mỗi ô thành một JsonDocument riêng, > 1 GB với 190 nghìn dòng).

## Hoá đơn điện tử, trợ lý AI (đợt 4b)
- **HĐĐT**: một bản còn hiệu lực / chứng từ HD (unique `where status <> 'cancelled'`); số = max + 1 theo (đơn vị, mẫu,
  ký hiệu) trong khoá advisory `7_428_500 + companyId`. Phát hành ghi `vouchers.invoice_series = mẫu + ký hiệu`,
  `invoice_no` 8 số, `invoice_date`; huỷ thì xoá 3 trường đó. Draft/lỗi: "huỷ" = xoá dòng.
  `EInvoiceService.EnsureVoucherEditable` chặn sửa / bỏ ghi sổ / xoá HD khi sent/issued/accepted; xoá còn bị chặn nếu
  đã từng có HĐĐT bị huỷ (giữ dấu vết số đã dùng).
- **Nhà cung cấp**: `IEInvoiceProvider` (Issue/GetStatus/Cancel). `sandbox` chỉ ở môi trường test: ký hiệu bắt đầu C
  → accepted + mã CQT giả, K → issued. Mật khẩu thật đọc từ biến môi trường có tên ở `einvoice_settings.secret_env`.
- **Trợ lý**: `AssistantService` — Messages API (không dùng Managed Agents vì công cụ đọc Postgres nội bộ).
  Model `claude-opus-5-5`, effort medium, beta `server-side-fallback-2026-07-01` + `fallbacks: default`.
  Khoá: `ANTHROPIC_API_KEY` hoặc `Assistant__ApiKey`; `Assistant__BaseUrl` chỉ để trỏ proxy / máy giả lập.
  `ai_messages.content` lưu NGUYÊN khối trả về (kể cả thinking có chữ ký) để gửi lại đúng; `display` là chữ hiển thị.
  Công cụ chạy trong giao dịch read-only + `statement_timeout` 15s, kết quả cắt 40k ký tự; sai tham số → `is_error`.
- Máy giả lập Messages API để thử không tốn tiền: script node nhỏ trả thinking + tool_use, kiểm chữ ký và tool_use_id
  ở lượt sau; chạy API với `Assistant__ApiKey=mock-key Assistant__BaseUrl=http://localhost:5199`.

## Kết xuất PDF
- `Infrastructure/Pdf.cs` (PDFsharp-MigraDoc **ghim [6.2.4]**: 6.5.0+ là AGPL-3.0 và tự kiểm giấy phép khi chạy —
  `PdfSharpLicenseException`). Font: `RobotoFontResolver` trả Roboto nhúng (`font.Roboto-*.ttf`) cho MỌI họ font;
  đặt một lần qua `Pdf.EnsureFonts()` (PDFsharp không cho đặt lại resolver).
- Khổ ngang: đặt `PageWidth/PageHeight` trực tiếp; `Orientation.Landscape` của MigraDoc chỉ gắn /Rotate.
- Ngày / số trong chữ PDF phải định dạng `CultureInfo.InvariantCulture` (máy dev đổi "/" thành "-").
- `POST /export/pdf` nhận cùng thân như Excel (đọc bằng `ExportBody`, ra `XlsxRequest`). Bản thể hiện HĐĐT đọc lại XML đã lưu, trạng thái lấy từ CSDL.
- Test đọc PDF bằng PdfPig `ContentOrderTextExtractor.GetText(page)` (page.Text dính dòng). Xem ảnh: pypdfium2 có sẵn.

## Máy dev
- Postgres riêng: `C:/temp/erp-pg`, cổng 55700, DB `erp_dev`, trust. API 5190, web 5180.

## Mua bán ngoại tệ (08/12/2026)
- Chứng từ hàng hoá: `vouchers.currency/exchange_rate`; `trade_lines.amount/vat_amount` là NGUYÊN TỆ, `net_vnd/vat_vnd` là VND
  quy đổi từng dòng (`TradeRules.Convert`); mọi báo cáo VND (bảng kê, thuế, lãi gộp, trợ lý) đọc net_vnd/vat_vnd. Chỉ HD/TL/MH/TM
  (`TradeTypes.AllowsForeignCurrency`). Giá kho/giá vốn chỉ VND.
- `Posting.AmountFc` = 0 với giá vốn, chi phí mua → khi ghi sổ dòng `amount = 0` trong chứng từ ngoại tệ có
  `ledger_entries.currency = 'VND'` (VoucherService). Đừng bỏ: bước đánh giá tỷ giá coi số dư nguyên tệ 0 mà VND ≠ 0 là
  chênh lệch đã thực hiện.
- Chi phí mua `trade_costs` (MH, CP) phân bổ bằng `TradeRules.AllocateCosts` vào `extra_cost`; giá nhập = net_vnd + extra_cost. `amount` / `vat_amount` luôn VND.
  Chứng từ CP ngoại tệ (081): `amount_fc` / `vat_amount_fc` = nguyên tệ (API nhận `amount` theo nguyên tệ), VND = nguyên tệ × tỷ giá; nguyên tệ của bút toán chia
  bằng `TradeRules.SplitFc`. Chi phí trên hoá đơn mua (kể cả hoá đơn ngoại tệ) vẫn nhập VND, `amount_fc` null.
- Việc cuối kỳ `fx` (chứng từ TG, VND): nhóm theo TK × đối tượng (nếu TK theo dõi đối tượng) × loại tiền; sau khi chạy gắn
  `ledger_entries.currency` theo nhóm (`TagLedgerCurrency`) để lần sau đọc đúng số dư VND đã điều chỉnh. Danh sách TK trong
  regex ở `PeriodEndService` (111/112/113/128/131/136/138/141/244/331/336/338/341/344).
- BCTC: chứng từ TG có đối ứng giả `#FX` (Movements) → B03 dòng 61 `CFA(#FX)`; B03I dòng 04 = −61, dòng 05 cộng lại `PC(515@#FX)`.

## Hoàn tất đợt 2 (08/12/2026)
- `trade_lines.source_line_id` một cột nhiều nghĩa: TL→dòng HD, TM→dòng MH, CP→dòng MH/NK, dòng xuất đích danh (HD/XK/TM)→lô
  (MH/NK/TL); `source_opening_id`→lô tồn đầu. Mọi sửa/xoá/bỏ ghi sổ chứng từ có dòng bị trỏ tới đều chặn (`EnsureNotReferenced`).
- FIFO: lớp = tồn đầu + dòng nhập MH/NK/TL theo (ngày, id); đã tiêu = SL xuất HD/XK/TM trước (ngày, id).
  Giá = `CumulativeValue(đã tiêu+SL) − CumulativeValue(đã tiêu)`. CK (FIFO) lấy giá đơn vị kế tiếp, không tính là tiêu hao.
- CP: dòng = bản sao dòng gốc, `stock_entries` chỉ giá trị (qty 0) = phần VÀO KHO; thuế chi phí lưu `voucher_lines.vat_rate/vat_base`
  → bảng kê qua truy vấn thuế ghi tay. Từ 010: `sold_qty` = SL dòng nguồn đã xuất trước CP (`SoldBefore`), `expensed_cost` = phần
  vào 632 (`TradeRules.ExpensedPart`); lô/lớp FIFO dùng `TradeRules.LotLayers(qty, value, [(sold_qty − returned_qty, value_in, returned_qty)])` — chi phí
  chỉ rải cho đơn vị sau phần đã xuất và trước phần cuối lô đã trả lại (073), nên tính lại lần bán trước KHÔNG đổi (đừng quay về cộng cả chi phí vào lớp:
  sẽ trùng với 632). `LateCosts` chỉ lấy CP trước chứng từ đang tính (ngày, id) — chứng từ trước CP không nhận chi phí.
  `sold_qty` chỉ phụ thuộc số lượng → Tính lại giá vốn dựng lại CP trước khi tính bình quân.
- TM: giá trị kho = đích danh / FIFO / giá dòng MH gốc (bình quân) / tiền hàng (bình quân không gốc); chênh lệch với NetVnd vào 632.
- Lô đích danh theo kho: view `lot_moves` (nhập lô + CK vào đã ghi sổ − CK ra − xuất có lô, kể cả nháp); `EnsureLotBalances`
  gọi sau lưu/xoá/ghi sổ/bỏ ghi sổ với lô của dòng cũ + mới. Giới hạn tổng lô (ValidateSources) vẫn giữ.
- Giá: `TradeRules.PickPrice` (riêng đối tượng > chung → min_qty lớn nhất ≤ SL → valid_from mới nhất → id lớn nhất).
- Minimal API bind query theo camelCase (`partnerId`, `itemId`, `voucherId`), KHÔNG phải snake_case như JSON body.

## Hoàn thiện kế toán (08/12/2026)
- **Khấu hao**: `PeriodEndRules.DepreciationForMonth` là nguồn duy nhất (KH/PB, bảng tính, ghi giảm). `prorate_by_day` false =
  trọn tháng như cũ (tính cả tháng bắt đầu, bỏ tháng ghi giảm); true = theo ngày (ghi giảm ngày D: tính đến D−1).
- **TS / GG** là chứng từ hệ thống, chỉ lập/huỷ qua `/assets/{id}/increase|disposal` (`AssetService`). Ghi giảm cần KH đủ các
  tháng trước và CHƯA có dòng khấu hao từ tháng ghi giảm; khấu hao những ngày của tháng ghi giảm tính sẵn trong chứng từ GG,
  chạy KH tháng đó sau sẽ ra đúng số (cùng hàm, cùng dữ liệu) → vì vậy khoá sửa số liệu khi đã có GG.
- **LN** (4212 → 4211): việc cuối kỳ `retained`, chỉ tháng 01, chứng từ ngày 01/01; status chỉ liệt kê ở tháng 01.
- **B03I**: `BD()` cần `FsData.Opening`; `CASHOTHER()` = phát sinh TK tiền không dòng CF nào nhận; dòng 16 = phần dư để 70 khớp sổ.
- **Thuế ghi tay**: `voucher_lines.vat_rate/vat_base` (VND) chỉ ở dòng `VoucherRules.IsVatLine`; dòng thiếu thuế suất vẫn tạm vào
  nhóm 10% của tờ khai.
- **Hoá đơn riêng của dòng thuế** (067): `voucher_lines.invoice_series/no/date/partner_name/tax_code` — chỉ ở dòng thuế
  (`VoucherRules.InvoiceOf`: có tên / MST thì phải có số; MST `IsTaxCode` 10 / 10-3 / 12 số). `VatRows` lấy theo dòng khi dòng có bất kỳ trường nào
  (tên + MST theo dòng khi có tên), không thì theo đầu chứng từ. Trùng hoá đơn (MST + số bỏ 0 đầu + ký hiệu, cùng phía; đầu vào so cả MH của NCC
  cùng MST) chặn ở `VoucherService.EnsureLineInvoicesUnique` (bỏ qua chứng từ đã có bút toán huỷ). Bút toán huỷ (`reversal_of`) kê âm dòng thuế
  của chứng từ gốc ở kỳ của nó. Giấy thanh toán tạm ứng: hoá đơn ghi ở dòng thuế (vế 141 vẫn theo nhân viên).
- **Trừ lương hoàn ứng → HRM**: `AdvanceEndpoints.PayrollDocsAsync` = dòng Nợ 334x / Có 141x của chứng từ KHÔNG phải hệ thống (bỏ LG / NS từ HRM để
  không vòng ngược), đã ghi sổ, chưa huỷ; `AdvancePayroll.Rows` gộp theo nhân viên × tháng; tệp `HrmWorkbook` đúng mẫu "gán khấu trừ" HRM
  (đầu cột dòng 3, dữ liệu từ dòng 4, KHÔNG có dòng tổng phía dưới, Từ / Đến ngày = đầu / cuối tháng — HRM upsert theo NV + mã khấu trừ + từ ngày nên
  xuất lại không cộng trùng). Mã NV HRM = mã đối tượng nhân viên ERP. API `GET /api/integrations/payroll-deductions` dùng `PayrollEndpoints.ApiKeyCompanyAsync`.

## Phần còn lại đợt 3 (08/12/2026)
- **Giá thành theo vụ việc**: `PeriodEndRules.CostPools` thuần; chi phí chung (job null hoặc vụ việc không tính) phân bổ với
  `GenLine.CreditJobSplit` — bên Có ghi `credit_job_id` (vụ việc gốc) để 62x về 0 theo từng vụ việc. `voucher_lines.credit_job_split`
  chỉ ảnh hưởng `WriteLedger`. `PlanCosting` dùng chung cho `/costing/preview` (giao dịch rollback, loại trừ chứng từ của lần chạy) và
  run; detail lưu `pools` + `products` gộp (màn cũ đọc được).
- **Đánh giá lại** (DL): áp dụng từ ngày 01 của tháng; yêu cầu KH đủ các tháng trước, chưa có dòng KH từ tháng đó.
  `AssetDepreciation` dùng lần đánh giá lại gần nhất ≤ tháng; luỹ kế trên sổ cộng `RevaluationAdjustment`. **Điều chuyển**:
  `AssignmentFor` — tháng trước lần điều chuyển dùng giá trị cũ. Chỉ huỷ lần gần nhất.
- **Dở dang đầu kỳ theo đối tượng (128)**: có dòng `wip_openings` nào thì số dư đầu kỳ TK 154 trong `opening_balances` bị BỎ QUA khi tính giá thành (dùng
  `wip_openings` theo job) — tổng phải khớp (màn đối chiếu báo lệch). Khoá sửa khi đã có `period_jobs` costing. Dự án cộng phần đầu kỳ vào dở dang / kết chuyển.
- **Đơn vị quy đổi (140)**: trade_lines / order_lines.quantity, unit_price luôn theo đơn vị cơ bản; uom_qty × uom_price là thành tiền khi có uom. API: dòng có `uom`
  thì `quantity` / `unit_price` gửi lên là theo đơn vị đó (ResolveUnitsAsync chuyển). Mọi chỗ dựng lại dòng từ bảng (tính lại giá…) phải truyền uom / uom_factor đã lưu.
- **Phiếu giao hàng (141)**: XK có `is_delivery` (TK đối ứng mặc định 157). Dòng HD có `delivery_line_id` không ghi `stock_entries`; giá vốn Có TK đối ứng của phiếu
  giao. `invoiced_qty` của đơn bỏ chứng từ `is_delivery`; `delivered_qty` = dòng có order_line_id mà `delivery_line_id is null` (phiếu giao + HD xuất thẳng).
  Truy vấn mới về "đã lập hoá đơn" phải loại `is_delivery`, về "đã xuất kho" phải loại dòng có `delivery_line_id`.
- **Đề nghị mua / báo giá NCC (142)**: `orders.kind` có SO, PO, QT, **PR**, **RQ** — truy vấn đơn hàng mới phải lọc kind (PR / RQ không phải đơn thật: không
  vào dự báo dòng tiền, hạn mức, gợi ý đặt hàng; chứng từ hàng chỉ gắn SO / PO). PR: partner là nhân viên. Liên kết: `request_id` / `request_line_id`
  (RQ, PO → PR), PO.`source_order_id` = RQ (mỗi RQ một PO). Đã đặt mua = dòng PO chưa huỷ theo `request_line_id`.
- **Doanh thu chưa thực hiện (143)**: nghiệp vụ cuối kỳ `deferred-revenue`, chứng từ hệ thống loại **DT** (thêm vào `VoucherTypes`, System = true). Số tháng
  = luỹ kế theo lịch − đã phân bổ (allocated_before + `deferred_revenue_lines` các tháng trước) — không lưu "đã chạy tháng nào", nên chạy lại / bỏ sót tự đúng.
  Loại chứng từ hệ thống mới phải thêm vào danh sách loại tự lập trong hàm SQL dấu tỷ giá ghi sổ nếu có thể là ngoại tệ (DT luôn VND — không cần).
- **Serial (144)**: tình trạng serial suy từ `trade_line_serials` của chứng từ ĐÃ GHI SỔ + `opening_serials` (không có cột trạng thái) — mọi đường lưu / ghi sổ /
  bỏ ghi sổ / xoá chứng từ hàng phải gọi `SerialStore.EnsureAsync` (cũ ∪ mới) như `EnsureLotBalances`. `TradeLineInput.Serials`; đường nào dựng lại input từ
  bảng rồi lưu qua SaveCoreAsync phải mang serial theo (tính lại giá chỉ dùng RebuildAsync — không xoá dòng nên không mất serial). Chứng từ lập qua
  `SaveInTxAsync` không tự kiểm serial — ghi serial nếu input có; người gọi phải `SerialStore.EnsureAsync(vid)` sau SaveInTxAsync: nhập Excel chứng từ hàng,
  thực hiện lệnh lắp ráp / tháo dỡ (phiếu xuất + phiếu nhập), nhập kho thành phẩm Tính giá thành (153 — đường mới lập chứng từ hàng có hàng serial phải làm
  tương tự). Serial đầu kỳ ghi qua `SerialStore.SetOpeningAsync`. Lệnh lắp ráp lưu serial ở `assembly_orders.serials` / `assembly_order_lines.serials`
  (varchar[] — Dapper không khớp mảng với hàm dựng record: đọc `array_to_string(serials, chr(10))` rồi tách); tính giá thành lưu serial trong
  `period_jobs.detail`. Tính lại giá thành: xoá NK cũ với `DeleteInTxAsync(checkSerials: false)` rồi `EnsureAsync(NK mới, serial NK cũ)` — serial đã bán sau
  vẫn hợp lệ nếu lượt mới ghi lại. Cùng một ngày serial nhập tính trước xuất (`SerialRules.Walk`).
- **Đối chiếu hoá đơn mua (154)**: `InvoiceMatchStore.RefreshAsync` chạy cuối `TradeService.SaveCoreAsync` (mọi đường lưu, cả Excel / SaveInTxAsync) và khi
  ghi sổ (`SetPostedAsync`) — luỹ kế chỉ tính hoá đơn MH khác đã ghi sổ. "Bị chặn" = `match_issues` có, `payment_released_at` null, đã ghi sổ
  (`InvoiceMatchStore.BlockedSql`). Chặn ở `DebtSettlementEndpoints.SaveItemsAsync` (mọi đường đối trừ / phiếu thu chi từ hoá đơn / trả tiền hàng loạt) và
  `SuggestAsync` bỏ qua; `WsInvoice.BlockedReason`, open-invoices / due-invoices trả `blocked_reason`. Đường trả tiền theo hoá đơn mới phải đi qua SaveItemsAsync.
  Nội dung lệch không đổi khi lưu lại → giữ gỡ chặn; đổi → gỡ chặn hết hiệu lực. Bật / tắt không tính lại hoá đơn cũ. Quyền `payment.release`.
- **Đánh giá nhà cung cấp (155)**: điểm tính lại mỗi lần từ chứng từ (không lưu tạm); `supplier_evaluations` chỉ là ảnh chụp khi bấm "Lưu kết quả kỳ"
  (duy nhất NCC × kỳ, lưu lại thay điểm giữ ghi chú; NCC không có tiêu chí nào có số liệu thì không lưu). Ngày giao lấy `orders.delivery_date` (đầu đơn).
  Hạng gần nhất cho màn khác: `SupplierEvaluationEndpoints.LatestAsync` (theo `period_to` mới nhất). Công thức ở `Domain/SupplierScore`.
- **Kiểm tra chất lượng khi nhập (158)**: hàng chờ kiểm / không đạt vẫn ghi vào kho (`stock_entries`), khoá bằng view `qc_hold_moves` (số khoá theo ngày,
  mức kho — không khoá riêng vị trí). **Mọi kiểm tra xuất kho mới phải trừ số khoá**: âm kho theo ngày (`TradeService.EnsureNoNegativeStock`), lô đích danh
  (`EnsureLotBalances`), serial (`QcStore.EnsureSerialsAsync` gọi từ `SerialStore.EnsureAsync`), ATP / MRP (`qc_pending_available`). Phiếu kiểm khoá theo
  (voucher_id, line_no) — dòng hàng lập lại khi sửa; `QcStore.SyncAsync` chạy trong `RebuildAsync` khi không phải tính lại (và ở lắp ráp, Tính giá thành với
  `DetachAsync` / `ReattachAsync`). Phiếu nhập có phiếu kiểm đã kết luận bị khoá (`EnsureReceiptFreeAsync`); chứng từ do xử lý lập chỉ huỷ bằng huỷ xử lý
  (`EnsureNotDispositionAsync`). Chứng từ xử lý ghi sổ ở ngày xử lý, dòng xử lý ghi trước để số khoá giảm cùng lúc với tồn. CP giảm giá nhận có điều kiện:
  `SoldQty = 0` — cả số giảm vào giá trị tồn của dòng nhập.
- **Truy xuất lô, thu hồi (159)**: `items.track_lot` tách khỏi cách tính giá — `ItemInfo.NeedsLot` (= đích danh hoặc theo dõi lô) là điều kiện phải chọn
  lô khi xuất (mọi chỗ trước kiểm `cost_method = 'specific'` để đòi lô nay kiểm `NeedsLot` / `track_lot`); giá xuất vẫn theo cách tính (FIFO + theo dõi lô: TM
  tính qua hàng đợi, không theo giá lô). Lô = dòng nhập MH/NK/TL hoặc dòng tồn đầu kỳ; số lô trống ở dòng nhập / lần hoàn thành / lắp ráp / tồn đầu kỳ tự sinh
  `LotStore.NextLotNoAsync` (mẫu ở `company_settings.lot_no_*`, bộ đếm `lot_no_counters`); nhập Excel tồn đầu kỳ bắt buộc ghi số lô (không tự sinh để nhập lại
  ghép đúng). Lô thành phẩm theo lần báo hoàn thành: `production_completions.lot_no / expiry_date`, Tính giá thành nhận `CostingProduct.CompletionId` → dòng
  NK có `trade_lines.completion_id` (phải đúng mặt hàng, số lượng, tháng của lần hoàn thành). Đồ thị lô chỉ trên chứng từ đã ghi sổ (`DbLotGraph`); XK "vào
  sản xuất" = có `production_order_id` hoặc **`vouchers.header_account` 621 / 154** (TK Nợ của XK ở đầu phiếu, `trade_lines.account` là TK kho). Hồ sơ thu hồi
  lưu lô theo (mặt hàng, số lô) — không có số lô thì (voucher_id, line_no) / opening_id; view `lot_recall_blocked` (hồ sơ mở + chặn lô + lô trong phạm vi).
  **Mọi đường xuất mới (bán / giao / đưa vào sản xuất) phải gọi `LotStore.EnsureNotRecalledAsync`** (đang gọi trong `RebuildAsync` và lắp ráp); ATP / MRP trừ
  tồn lô bị chặn. Chứng từ nhập của lô và chứng từ bán đã chụp vào hồ sơ mở bị khoá (`LotStore.EnsureReceiptFreeAsync` trong `EnsureNotReferenced`).
- **Bảo trì thiết bị (160)**: chi phí lệnh = sổ cái của chứng từ `vouchers.maintenance_order_id` đã ghi sổ trên **TK tập hợp** (thường xuyên:
  `maintenance_orders.expense_account`; sửa chữa lớn / nâng cấp: `wip_account` chụp từ tuỳ chọn lúc lập lệnh) + `maintenance_order_costs`; chốt vào
  `actual_cost` lúc hoàn thành. Gắn lệnh qua `MaintenanceStore.LinkAsync` (gọi sau khi lưu dòng ở `TradeService.SaveCoreAsync` / `VoucherService.SaveAsync`;
  XK / NK kiểm `vouchers.header_account`, MH `trade_lines.account`, PC / BN / PK `voucher_lines.debit_account`). Phiếu hoàn thành (`completion_voucher_id`,
  PK) và chứng từ gắn lệnh đã hoàn thành khoá bằng `MaintenanceStore.EnsureVoucherFreeAsync` (trong `TradeService.EnsureNotPeriodEnd`, `VoucherService.EnsureNotAssemblyCost`).
  Nâng cấp = dòng `asset_revaluations` có `maintenance_order_id` (hao mòn giữ nguyên) — huỷ đánh giá lại chung bị chặn; CCDC trả trước do lệnh lập có
  `fixed_assets.maintenance_order_id` — không sửa giá trị / TK / kỳ ở danh mục, không huỷ ghi tăng riêng. Tính lại giá xuất kho có thể đổi giá trị XK gắn
  lệnh đã hoàn thành → việc cần làm "maintenance-drift" (huỷ hoàn thành rồi hoàn thành lại). Kế hoạch theo chỉ số: mốc = `completed_meter` của lần hoàn
  thành gần nhất (bắt buộc nhập), chưa có thì `start_meter`.
- **Danh mục khoá sổ (163)**: việc gắn kèm `link_type` 'job' (mã `PeriodEndService.Jobs`) / 'check' (mã `CloseChecklist.CheckLinks` = mã mục của
  `PeriodCloseCheck`); mức = mức xấu nhất của mục kiểm tra cùng mã ("job-" + mã với nghiệp vụ). Đồng bộ (`CloseChecklistEndpoints.SyncAsync`) chạy khi mở /
  cập nhật danh mục và khi khoá sổ — không chạy trong Việc cần làm (nặng). Quy tắc: đạt (ok) + việc trước xong → hoàn thành (có người duyệt → chờ duyệt,
  `auto`); hoàn thành mà mục thành mức cao, hoặc do hệ thống hoàn thành mà nay chưa đạt → mở lại; việc đã xong quay về chưa xong thì các việc sau đã hoàn
  thành / chờ duyệt mở lại theo. Hoàn thành tay khi mục gắn kèm warn / info phải có giải trình; high thì không. Kỳ đã khoá: mọi sửa / thao tác / tệp bị chặn.
  Thêm mục kiểm tra mới vào PeriodCloseCheck mà muốn gắn vào việc thì thêm vào `CloseChecklist.CheckLinks`. So trùng tên làm ở ứng dụng (CSDL `lower()` không
  hạ chữ có dấu).
- **Công đoạn sản xuất (162)**: lệnh sản xuất chụp `routing_operations` vào `production_order_operations` theo dòng thành phẩm khi lập / sửa
  (`RoutingStore.SnapshotAsync`), lập lịch lùi từ `due_date` với năng lực vô hạn (`Routing.Schedule`; không kịp → tiến từ ngày lệnh, `late`); `manual_dates`
  giữ ngày tay trừ khi lập lại lịch có reset. Dòng có công đoạn chỉ báo hoàn thành qua báo cáo công đoạn cuối (`ProductionOrderEndpoints.InsertCompletionAsync`,
  `production_operation_reports.completion_id`). Tải = giờ còn lại (`Routing.Remaining`) rải tỷ lệ theo năng lực ngày trên start..end tính từ ngày mốc
  (ngày đầu bảng; công đoạn kết thúc trước mốc dồn vào mốc = quá hạn) — chi tiết ô phải truyền `anchor` = ngày đầu bảng để khớp. MRP: ngày phát lệnh hàng
  tự làm lấy từ `RoutingStore.MrpReleaseAsync` (không có quy trình → `LeadTimeDays`). Giá thành: tiêu thức `labor-hours` / `machine-hours` / `hours` (622 theo
  giờ công, còn lại theo giờ máy) lấy giờ báo cáo công đoạn trong tháng theo `job_id` của lệnh.
- **Gia công ngoài (161)**: NVL ở bên gia công là tồn thật của kho `warehouses.is_subcontract` (bắt buộc `partner_id` là NCC). Mọi chứng từ do lệnh lập có
  `vouchers.subcontract_order_id` và chỉ sửa / xoá qua màn lệnh (`SubcontractEndpoints.EnsureVoucherFreeAsync` trong `TradeService.EnsureNotPeriodEnd`,
  `VoucherService.EnsureNotAssemblyCost`). Lần nhận lập theo thứ tự XK tiêu hao (đầu phiếu Nợ `wip_account`) → MH phí (InvoiceLater, dòng TK `wip_account`)
  → PK chi phí khác → NK (đầu phiếu Có `wip_account`); `subcontract_receipt_lines.line_no` = dòng NK, `subcontract_receipt_materials.line_no` = dòng XK.
  Giá trị NK do `SubcontractEndpoints.SyncAsync` tính lại trong vòng tính lại giá cùng lắp ráp (`TradeService`, tối đa 3 lượt) — thêm đường sinh giá nào
  vào thành phẩm gia công thì phải đưa vào SyncAsync. `PeriodEndService.CostEntries` bỏ chứng từ có `subcontract_order_id` (154 gia công không vào giá thành
  sản xuất). Truy xuất lô: kind "subcontract" nằm trong `Lots.MakeKinds`; các nhánh 'job' của `LotStore` loại chứng từ gia công.
- **Chiết khấu thương mại theo doanh số (157)**: căn cứ tính lại mỗi lần từ chứng từ (`RebateEndpoints.BasisAsync`): bên bán HD theo ngày chứng từ, bên mua
  MH (chỉ hàng tồn kho) theo ngày hoá đơn NCC; chứng từ có `rebate_settlement_id` luôn bị loại. Trừ trả lại / giảm giá theo ngày phát sinh trong kỳ (cả của
  hoá đơn kỳ trước). Quyết toán chụp căn cứ + bảng kê (`rebate_settlement_lines`), hoá đơn phát sinh sau trong kỳ không tự tính lại (bảng kê báo lệch).
  Chứng từ do quyết toán lập chỉ huỷ bằng huỷ quyết toán (`TradeService.EnsureNotPeriodEnd`); hoá đơn trong bảng kê bị khoá (`EnsureNotReferenced`). TL chỉ
  giảm giá ghi Nợ `vouchers.allowance_account` (trống = 5213); CP chỉ giảm giá của quyết toán phân bổ theo `rebate_settlement_lines` (không theo giá trị nhập).
  Trích trước luỹ kế theo tháng (`rebate-accrual`, chứng từ CT, chặn chạy lại khi có tháng sau / kỳ đã quyết toán); hoàn nhập (HT) theo từng cặp TK đã trích.
  Không có TK / tỷ lệ mặc định nào trong code — TK do đơn vị chọn ở tuỳ chọn, bậc / mức theo thoả thuận.
- **Khả năng đáp ứng (156)**: hai mức — cả đơn vị, và riêng kho xuất ghi trên dòng đơn; luồng hàng chưa ghi kho chỉ tính ở mức cả đơn vị; không lưu gì, tính mỗi lần (`AvailabilityEndpoints.LoadAsync` + `Domain/Atp`). Nguồn / nhu cầu như MRP nhưng không gồm dự
  báo, đề nghị mua; lệnh sản xuất qua `MrpEndpoints.ProductionFlowsAsync` (dùng chung — sửa cách tính lệnh sản xuất ở đó). Toàn đơn vị, không theo kho;
  ngày = ngày giao đầu đơn (trống = ngày đặt). Đơn mới kiểm kiểu "không lấy hàng đã hứa" (`Atp.Check`); đơn đã có / màn phân bổ dùng `Atp.Allocate`
  (đến hạn trước giao trước, cùng ngày đơn đặt trước) — hai cách khác nhau có chủ ý để mở lại đơn đang đủ không bị báo thiếu.
- **Hoa hồng (145)**: số cần hạch toán = được hưởng (tính lại mỗi lần từ chứng từ hiện tại) − đã hạch toán (`commission_posted_lines` theo hoá đơn × NV) — không có
  trạng thái "đã tính"; huỷ chỉ lần hạch toán gần nhất. Đổi cách ghi nhận giữa các lần (khi xuất hoá đơn / theo tiền thu) vẫn đúng vì chỉ hạch toán phần chênh.
- **Phiếu dịch vụ (146)**: bảng vẫn tên `warranty_claims` (API `/warranty-claims`, màn `sales/warranty`) — đã mở rộng thành phiếu dịch vụ; `coverage` tính lại mỗi lần lưu
  (không tự cập nhật khi hợp đồng / bảo hành đổi sau đó). Kỳ bảo trì không lưu: suy từ hợp đồng (`ServiceContractRules.Visits`) + phiếu có `planned_date`.
  Lọc `status=open|overdue` của `/warranty-claims` bỏ qua khoảng ngày (open = chưa done / returned / rejected; overdue = open + `due_date` < hôm nay). Việc cần làm
  "service-visits" gọi `ServiceContractEndpoints.ScheduleAsync` (internal) — đổi chữ ký hàm thì sửa cả TodoEndpoints.
- **Phí hợp đồng dịch vụ qua 3387 (152)**: hợp đồng có `revenue_account` ⇔ có đúng một `deferred_revenues` (`service_contract_id`, mã `DV-<số HĐ>`) — lưu hợp đồng
  đồng bộ khoản qua `DeferredRevenueEndpoints.SaveInTxAsync` (cùng giao dịch); khoản này KHÔNG sửa / xoá ở danh mục doanh thu chưa thực hiện (409). Xoá hợp đồng
  phải xoá khoản trước (FK không cascade). Chứng từ thu phí chỉ để làm chứng từ gốc — không kiểm số tiền bằng phí.
- **Vị trí trong kho (148)**: tồn theo vị trí CHỈ là số lượng, suy từ luồng: `stock_entries.bin_id` + tồn đầu kỳ (`item_openings`, coi là "chưa xếp vị trí") +
  `bin_move_lines` (từ −, đến +) — xem `BinEndpoints.FlowSql`. Kiểm không âm từng vị trí nằm trong `TradeService.EnsureNoNegativeStock` (mọi đường lưu / xoá chứng từ
  hàng đều đi qua); "chưa xếp vị trí" KHÔNG bị kiểm (có thể âm nếu xuất không ghi vị trí khi hàng đã xếp hết lên kệ) — chỉ phiếu điều chuyển lấy từ đó mới kiểm tại ngày.
  `require_bin` chỉ chặn ở `TradeEndpoints` POST/PUT và nhập chứng từ từ Excel (`enforceBins` — người dùng tự ghi), không chặn chứng từ phần mềm tự lập
  (`SaveInTxAsync` mặc định); thực hiện lệnh lắp ráp / tháo dỡ cũng `enforceBins: true` (người dùng chọn vị trí trên lệnh), nhập thành phẩm tính giá thành
  thì không. Web: màn khác TradeEditor cần ô vị trí dùng `useBinStock` (`lib/binStock.ts`).
  Sức chứa (151): kiểm trong `EnsureBinBalancesAsync` (vị trí `capacity_block`), chỉ từ ngày sớm nhất giao dịch hiện tại ghi vào vị trí (`xmin` =
  `txid_current() % 2^32`); nghiệp vụ ghi nhận thực tế (kiểm kê) gọi `BinEndpoints.SkipCapacityCheckAsync` trước khi lập phiếu. Nhập Excel "xếp hàng vào vị trí" = phiếu điều chuyển từ "chưa xếp vị trí" (mỗi kho × ngày một phiếu). Thêm nơi ghi `stock_entries` mới thì
  truyền vị trí qua `InsertStock(..., binId)`.
- **Kiểm kê theo vị trí (149)**: tồn sổ sách dòng = số lượng theo vị trí, giá trị kho chia theo tỷ lệ số lượng (giá trị không theo vị trí). Xử lý chênh lệch qua
  `BinCount.Reconcile` theo từng mặt hàng: thừa / thiếu giữa các vị trí → `bin_moves` (lưu `stocktakes.bin_move_id`), phần ròng → NK / XK có `BinId`. Giá trị thừa /
  thiếu (danh sách, màn) tính theo chênh lệch ròng của mặt hàng. Biên bản không theo vị trí giữ nguyên hành vi cũ (bin_id null).
- **Quyền theo phiên**: claim `perm` / `adm` lấy từ CSDL qua `SessionGuard.CheckAsync` (giữ 15 giây), không tin quyền trong token; chỗ nào đổi vai trò / quyền phải gọi `InvalidateAll()`.
- **Phân hệ bật / tắt theo đơn vị (262)**: màn mới, nhóm API ghi mới của một phân hệ phải khai vào `Domain/AppModules.cs` (`AppModulesTests` kiểm mã màn, đường dẫn có thật). Phân hệ làm thêm khai mục mới, kèm câu kiểm số liệu; ô nhập, nút của phân hệ đặt ở màn khác thì bọc `moduleOn(...)` / `module:` trên ô. Đường ghi không đi qua API của phân hệ (agent, HRM, hoạch định) gọi `ModuleEndpoints.EnsureOnAsync`. Màn không khai = phần lõi, luôn bật.
- **Phân hệ lớn Kế toán / DMS / WMS / MES (319)**: chỉ lọc menu, không thay quyền hay bật / tắt. Màn mới của DMS, WMS, MES khai ở `web/src/screens/suites.ts` (`OWN` = chỉ thuộc phân hệ đó, `SHARED` = dùng chung với Kế toán); không khai thì thuộc Kế toán. Đơn vị sửa thì lưu phần khác mặc định ở `companies.screen_suites`. `AppSuitesTests` kiểm mã màn và danh sách phân hệ hai phía. Tệp màn hình do registry nạp không được dùng `SCREENS` ở cấp tệp (import vòng → trang trắng, tsc không báo).
- **Vật tư của lệnh sản xuất (265)**: cần đã xuất / còn phải xuất / vượt định mức thì gọi `ProductionOrderEndpoints.LoadMaterialsAsync` (đã quy đổi vật tư thay, hao cố định), không tự cộng phiếu xuất.
- **Có 154 không phải lúc nào cũng là thành phẩm (266)**: báo cáo đọc Có 154 để tính thành phẩm hoàn thành phải loại thu hồi bằng `PeriodEndService.RecoverySql` (bí danh sổ cái `e`). Vật tư vượt mức đã ghi nằm ở `costing_excess`, chứng từ ở `period_jobs.voucher3_id`.
- **Định mức hải quan (264)**: công thức theo hướng dẫn mẫu 27 Thông tư 121/2025/TT-BTC, tính luỹ kế từ đầu lệnh tới hết kỳ. Bản chốt đọc từ `snapshot`, không tính lại.
- **Định mức (263)**: cần định mức thì đọc `BomStore.DefaultAsync` hoặc view `bom_norms` với điều kiện ngày (`BomStore.At`), không đọc thẳng `bom_lines`. Không sửa bản đã lưu: đổi là thêm bản mới, bản bị thay thành `replaced`. Bộ mặc định theo ngày ở `bom_defaults`, không sửa lùi để số liệu kỳ trước không đổi. Lệnh sản xuất chụp định mức qua `SnapshotBomAsync`.
- **Agent lập chứng từ (261)**: agent mới lập chứng từ thì gọi `AgentVouchers.RecordAsync` ngay sau khi lưu để đo được tỷ lệ phải sửa.
- **MRP (147)**: kết quả lưu ảnh chụp (`mrp_runs.result` JSON) — không tự cập nhật khi chứng từ đổi; lệnh dự kiến "đã lập" chỉ theo `order_id` /
  `production_order_id` (FK set null). Tồn an toàn = `items.min_stock` (tuỳ chọn khi chạy). Định mức lấy theo ngày bắt đầu của lệnh dự kiến (263). Còn phải giao / nhận
  của đơn chỉ tính chứng từ ĐÃ GHI SỔ (khác màn đơn hàng — tính cả nháp). Thành phẩm báo hoàn thành coi là "chưa nhập kho" nếu tháng hoàn thành sau tháng tính giá
  thành gần nhất (chưa tính lần nào: tháng ngày tính và tháng trước). Nguồn mới của MRP (vd đơn sản xuất ngoài…) thêm ở `MrpEndpoints.ComputeAsync`,
  điền `MrpFlow.Warehouse`: chạy theo kho chỉ giữ luồng ghi đúng kho, luồng trống kho chỉ thuộc lần chạy mọi kho và phải nêu ở cảnh báo.
- **Thông tin hỗ trợ (136)**: `support_settings` một dòng dùng chung mọi đơn vị (không có company_id); GET công khai (trang đăng nhập), PUT chỉ `is_admin`.
  Mặc định (137, 138): 1900 6868 (8h–17h30, T2–T6), https://huongdan.scarletsails.vn. Test live lưu rồi khôi phục giá trị đang có (không ghi đè số thật).
- **Footer / phiên bản web**: số phiên bản lấy từ `web/package.json` qua `define` của Vite (`__APP_VERSION__`, khai báo ở `src/globals.d.ts`) — tăng version trong
  package.json khi phát hành. `/api/ping` không cần đăng nhập, chỉ trả trạng thái + giờ máy chủ (không thêm thông tin đơn vị vào đây).
- **B01 vay dài hạn [338]**: không có TK riêng — khi lập B01 phần dài hạn của số dư 341x (theo khế ước đi vay: gốc đến hạn sau 12 tháng) được chuyển sang TK tạm
  "L" + TK (`FinancialReports.LongTermLoanPrefix`) để `C(L341)` nhận; BalancesAt / B03 / thuyết minh không tách. Vay không gắn khế ước = ngắn hạn.
- **Ký hiệu hoá đơn (130)**: `einvoice_series` là nguồn mẫu số / ký hiệu mặc định (`Settings()` đọc ký hiệu mặc định trước, `einvoice_settings.template_code/serial`
  chỉ là bản sao đồng bộ). Hoá đơn lưu ký hiệu dạng chữ — không khoá ngoại; bản nháp giữ ký hiệu đã chọn khi lập lại; số hoá đơn tăng riêng theo (mẫu số, ký hiệu).
- **Đơn hàng là đối tượng tập hợp chi phí (129)**: `orders.job_id` chỉ cho SO, một vụ việc ↔ tối đa một đơn. `TradeService` điền vụ việc của đơn cho dòng chứng từ
  lập theo đơn (`order_id`) còn trống vụ việc — dòng đã ghi vụ việc khác giữ nguyên. Bỏ gắn không sửa chứng từ đã ghi. Chi phí đã tập hợp theo đơn
  (`OrderCosting.Summarize`) = dở dang (đầu kỳ khai báo + 154/62x) + Có 154 đối ứng ngoài 154/62x; bỏ chứng từ KC. Gợi ý phương pháp: `CostingAdvisor` (thuần, có test).
- **NCC có rủi ro (127)**: so MST bằng `erp_tax_match` (SQL) / `RiskyTaxpayers.Matches` (C#) — mục 10 số khớp cả chi nhánh 10 số-3 số; mục có -xxx chỉ khớp đúng.
  Chỉ mục `is_active` được dùng để cảnh báo; hoá đơn "sau ngày thông báo" = ngày hoá đơn ≥ effective_date (trống = mọi hoá đơn). Danh sách theo từng đơn vị.
- **Khai thuế (126)**: tờ khai là ẢNH CHỤP số liệu (values jsonb) — đã nộp thì không cập nhật, chỉ lập bổ sung (version + 1) khi lần sau cùng đã nộp; tối đa
  một bản nháp mỗi kỳ. [22] tờ khai GTGT (cả màn tức thời `FinancialEndpoints.VatReturnDataEx`) lấy [43] tờ khai đã nộp của kỳ kết thúc ngày from − 1.
- **Lương chi tiết nhân viên (125)**: chấm công / tính lương vẫn ở HRM. Bảng lương có `employees` thì bảng bộ phận LUÔN cộng từ chi tiết (gửi kèm
  `lines` phải khớp); hạch toán lại tháng không kèm chi tiết = mất chi tiết tháng đó (báo cáo báo `months_without_detail`). Tờ khai TNCN: một người đếm
  một lần trong kỳ, loại cư trú theo tháng gần nhất; MST / CCCD lấy giá trị gần nhất có.
- **Chuyển TSCĐ thuê tài chính (124)**: `asset_conversions` giữ TK cũ / mới theo tháng; khấu hao tháng trước tháng chuyển ghi Có TK hao mòn cũ
  (`DepreciationAmounts` tra `AssetService.Conversions`). Giá mua lại = dòng `asset_revaluations` có `conversion_id` (không voucher riêng — chung chứng từ TS chuyển).
- **Hoá đơn điện tử gộp (123)**: `einvoices.voucher_id` = chứng từ chính, chứng từ gộp thêm ở `einvoice_vouchers`. Truy vấn "hoá đơn của chứng từ" phải gồm
  `voucher_id = v or id in (select einvoice_id from einvoice_vouchers where voucher_id = v)`; `EInvoiceService.Extras` lấy danh sách. Số hoá đơn ghi lên mọi chứng từ.
- **CCDC theo số lượng (122)**: một phần số lượng không theo dõi chung một bản ghi mà **tách** bản ghi mới (`split_from_id`, `split_date`). Sau tháng bắt đầu, tách =
  hai dòng `asset_revaluations` (`split_asset_id` = CCDC tách) cùng tháng tách, cùng số kỳ còn lại; CCDC tách bắt đầu từ ngày 01 tháng tách, `accumulated_opening` =
  phần đã phân bổ. Tháng bắt đầu: chia thẳng `original_cost` / `accumulated_opening`, không dòng đánh giá lại. Dòng đánh giá lại cùng tháng xếp theo id (mọi truy vấn
  `order by month, id`). Báo cáo theo ngày (S22) dùng `voucher_date` (ngày tách) của dòng tách; trước ngày tách số lượng / giá trị phần tách thuộc CCDC gốc.
- **B09**: `FinancialNotes.TextParts` (I–IV trước bảng, VI sau), nội dung lưu `fs_note_texts` theo năm của Đến ngày, trống = gợi ý.
  Mục 8 = `EquityChanges` (cột theo `EquityColumns`, 411 không chi tiết vào cột vốn góp; chuyển trong cùng cột không tính).
  `FinancialNotesExport` Excel/PDF; PDF bảng > 4 cột in khổ ngang.
- **XML 01/GTGT**: `VatReturnXml` — bố cục HSoThueDTu/ctNN theo trí nhớ, CHƯA đối chiếu XSD; chỉ tháng/quý trọn vẹn, cần MST.
- **Phân bước** (mode "step"): `CostPools(..., steps: true)` — bước i (không phải cuối) có `TransferOut = Total`, sinh dòng
  `154/154` (JobId = bước sau, CreditJobId = bước này, split). `VoucherRules.NormalizeLines` cho TK Nợ = TK Có chỉ khi
  `CreditJobSplit && JobId != CreditJobId`. Tổng giá thành của lần chạy = Σ(Total − TransferOut).
- **B09 năm trước**: `NoteInput.PrevStart/PrevEnd`; endpoint chỉ truyền khi `from − 1 năm ≥ companies.start_date`.

## Làm tiếp 08/12/2026 (kho theo kho, email, HĐĐT thay thế/điều chỉnh, in PDF, triển khai)
- **Giá theo kho**: `TradeService.CostByWarehouse` đọc `companies.cost_by_warehouse`; khoá tính giá `(item, wh)` (tính chung: `(item, 0)`).
  `fixedAvg` của tính lại tháng là `Dictionary<(Item, Wh), decimal>`; theo kho dùng `MonthlyAverageByWarehouse` (CK đến tính theo giá kho đi, lặp).
  FIFO theo kho: lớp gồm CK đến kho đó, tiêu hao gồm CK đi. TM có dòng gốc (FIFO) không nằm trong tiêu hao hàng đợi
  (`FifoConsumedBefore` loại), lô gốc bị `DropTail` phần đã trả. CP vào dòng FIFO đã trả lại một phần: `sold_qty` gồm cả phần trả (vào 632),
  `returned_qty` ghi phần trả để LotLayers bỏ đoạn cuối lô (073).
  Số còn trả lại được theo dòng gốc (FIFO / đích danh) chỉ tính ở `TradeService.ReturnableAsync` / `FifoLotState` — dùng chung cho màn chọn
  (`source-lines?type=TM&date=` trả `available`) và lúc lưu (`FifoReturnCost`); đổi quy tắc thì sửa một chỗ.
- **Thư**: `Infrastructure/Mailer.cs` (System.Net.Mail, STARTTLS, đính kèm), `mail_settings.password_env`; `CrmReminderWorker`
  (`Reminders:Enabled`, `Reminders:IntervalMinutes`). Thử thư bằng máy SMTP giả lập `scratchpad/smtp_sink.py` cổng 2525.
- **HĐĐT**: `einvoices.kind` original|replace|adjust, `related_id`, trạng thái `replaced`. Chứng từ có HĐ đã phát hành chỉ sửa được khi có
  bản thay thế nháp. Không huỷ: hoá đơn đã bị thay thế, bản thay thế đã phát hành, hoá đơn đã có thay thế/điều chỉnh. TL = điều chỉnh giảm (số âm).
- **In**: `Domain/VoucherPrint.cs`, `Domain/FinancialStatementPrint.cs`, `Features/PrintEndpoints.cs`; web `openPdf()` mở cửa sổ trước khi chờ mạng.
- **Triển khai**: `deploy/` — bí mật chỉ ở `/etc/scarletsails-erp/erp.env`; appsettings.Development.json bị loại khỏi gói.
- **Giao diện tối**: `lib/theme.ts`, biến ở `styles/theme.css`; `--primary-dark` là màu CHỮ (nền tối đổi sáng), nền nút rê chuột dùng `--primary-hover`.

## Nhập dữ liệu ban đầu (08/12/2026)
- `Features/ImportEndpoints.cs`: danh mục dùng đúng `CrudSpec` của màn nhập tay (static field `PartnerSpec`, `ItemSpec`…) → sửa luật kiểm tra
  một chỗ. Ghép theo `code`; ô trống / cột vắng giữ giá trị cũ; bool mới mặc định false trừ `is_active` = true.
- Xem trước = chạy thật trong giao dịch rồi rollback; nhập = commit chỉ khi 0 lỗi. Mỗi dòng một savepoint (lỗi PG không làm hỏng giao dịch).
- `Excel.ReadCells` giữ kiểu ô; chỉ ô CHỮ mới đoán số kiểu Việt (`ImportRules.Number`). Mã đọc từ ô số bỏ ".0".
- Cách thử: tạo đơn vị riêng (`POST /companies`), header `X-Company-Id` = đơn vị đó, xong `delete from companies` (mọi bảng cascade) +
  `delete from audit_log where company_id = …`.
- HRM gửi lương: `department` = mã trung tâm chi phí của HRM; `emp_union` (018) → Nợ 3341 / Có 3388.
- **Tông màu** (08/12): `lib/theme.ts` SKINS chép từ HRM `ScarletSails.React/src/template.ts` — đổi màu ở HRM thì đổi cả ERP. Biến màu đặt
  inline trên `<html>` nên đè cả `:root` lẫn `:root[data-theme='dark']` trong theme.css → đổi sáng/tối phải gọi lại `applyTheme`.

## Tồn theo lô, tuổi nợ, chi phí nhân sự HRM (08/12/2026)
- `item_openings` nhiều dòng / mặt hàng × kho (019, khoá `coalesce(lot_no,'')`). Truy vấn nào đọc "tồn đầu kỳ của mặt hàng × kho" phải
  `sum(...)` — đừng `select quantity` một dòng. Lớp FIFO tồn đầu kỳ: `LineId = -opening.id` (mọi chỗ xử lý lớp đầu kỳ dùng `LineId <= 0`).
- Tuổi nợ (`DebtEndpoints.AgingAsync`): tăng = chứng từ có net tăng trên TK × đối tượng (gộp theo chứng từ), giảm = net giảm + phần âm
  số dư đầu kỳ; trừ theo hạn sớm nhất (`DebtAging.Allocate`). Hạn: `vouchers.due_date` → ngày CT + `partners.payment_terms_days`.
  TK tăng bên Có khi mã bắt đầu "3". `opening_invoices` không ghi sổ, chỉ chi tiết số dư đầu kỳ.
- Chi phí HRM (021): loại `canteen|outsourcing|transport`; chứng từ hệ thống `NS` (VoucherTypes + RejectTrade + voucherTypes.ts).
  Khớp NCC: MST (chỉ chữ số và "-", ≥ 10 ký tự, duy nhất) → tên (lower, duy nhất) → `hr_cost_mappings.partner_id`.
  Khoá API: chấp nhận khoá có scope `payroll` (cùng khoá HRM dùng gửi lương).

## Đối trừ công nợ, nhắc nợ (08/12/2026)
- `debt_settlements` chỉ quyết định hoá đơn nào đã trả, không ghi sổ. Tuổi nợ / sổ theo dõi / thư nhắc: đích danh trước (giới hạn
  min(số còn của phiếu, số còn của hoá đơn), phiếu phải đã ghi sổ đến ngày), phần ghi giảm còn lại trừ theo hạn (`DebtAging.AllocateAll`).
- Sửa / bỏ ghi sổ phiếu thu làm số giảm nhỏ hơn số đã đối trừ: không lỗi, phần vượt bị bỏ qua khi tính; xoá chứng từ thì dòng đối trừ xoá theo (cascade).
- Màn đối trừ làm trên TK CHI TIẾT đúng mã (`account =`), báo cáo tuổi nợ theo tiền tố (`like '131%'`).
- Nhắc nợ: `DebtReminderService` (khoá advisory 'debt-reminders'), kind mail_log `debt-reminder`; thử bằng scratchpad/smtp_sink.py (cổng tuỳ chọn).

## Biên bản đối chiếu, chi phí HRM theo bộ phận (08/12/2026)
- `VoucherPrint` là partial; biên bản ở `Domain/DebtConfirmationPrint.cs`, số liệu `DebtSettlementEndpoints.ConfirmationAsync` (TK theo tiền tố,
  số dư đầu = opening_balances + sổ trước kỳ). Thư nhắc nợ kèm biên bản từ `DebtReminderService.ConfirmFromAsync` (đầu năm / ngày bắt đầu).
- `hr_cost_mappings.department`: so khớp bằng `PayrollRules.Key` (trim + upper) với `department` dòng HRM gửi; dòng department null = mặc định.

## Hạn mức nợ (08/12/2026)
- Kiểm trong cùng giao dịch lưu: `TradeService.SaveAsync(..., beforeCommit)` (HD đã ghi sổ — số tăng = Nợ 131 của chính chứng từ) và `SaveOrder`
  (SO mở — phần tăng so với tổng cũ khi đơn cũ cũng mở). Chế độ chưa cấu hình = warn. Chặn trả 409, câu báo có chữ "Duyệt vượt" khi người dùng có quyền
  (web dựa vào đó để hỏi duyệt vượt). Admin (is_admin) luôn có `credit.override`.

## Phân hệ Tiền bổ sung (08/12/2026)
- Chiều khế ước: `voucher_lines.loan_id` → `ledger_entries.loan_id` chỉ ở bên TK 341 / 635 / 335. Khế ước đã dùng không xoá được (FK mặc định → 409).
  Dư nợ đầu kỳ theo khế ước = `loan_contracts.opening_balance` (chia số dư đầu kỳ 341), phần còn lại hiện "chưa ghi khế ước".
- Lập phiếu từ hoá đơn / từ đề nghị dùng `VoucherService.SaveInTxAsync` cùng giao dịch, rồi `DebtSettlementEndpoints.SaveItemsAsync` (đối trừ đích danh).
- `Pdf.Merge` ghép PDF (PdfReader Import). In nhiều chứng từ dùng `PrintEndpoints.VoucherDocAsync`.

## Tổng hợp bổ sung (08/12/2026)
- Bút toán huỷ = PK với `vouchers.reversal_of` (unique) — không huỷ chứng từ hàng hoá / hệ thống; dòng thuế ghi tay không mang thuế suất sang bút toán huỷ.
- `/reports/account-summary` một truy vấn cho mọi kiểu nhóm (khoá text): số dư đầu kỳ không có vụ việc / khế ước → vào dòng rỗng; nhóm khế ước bù
  `loan_contracts.opening_balance`. CTGS đếm chứng từ gốc bằng truy vấn riêng (không lấy max theo cặp TK).

## TNDN điều chỉnh (08/12/2026)
- Thuế TNDN tạm tính dùng `CitRules.Compute` với điều chỉnh luỹ kế từ quý 1 (cit_adjustments) — KHÔNG lấy thẳng lợi nhuận kế toán nữa.
- Lỗ còn được chuyển tính CHÍNH XÁC (từ 08/12, 03/TNDN): `CitRules.AllocateLosses` phân bổ cit_adjustments loại loss theo năm vào từng năm lỗ, năm cũ
  trước, chỉ năm lỗ thuộc [năm dùng − 5, năm dùng − 1]; gợi ý nhận theo `source` (unique) để không trùng.

## Quyết toán TNDN 03/TNDN (08/12/2026)
- `TaxCitAnnualEndpoints.BuildAsync` dùng `TaxExtraEndpoints.CitAsync(…, quarter 4, rate null)` — số quyết toán = số tạm tính cả năm (cùng điều chỉnh).
- E (đã tạm nộp) = Nợ 3334 / Có 11x có posting_date 31/01/Y → 30/01/Y+1 (tiền nộp trước 31/01 thuộc quý 4 năm trước). Không có chứng từ nộp → E = 0.
- `record-loss` ghi lỗ = −C4 vào cit_losses (upsert theo năm). Không có XML (chưa có lược đồ chính thức).
- 03-1A (`Appendix1AAsync`): B02 [01] đã trừ thẳng phần Nợ 511 / Có 333 → phụ lục cộng lại vào [01] và đưa vào [07], nên [01] − [03] vẫn = B02 [10].
  [02] = HĐ bán thuế suất 0% (xấp xỉ doanh thu xuất khẩu). A1 = [19] (cùng nguồn B02, bỏ KC) — lệch là cảnh báo.
- Phụ lục giảm thuế GTGT (`VatReductionRules`): ngày hết chính sách là hằng `PolicyEnd` (31/12/2026) — sửa khi có văn bản gia hạn. Không có cờ
  "mặt hàng không được giảm" ở danh mục; soát bằng "mặt hàng vừa 8% vừa 10% trong kỳ". Màn 01/GTGT và phụ lục chuyển kỳ qua `takeDrill`.
- Dự báo lương (041): đã trả lấy từ payroll_payments (chứng từ ghi sổ) — trả lương bằng phiếu tay không qua màn Trả lương thì dự báo vẫn coi là còn
  phải trả. Hạn BH, KPCĐ dự kiến cuối tháng sau tháng lương (chỉ để dự báo, không phải hạn pháp lý chắc chắn).
- Lịch ngân hàng (040): repayment_method 'custom' + loan_schedule_rows; mọi nơi lấy lịch qua `LoanScheduleEndpoints.PlanAsync` (đừng gọi thẳng
  LoanRules.Schedule). Constraint tên `loan_contracts_repayment_method_check` (đổi danh sách cách trả phải drop / add lại).
- Đối chiếu ngân hàng (043): sổ của một tài khoản NH = ledger_entries TK gl_account của nó; nếu nhiều tài khoản NH dùng chung TK 112x thì CHỈ chứng từ có
  vouchers.bank_account_id đúng tài khoản. Một chứng từ chỉ khớp một dòng sao kê (mọi sao kê của tài khoản đó). Xoá sao kê không xoá chứng từ đã lập.
- Nhập HĐ mua XML (044): web gửi lại nguyên XML khi lập (máy chủ đọc lại, không tin số liệu web gửi); trùng = cùng số + ký hiệu + MST người bán trên
  chứng từ MH (xoá chứng từ thì nhập lại được). Ghi nhớ purchase_xml_maps khoá (company, MST, BankRecon.Norm(tên dòng)). Dòng khuyến mại (TChat 2) không vào hoá đơn.
- Nhập chứng từ Excel (`/voucher-import`): KHÔNG có migration; mỗi chứng từ lưu qua VoucherService.SaveInTxAsync trong savepoint "v" (PostgresException
  cũng rollback savepoint) — thêm kiểm tra mới ở VoucherService là tự áp cho nhập Excel. Kiểm tra = chạy thật rồi rollback (số CT tự cấp ở bước kiểm tra
  có thể khác lúc nhập nếu có người lập chứng từ xen giữa).
- Lắp ráp / tháo dỡ (045): phiếu XK / NK do lệnh lập bị chặn sửa / xoá / bỏ ghi sổ ở TradeService.EnsureNotPeriodEnd (cùng chỗ với phiếu giá thành).
  Bất biến: giá trị NK = giá vốn XK (TK 154 về 0); RecalcCostAsync gọi AssemblyEndpoints.SyncAsync sau mỗi lượt tính tháng (tối đa 3 lượt). Dòng NK
  tính tiền từ đơn giá 2 số lẻ → Assembly.PriceFor dò đơn giá cho đúng đồng; lệch (rất hiếm, số lượng lớn lẻ) thì execute trả warning.
- Kiểm kê quỹ (046): book_balance lưu lúc lưu bảng (chỉ chứng từ đã ghi sổ); màn báo khi sổ quỹ hiện tại khác → Lưu lại. Settle chặn khi đã có phiếu;
  xoá phiếu ở màn phiếu thu / chi thì voucher_id tự về null (FK set null) và bảng mở lại để sửa.
- Kiểm kê quỹ ngoại tệ (049): mỗi bảng một loại tiền ở TK 1112x; số dư = opening + ledger lọc theo currency (đánh giá tỷ giá đã gắn loại tiền nên VNĐ
  đúng). Chênh lệch VNĐ = |nguyên tệ| × rate làm tròn đồng (khớp VoucherService) → counted_amount = book − chênh lệch, sau phiếu xử lý sổ quỹ = dòng II.
  Phiếu xử lý là PT/PC nguyên tệ nên 1381/3381 mang currency ngoại tệ trong sổ cái → bước fx loại 1381/3381 (đừng bỏ điều kiện này).
- Vàng tiền tệ (050): là một dòng currencies kind = 'gold' + unit (XAU seed, chỉ); nguyên tệ = khối lượng, exchange_rates = giá vàng / đơn vị. currencies
  dùng CHUNG mọi đơn vị (không có company_id). Màn hoá đơn / đơn hàng / bảng giá lọc bỏ kind gold. Bước fx loại 1111 / 1121 (tiền Việt) vì phiếu mua
  ngoại tệ / vàng trả VNĐ là chứng từ một loại tiền → bên Có 1111 cũng mang nguyên tệ.
- VoucherEditor: sửa chứng từ giữ tỷ giá đã lưu (rateTouched = true khi nạp); chỉ sao chép / đổi loại tiền mới lấy tỷ giá danh mục theo ngày.
- Đối chiếu sao kê (09/12): tài khoản ngoại tệ / vàng so theo nguyên tệ (AmountExpr debit_fc − credit_fc + lọc e.currency); bút toán thuộc tài khoản =
  BankEntryFilter (chứng từ ghi đúng tài khoản, hoặc TK không dùng chung và chứng từ không ghi / ghi tài khoản của TK khác) — dùng chung cho list sổ, số
  dư, khớp tay. Chứng từ lập từ sao kê: tỷ giá BankRecon.CreateRate.
- GoldRules (09/12): chứng từ người dùng có TK 1113 / 1123 bắt buộc loại vàng và ngược lại — chứng từ hệ thống (def.System, vd TG đánh giá tỷ giá) KHÔNG
  xét vì ghi VNĐ. Tài khoản ngân hàng: 1121 VND, 1122 ngoại tệ, 1123 vàng. Xác nhận số dư tiền gửi (051) tính sổ theo TK + loại tiền (không theo
  bank_account_id) → TK dùng chung nhiều tài khoản thì cảnh báo; chênh lệch theo số ngân hàng qua 1388 / 3388 (khoản đòi / nợ ngân hàng bằng vàng / ngoại
  tệ vẫn được đánh giá lại cuối kỳ, khác 1381 / 3381).
- Chứng từ định kỳ (047): kỳ "đã xong" = có dòng voucher_template_runs (lập hoặc bỏ qua); runs.voucher_id ON DELETE CASCADE nên xoá chứng từ làm kỳ đến
  hạn lại. Ghi sổ khi lập = auto_post của mẫu VÀ quyền voucher.post của người bấm. `VoucherTemplateEndpoints.DueAsync` dùng cho màn Việc cần làm.
- Lô ở lệnh lắp ráp (057): linh kiện đích danh chưa chọn lô được tự chia FIFO lúc thực hiện và GHI ĐÈ dòng lệnh (tách dòng, giữ sau khi huỷ); tháo dỡ chỉ
  một lô / lệnh. TradeService.SaveInTxAsync không tự kiểm tồn lô theo kho → gọi EnsureVoucherLotsAsync sau khi lập phiếu xuất. Truy vấn lô dùng chung
  TradeEndpoints.LotsAsync (GET /inventory/lots).
- Chi phí lắp ráp (056): phiếu PK Nợ 154 của lệnh (assembly_orders.cost_voucher_id) bị VoucherService chặn sửa / xoá / ghi sổ riêng; SyncAsync cộng
  total_amount_vnd của phiếu đó vào giá trị nhập. TK 334 / 111 / 112 của mẫu VN có TK chi tiết — dùng 3341 / 1111 / 1121.
- Email việc cần làm (055): TodoEndpoints.BuildAsync dùng chung; giờ theo Asia/Ho_Chi_Minh (máy chủ có thể UTC); lượt nền giữ chỗ todo_digest_runs TRƯỚC
  khi gửi (lỗi giữa chừng cũng không gửi lại trong ngày); "Gửi ngay" cộng dồn sent để lượt nền không gửi lại. Test job nền: env TodoDigest__StartDelaySeconds=5
  TodoDigest__IntervalMinutes=1, chạy trước 12h trưa. PUT /mail/settings của client cũ không gửi cờ → mặc định bật.
- Email lỗi tự lập (054): chỉ gửi khi lỗi MỚI (error != auto_error cũ) và chỉ khi AutoRunAsync(notify: true) — job nền / POST auto-run; lưu mẫu
  không gửi. Gửi sau commit, lỗi gửi chỉ log. Thử bằng scratchpad smtp_sink.py (cổng riêng, use_tls false).
- Hoá đơn định kỳ (053): HD / MH dùng chung voucher_templates, dòng hàng ở voucher_template_items; lập qua TradeService.SaveInTxAsync (không chạy
  EnsureLotBalances — mẫu không chọn lô) + EnforceInvoiceAsync cho HD ghi sổ (chặn hay không theo credit_settings.mode của đơn vị). AutoRunAsync cần cả
  VoucherService lẫn TradeService.
- Định kỳ ngoại tệ (052): tỷ giá lấy LÚC LẬP từng kỳ (RateAsync), không lưu sẵn; thiếu tỷ giá = ErpException trong savepoint kỳ → tự lập ghi
  auto_error. "book" = BookForeign của TK tiền đầu phiếu (PC header / BN gl của bank). Định dạng ngày trong chuỗi phải dd'/'MM'/'yyyy (máy chạy
  culture có dấu "-").
- Tự lập (048): job nền RecurringVoucherWorker 60 phút; chỉ lập kỳ có ngày > auto_after và ≤ hôm nay — auto_after là MỐC CHỈ TIẾN (dời sau mỗi kỳ lập
  được, đuổi kịp run_date lớn nhất khi không lỗi) nên xoá chứng từ không bị lập lại; đừng tính "đến hạn tự lập" bằng DueAsync trần. Chứng từ đứng tên
  coalesce(updated_by, created_by), quyền đọc lại từ roles.permissions mỗi lượt (không có claim). Lỗi lưu ở auto_error (chỉ ghi khi đổi nội dung).
  Test cần chạy lượt ngay: POST /voucher-templates/auto-run hoặc env RecurringVouchers__StartDelaySeconds.
- Việc cần làm (`/todo`): mỗi việc độc lập trong Try(...) — thêm việc mới chỉ cần thêm một khối; việc lỗi chỉ ghi log "Việc cần làm {Key} lỗi", không làm
  hỏng trang. Route trong kết quả phải trùng key của registry web.
- Tỷ giá ghi sổ (064): company_settings.fx_rate_mode = 'book' → VoucherService.ApplyBookRatesAsync (chỉ chứng từ qua VoucherService, không chứng từ hệ thống,
  không chứng từ có AmountVnd cố định như bút toán huỷ). Dòng fx_adjust: amount 0, amount_vnd > 0, currency sổ cái = loại tiền chứng từ (khác dòng 0 thường bị
  ghi 'VND'); fx_contra = TK Nợ dòng gốc cho B03. Tỷ giá ghi sổ tính lúc lưu; sửa chứng từ cũ không tự tính lại các chứng từ sau (072 đánh dấu cần tính lại). Client không gửi được
  fx_adjust / AmountVnd / FxContra (FromUser lọc).
- Tạm ứng (065): hạn hoàn ứng = vouchers.due_date nếu có, ngược lại ngày chứng từ + company_settings.advance_days — áp cho MỌI chỗ tính tuổi nợ TK 141*
  (AdvanceEndpoints.TermsOverrideAsync gọi trong DebtEndpoints.AgingAsync và DebtSettlementEndpoints.WorkspaceAsync, thay payment_terms_days của đối tượng).
  vouchers.due_date chỉ ghi qua VoucherService (insert / update theo VoucherInput.DueDate) hoặc POST /advances/due. Giấy thanh toán (advance_settlements)
  luôn lập chứng từ ĐÃ GHI SỔ (debt_settlements yêu cầu); chi bù lập trước PK để PK đối trừ được cả khoản chi bù; xoá chứng từ → cascade xoá giấy thanh toán.
  debt_reminders dùng chung cho 131 và 141 (cột account) — mọi truy vấn nhắc nợ / "nhắc gần nhất" phải lọc account. /advances chỉ trả người còn khoản / số dư.
- Tỷ giá ghi sổ cho chứng từ mua / bán + tính lại (066): TradeService.RebuildAsync đưa bút toán (Amount = nguyên tệ AmountFc, AmountVnd = VND theo tỷ
  giá chứng từ) qua VoucherService.ApplyBookRatesAsync — quy tắc vế chung FxBookRules, không viết riêng cho mua / bán. voucher_lines.fx_base_vnd = VND gốc
  của dòng đã qua tỷ giá ghi sổ; tính lại (FxBookEndpoints) lấy VND gốc bằng FxBookRules.BaseVnd (dòng cũ chưa có cột: không có dòng chênh lệch → amount_vnd,
  có → nguyên tệ × tỷ giá). Tính lại sửa TẠI CHỖ (update amount_vnd dòng chính theo id, xoá / chèn dòng fx_adjust, ghi lại sổ cái) — không qua SaveInTxAsync /
  RebuildAsync để không đổi giá vốn, số chứng từ. Bút toán huỷ (vouchers.reversal_of) không tính độc lập mà sao lại chứng từ gốc ngay sau khi tính gốc
  (MirrorAsync: dòng chính đảo Nợ / Có theo thứ tự, VND gốc + dòng chênh lệch gốc đảo) — dòng không khớp → bỏ qua + báo. Tổng VNĐ chứng từ
  mua / bán giữ theo dòng hàng.
- Dấu cần tính lại tỷ giá ghi sổ (072): trigger trên ledger_entries (dòng currency <> 'VND') / opening_balances ngoại tệ gọi mark_fx_book_dirty(company, ngày, chứng từ, loại tiền) → fx_book_state.
  dirty_from (giữ ngày nhỏ nhất). Từ 082 chỉ đánh dấu khi có chứng từ khác CÙNG LOẠI TIỀN từ ngày đó (số dư tỷ giá ghi sổ theo TK + loại tiền);
  không thu hẹp theo TK — chuyển tiền giữa hai TK ngoại tệ lấy VND bên Có cho bên Nợ nên sai số lan sang TK khác. Từ 083 dấu lưu RIÊNG từng loại tiền ở fx_book_dirty(company, currency, dirty_from, conc_seq, conc_from);
  fx_book_state.dirty_from = ngày sớm nhất các loại tiền (đọc ở kiểm tra khoá sổ / việc cần làm) — đánh dấu / dòng chờ / xoá dấu phải cập nhật cả hai.
  /fx-book/recalc nhận currency (null = mọi loại) — chỉ xoá dấu loại tiền đã tính. Mã tự ghi lại sổ cái ngoại tệ mà không làm đổi số dư (như /fx-book/recalc) đặt set_config('erp.fx_recalc', 'on', true)
  trong giao dịch. Xoá dấu CHỈ ở /fx-book/recalc (thật, hoặc xem trước không có gì đổi — xem trước tính trong savepoint, ghi dấu khi còn giữ khoá)
  qua ClearDirtyAsync — không xoá dấu ở chỗ khác. Thay đổi đồng thời: xem mục khoá phiên tính lại (077) dưới đây. Số dư tỷ giá ghi sổ không tính bút toán huỷ của chính chứng từ (ApplyBookRatesAsync).
- Sao kê MT940: /bank-statements/import phân loại theo đuôi tệp — .xlsx / .xlsm → Excel, còn lại đọc chữ UTF-8 → Mt940 (Domain/Mt940.cs). Ngày giao dịch =
  ngày ghi sổ (MMDD) nếu có. camt.053 / .052 / .054 (Domain/Camt053.cs, C2): đầu tệp là XML có BkToCstmr… → đọc byte (giữ khai báo encoding),
  cấm DTD; trả cùng record Mt940.Statement / Line (một sao kê mỗi tài khoản). Thêm định dạng mới thì thêm nhánh trước Mt940.Looks.
- Báo cáo quản trị (063): công thức đọc bằng MgmtFormula (Domain/MgmtReport.cs) — thêm hàm mới: khai tên ở LedgerFns / TradeFns, cách lấy số ở
  MgmtReportEndpoints.Source.Value, nạp số liệu ở PrepareAsync. Phát sinh bỏ chứng từ KC như B02; theo vụ việc: số dư đầu kỳ (không vụ việc) vào cột "chưa gắn".
- Khế ước vay (062): khế ước ngoại tệ theo dõi bằng NGUYÊN TỆ (credit_fc / debit_fc dòng cùng loại tiền, loan_id). Đánh giá tỷ giá (10/12) tách 341 / 335
  theo khế ước: PeriodEndService.FxBalancesAsync → PeriodEndRules.FxByLoan (số dư đầu kỳ chia theo loan_contracts.opening_balance cùng TK / bên cho vay /
  loại tiền khi tổng khai ≤ số dư TK; phần chỉ còn VND không khế ước chia theo nguyên tệ), dòng TG mang loan_id. Giá trị ghi sổ VND của khế ước ở mọi
  báo cáo lấy từ LoanBookVndAsync (cùng cách tách) — đừng tự tính lại bằng tỷ giá bình quân. Số "lãi đã ghi chi phí" / vay / trả của khế ước phải bỏ TG
  (dòng 635 của TG có loan_id). VoucherService bỏ kiểm loại tiền khế ước với chứng từ hệ thống. Lãi quá hạn = gốc quá hạn × (lãi quá hạn − lãi trong hạn) vì lãi trong hạn đã tính trên toàn bộ dư nợ. Bút toán cuối kỳ cần nguyên tệ:
  GenLine.Currency + AmountFc → TagLedgerCurrency sau khi lập phiếu (chứng từ hệ thống bị khoá nên không bị ghi lại sổ).
- Quyết toán TNDN (061): chỉ phiếu lập bằng nút "Lập bút toán chênh lệch" (có dòng cit_settlements) mới tách kỳ "Quyết toán năm" hạn 31/03; bút toán 8211
  ghi tay ngày 31/12 vẫn vào tạm nộp quý 4 (hạn 30/01) như cũ.
- Thuế tài nguyên (060): phiếu PK của tờ khai bị khoá như phiếu chi phí lắp ráp (VoucherService.EnsureNotAssemblyCost kiểm cả resource_tax_returns) — thêm loại
  "phiếu tự sinh" mới thì thêm vào hàm này. Lịch nộp thuế: môn bài chỉ đến 2025 (NQ bãi bỏ từ 01/01/2026).
- Nhắc nợ theo TK (076, A5): debt_reminders.account ghi TK thật của thư (131 / 1388 / 1368 / 331 / 141); "đã nhắc gần đây" so `account like 'TK%'` theo
  nhóm TK của lượt tự động (131, 136, 138, 331, 141). DebtReminderService.AccountOf chỉ nhận 131x / 136x / 138x / 331x; 331 = thư trả trước
  (PrepaymentReminders, theo mail_templates loại prepay-reminder từ 079). Khoản trả trước = AgingPartner.Prepaid (DebtAging.Prepaid: gán cho lần trả MỚI NHẤT trước);
  hạn giao hàng = vouchers.due_date của chứng từ trả tiền (POST /ap/prepayment-due), trống = ngày trả + company_settings.prepay_days. Thêm TK nhắc mới
  thì thêm vào ReceivableAccounts / OtherAccounts và danh sách lọc ở màn Thư nhắc nợ đã gửi.
- Lãi chậm trả trên tiền lãi (075, A4): "tiền lãi đã trả" của khế ước = Nợ 335 / 635 có loan_id với TK đối ứng (contra_account) KHÁC 335 / 635, bỏ TG —
  bút toán trích lãi (Nợ 635 / Có 335) không tính. Thêm loại chứng từ trả lãi mới thì giữ dòng Nợ 335 / 635 gắn loan_id. Tình trạng kỳ ở lịch trả nợ tính
  cả tiền lãi (InterestLeft); LoanScheduleEndpoints.InterestAsync trả LoanInterest(Normal, Penalty, Late). DuesAsync (dự báo dòng tiền) đưa cả tiền lãi
  quá hạn, kể cả khế ước đã trả hết gốc.
- TTĐB nguyên liệu (074, A3): ở MH KHÔNG nhập khẩu, trade_lines.excise_rate / excise_tax = TTĐB đã trả khi mua trong nước (nằm trong giá, KHÔNG hạch toán,
  không đọc lại khi dựng bút toán — RebuildAsync chỉ dựng SalesTax cho HD / TL); ở MH nhập khẩu = TTĐB đã nộp (Có 3332). Số khấu trừ tính lại mỗi lần
  (ExciseDeductionRules, không lưu lịch sử FIFO) — chỉ lưu bút toán theo tháng ở excise_deductions; phiếu PK đó khoá như phiếu chi phí lắp ráp / thuế tài nguyên.
  SQL nhân với (1 + loss_rate / 100) phải round(…, 6) — không thì tràn System.Decimal khi đọc.
- TTĐB đầu ra (059): dùng lại trade_lines.excise_rate / excise_tax ở HD / TL (ở MH là TTĐB khâu nhập khẩu / nguyên liệu, xem trên). Doanh thu Có 511 = net_vnd − excise − export →
  mọi báo cáo "doanh thu / lãi gộp" từ trade_lines phải trừ hai cột này (bảng kê bán đã sửa); "doanh số" thì giữ net_vnd. Thuế suất trống = theo mặt hàng,
  0 = không chịu (lưu 0).
- Hàng nhập khẩu (058): thuế tính lúc LƯU (SaveCore) rồi lưu số cuối ở trade_lines; RebuildAsync chỉ đọc lại (không tính lại). VatAmount (nguyên tệ) = 0,
  VatVnd = GTGT hàng NK — mọi chỗ cộng "tiền hàng + thuế" của MH phải bỏ GTGT NK (v.is_import). Thuế GTGT ĐẦU RA = TK 33311 (không dùng 3331% vì gồm 33312).
  Web: ô thuế để trống = tự tính; lúc nạp, số đã lưu bằng số tự tính thì coi là tự tính (importOverrides).
- Nhập Excel chứng từ: các API (`/voucher-import`, `/trade-import`, `/cost-import`) trả CÙNG một dạng kết quả (items rows / type / voucher_no / … / action / message)
  để web dùng chung `ExcelDocImport`. Thêm loại nhập mới → giữ dạng kết quả đó (trường thêm như currency / rate / amount_fc phải tuỳ chọn).
- Nhập hoá đơn Excel: một dòng Excel có thể thành NHIỀU dòng hàng (chia lô đích danh / chia dòng hoá đơn gốc) → lỗi "Dòng n" của TradeService đổi về dòng
  Excel bằng danh sách lineRows, không theo chỉ số dòng Excel. Hàng trả lại khớp số chứng từ trước, số hoá đơn sau (số HĐ trùng giữa ký hiệu / NCC → báo).
- Loại trừ hợp nhất (`Domain/Consolidation`): chỉ B01 công nợ và B02 doanh thu – chi phí (giản lược, lợi nhuận không đổi); mã chỉ tiêu B01/B02 cứng theo
  mẫu TT200 trong FinancialReports (131, 132, 136, 311, 312, 319, 01, 11, 22, 25, 26, 32) — đổi mẫu thì sửa ánh xạ.
  10/12: lãi nội bộ trong TSCĐ theo thẻ tài sản liên kết chứng từ mua (`increase_voucher_id`), khấu hao phần lãi theo tỷ lệ hao mòn / nguyên giá;
  thuế hoãn lại (262 / 52) = lãi chưa thực hiện × thuế suất TNDN đơn vị đang giữ; B02 lấy chênh cuối kỳ − đầu kỳ (cùng hàm với B01) để hai báo cáo khớp.
  Hợp nhất đầy đủ (092): cặp mẹ – con khai báo ở consolidation_links; mẫu hợp nhất thêm 269 / 429 / 61 / 62 (`Consolidation.ConsolidatedTemplate`) — chỉ khi có loại trừ.
  Mất quyền kiểm soát (100): `consolidation_link_changes.loses_control` (một lần, là lần cuối; còn giữ ≥ 20% → liên kết, 0 = bán hết). Khi loại trừ,
  `/reports/financial-combined` tự bỏ công ty con cũ khỏi danh sách cộng (B01 từ ngày thoái vốn, B02/B03 kỳ sau) hoặc cắt kết quả đến ngày đó (`cutAt`),
  giao dịch với đơn vị đó sau ngày thoái vốn không còn là nội bộ (`cutTax / cutDate` trong SQL mua bán); `ControlLossAsync` thay khoản đầu tư sổ mẹ (221 /
  222 / 228 theo đối tượng MST) bằng giá trị ghi sổ hợp nhất phần còn giữ, lãi / lỗ thoái vốn hợp nhất thay lãi sổ riêng. `ChangesAsync(upTo)` bỏ lần
  thay đổi sau ngày báo cáo.
  Lãi chưa thực hiện với công ty liên kết: `AssociatesAsync` gọi lại `UnrealizedAsync` với nhóm đang chọn + công ty liên kết, chỉ lấy cặp có đúng một bên
  là công ty liên kết; phần sở hữu × lãi trừ 252 / 421 (`AssociateUnrealized`), B02 chỉ tiêu 24 theo chênh cuối − đầu kỳ (`AssociateUnrealizedPeriod`).
- BCTC tổng hợp: `/reports/financial-combined` KHÔNG dùng CompanyScope (nhiều đơn vị) → tự kiểm quyền từng đơn vị; danh sách đơn vị ở web lấy từ phiên
  đăng nhập (đơn vị mới tạo phải đăng nhập lại mới thấy). Nội bộ nhận theo MST đối tượng = MST đơn vị khác trong nhóm.
- Mẫu thư (039, 079): mail_templates.kind = debt-reminder (131) / other-reminder (136, 138) / prepay-reminder (331) (check constraint — thêm loại mới phải
  migration + MailTemplates.Kinds; loại theo TK ở MailTemplates.KindOfAccount). Mỗi loại một bộ trường riêng: dựng thư thì đưa giá trị cho mọi khoá cần,
  Validate chặn trường của loại khác. Chữ trong mẫu thoát HTML tối thiểu
  (`MailTemplates.Esc`), còn bảng / chữ ký vẫn dùng `Mailer.Esc` (WebUtility → chữ có dấu Latin-1 thành &#NNN;, vẫn hiển thị đúng).
- Hạn mức chung nhóm (042): partner_groups.credit_limit = mặc định MỖI khách; group_limit = TỔNG cả nhóm (khác nhau). Tổng nhóm tính cả thành viên
  ngừng dùng / không phải khách nếu còn dư 131.
- Hạn mức nợ (038): hạn mức hiệu lực = partners.credit_limit (> 0) hoặc partner_groups.credit_limit; partners.credit_limit = 0 nghĩa là "chưa đặt" (rơi về
  nhóm). Đơn bán mở = phần chưa lập HĐ (trade_lines.order_line_id). Sửa đơn: Adding = số mới, Increase = mới − cũ, đơn đang sửa loại khỏi OpenOrders.
  Test sống: xoá orders trước khi xoá company (order_lines → items không cascade).
- Dự báo dòng tiền: thêm loại khoản phải thêm vào `CashForecast.Kinds` (Build ném lỗi loại lạ) + CashRow + web ROWS. Khoản định kỳ chỉ tính từ ngày xem
  (kỳ trước coi như đã thu / chi); thuế lấy số còn nợ của `TaxPaymentEndpoints.StatusAsync`, nợ vay của `LoanScheduleEndpoints.DuesAsync`.
  Thuế ước tính (C4) là loại riêng `taxe` / `tax_est_out` (tách khỏi `tax` = số đã ghi nhận) — `Domain/TaxForecast.cs`: bình quân 3 kỳ đã kết thúc từ kỳ
  đầu có phát sinh; trừ GTGT đầu vào CHỈ trong dự báo (màn Theo dõi nộp thuế vẫn theo sổ). Nhãn kỳ khớp `TaxPaymentEndpoints.PeriodOf`
  ("Tháng MM/YYYY" / "Quý q/YYYY") — đổi nhãn phải đổi cả `Regular()` trong CashForecastEndpoints. Lợi nhuận quý loại chứng từ KC.
- Khế ước vay (036): lãi trích LV = `LoanRules.Interest` trên 341 theo loan_id (opening_balance = dư tại ngày bắt đầu dùng phần mềm) − 635 đã ghi
  trong tháng cho khế ước; sổ cái chỉ gắn loan_id cho 341 / 635 / 335 (VoucherService). Lịch trả nợ tính lại mỗi lần xem, không lưu bảng.
- Tiền chậm nộp: TaxKind `other` (3339, Immediate) — Settle vẫn chạy nhưng xoá lãi / quá hạn sau đó; `late-interest` từ chối kind Immediate.
- Nộp thuế (`TaxPaymentEndpoints`): tiền nộp CHỈ là Nợ 333x đối ứng 11x; Có 333x đối ứng tiền (bán lẻ thu tiền kèm thuế) là nghĩa vụ, không phải hoàn thuế.
  Số dư đầu kỳ 333x = nghĩa vụ hạn theo kỳ liền trước start_date. Tiền chậm nộp chỉ là ước tính — số chính thức theo thông báo cơ quan thuế.
- Bộ hồ sơ in ở `Features/CitAnnualPrint.cs` (không phải Domain vì dùng FormLine của endpoint); PDF đặt `StartingNumber = 1` mỗi section +
  `AddSectionPagesField` để đánh số trang riêng từng mẫu.

## Hệ thống bổ sung (08/12/2026)
- Tuỳ chọn đơn vị đọc qua `SystemExtraEndpoints.SettingsAsync(conn, companyId)` (không có dòng = `CompanySettings.Default`). Dapper KHÔNG ghép được cột
  mảng (date[]) vào constructor record → đọc ngày lễ bằng truy vấn unnest riêng.
- audit_log: đăng nhập ghi company_id null, entity "auth"; màn Nhật ký lấy của đơn vị đang chọn + đăng nhập.

## Trợ lý AI bổ sung (08/12/2026)
- Công cụ trợ lý: `AssistantTools.All` = Core + Extra (Lazy) — thêm công cụ mới vào `AssistantTools.Extra.cs`; test khẳng định số lượng (17).
- Kiểm công cụ không cần khoá Claude: `POST /api/assistant/tools/{name}` (sys.admin). Nhận xét tài chính: `GET /assistant/insights/data` xem số liệu gửi đi.
- Mọi lời gọi Claude đi qua `AssistantService.CallAsync` (bắt lỗi SDK cụ thể → chung). Mô hình mặc định claude-opus-5-5, fallbacks "default".

## CRM bổ sung (08/12/2026)
- Phân hạng khách hàng chỉ dựa HD / TL đã ghi sổ của đối tượng khách (không gồm doanh thu ghi tay PK); VIP = top 20% doanh số trong kỳ (ít nhất 1 khách).
- crm_opportunities.order_id có thể trỏ báo giá (QT) — chốt đơn từ báo giá (source_order_id) thì order_id đổi sang đơn SO.

## Dự án bổ sung (08/12/2026)
- Thực hiện so dự toán bỏ chứng từ KC, GT và dòng 632 đối ứng 154 (kết chuyển dở dang) → dự toán nên đặt ở 62x / 64x, không đặt cả 62x và 632 cho cùng chi phí.
- Kết chuyển theo tỷ lệ doanh thu cần giá trị HĐ và dự toán; giá vốn đã kết chuyển = 632 đối ứng 154 của dự án.

## Tiền lương bổ sung (08/12/2026)
- Phải nộp theo kỳ: BHXH = emp_si + co_si (3383), BHYT = emp_hi + co_hi (3384), BHTN = emp_ui + co_ui (3386), KPCĐ = co_union (3382, đoàn phí NLĐ
  vào 3388 nên không tính), TNCN = pit (3335), lương = thực lĩnh (3341).
- `payroll_payments` chỉ tính khi chứng từ đã ghi sổ; bỏ ghi sổ = chưa trả, xoá chứng từ thì dòng tự xoá (cascade).

## Thuế bổ sung (08/12/2026)
- TNDN tạm tính = 20% × lợi nhuận kế toán trước thuế luỹ kế (B02 chỉ tiêu 50) — CHƯA điều chỉnh thu nhập chịu thuế (chi phí không được trừ, chuyển lỗ).
- Ngưỡng hoá đơn mua phải thanh toán không dùng tiền mặt mặc định 5 triệu (gồm thuế) theo Luật Thuế GTGT 2024 (từ 01/07/2025); đổi được ở màn hình.
- Lịch nộp thuế chưa tính ngày lễ; kỳ kê khai tháng / quý lưu ở trình duyệt (chưa có thiết lập công ty).

## Tài sản bổ sung (08/12/2026)
- Hệ thống KHÔNG trích khấu hao tháng ghi giảm; ghi giảm phải trước khi chạy khấu hao tháng đó (đã chạy thì huỷ tháng rồi ghi giảm).
- Báo cáo tăng giảm tính "đánh giá lại" là phần chênh còn lại (cuối + giảm − đầu − tăng) nên tổng luôn khớp.
- Kiểm kê tài sản lọc theo bộ phận HIỆN TẠI của tài sản (fixed_assets.department), không theo bộ phận tại ngày kiểm kê.

## Giá thành bổ sung (08/12/2026)
- Định mức NVL (view `bom_norms`) chỉ dùng cho kế hoạch xuất và so sánh; KHÔNG tham gia tính giá thành (giá thành vẫn phân bổ theo hệ số / định mức giá trị).
- So sánh NVL lấy thực tế = XK header 621%, thành phẩm = NK header 154% (cả phiếu do Tính giá thành lập) trong kỳ.
- Giá thành qua các kỳ đọc `period_jobs.detail` (JSON lưu lúc chạy) — tháng chạy lại thì số mới thay số cũ.

## Kho bổ sung (08/12/2026)
- Kiểm kê: tồn sổ sách chụp lúc lập biên bản (không tự cập nhật nếu sau đó có chứng từ lùi ngày); xử lý chênh lệch dùng `TradeService.SaveInTxAsync`
  (NK header 3381, XK header 1381). Hàng đích danh bị thiếu không tự xuất được (phải chọn lô) → chặn.
- Số biên bản KK dùng chung `voucher_sequences` (voucher_type 'KK').

## Mua hàng bổ sung (08/12/2026)
- Xét thiếu hàng dùng `item_min_stock(i.id, null)` (cả đơn vị) hoặc `item_min_stock(i.id, @wh)`, không đọc thẳng `items.min_stock` (257).
- Khả dụng (gợi ý đặt hàng) = tồn kho mọi kho + đơn PO còn lại − đơn SO còn lại (chỉ đơn trạng thái open; còn lại = SL đặt − SL đã lập hoá đơn theo order_line_id).
- Lập nhiều đơn trong một giao dịch: dùng `TradeEndpoints.SaveOrderInTx` (đã kèm kiểm hạn mức nợ cho SO, cấp số đơn).

## Bán hàng bổ sung (08/12/2026)
- Báo giá dùng chung bảng `orders` (kind QT) — mọi truy vấn đơn đang mở phải lọc `kind in ('SO','PO')` / `kind = 'SO'` (dự báo dòng tiền, hạn mức).
- Báo giá → đơn: web mở form đơn mới điền sẵn, gửi `source_order_id`; API đổi báo giá "done" trong giao dịch lưu đơn, unique index chặn chuyển hai lần.
- NV bán hàng = đối tượng `is_employee` (chưa có danh mục nhân viên riêng trong ERP).

## Phải trả bổ sung (08/12/2026)
- Trả hàng loạt dùng `CashReportEndpoints.CreateFromInvoicesAsync` (lõi chung với "Lập phiếu chi từ hoá đơn"), mỗi NCC một chứng từ trong CÙNG một giao dịch.
- Số "còn nợ" ở đề xuất lấy theo tuổi nợ (đã tự trừ ứng trước / tiền trả chưa đối trừ) nên luôn ≤ số còn lại theo đối trừ đích danh → không bị chặn khi lưu.

## Phải thu bổ sung (08/12/2026)
- Bù trừ công nợ = PK Nợ 331 / Có 131; phiếu này là "chứng từ thanh toán" của cả hai TK → đối trừ bằng `DebtAging.Suggest` + `SaveItemsAsync` từng bên.
- Dự phòng: số cần có tính lại mỗi lần từ tuổi nợ (kể cả số dư đầu kỳ chưa chi tiết, hạn = ngày bắt đầu) so với số dư Có 229x → chỉ lập phần chênh lệch,
  nên chạy lại không trích trùng. Tỷ lệ 180 / 365 / 730 / 1095 ngày (6 tháng ≈ 180 ngày).
- Hoá đơn đầu kỳ phải có ngày ≤ ngày bắt đầu dùng phần mềm, nếu không cả tệp nhập bị từ chối (gặp khi viết kịch bản thử).


## Kiểm thử tải (09/12/2026)
- Danh sách / báo cáo có `limit` trong SQL: trả bằng `RowLimit.Ok(ctx, rows, limit)` (header `X-Truncated`) — web tự cảnh báo, không cần sửa màn.
- Tính lại giá xuất: `RebuildAsync(..., recalc: true)` — không kiểm tồn âm (số lượng không đổi). Đường lưu / sửa chứng từ vẫn kiểm.
- Truy vấn kho theo mặt hàng: chỉ mục phủ `ix_stock_item_date_cover` — thêm cột mới vào truy vấn nóng (giá vốn, FIFO) thì cân nhắc thêm vào include.
- Dữ liệu tải: CSDL `erp_load` (giữ lại trên máy dev), sinh / đo bằng `tests/load/*.py` — xem docs/KIEM_THU_TAI.md. Muốn tìm truy vấn chậm:
  `pg_stat_user_tables.seq_tup_read` + tạm `alter system set log_min_duration_statement` (nhớ `reset`).
- CSDL máy chủ: locale `builtin C.UTF-8` (PG17) để `account like 'xxx%'` dùng chỉ mục.
- 10/12: API nén phản hồi (gzip ưu tiên, mức Optimal; trừ `/api/auth`) khi trình duyệt gửi `Accept-Encoding` — kịch bản Python (urllib / http.client)
  không gửi nên vẫn nhận JSON thường. API nhận thân `Content-Encoding: gzip / br` (`UseRequestDecompression`): giới hạn thân áp cho cả phần sau giải nén
  (mặc định 30 MB). Web `download()` tự nén gzip thân JSON ≥ 64 KB (CompressionStream). nginx: gzip cho JS / CSS, `gzip off` ở `/api/`.
  Giới hạn kết xuất: Excel 500.000 dòng, PDF 10.000 dòng (`EXPORT_MAX_ROWS` ở web phải khớp `Excel.MaxRows` / `Pdf.MaxRows`).

## Kiểm tra trước khi khoá sổ (09/12/2026)
- Mục kiểm tra mới: thêm số liệu vào `CloseCheckFacts` (đọc ở `PeriodCloseCheckEndpoints.RunAsync`) và quy tắc vào `CloseCheckRules.Evaluate`
  (mức high / warn / info / ok, `Route` = khoá màn trong registry web). Khoá sổ không chặn ở máy chủ — chỉ ghi tóm tắt vào nhật ký; web bắt xác nhận khi còn mức cao.
- "Giá xuất cần tính lại" do trigger 069 trên `stock_entries` / `item_openings` / `items.cost_method` / `companies.cost_by_warehouse` ghi vào
  `cost_recalc_state.dirty_from` (ngày sớm nhất); tính giá xuất đặt `erp.cost_recalc` để bỏ qua rồi cập nhật bằng `CloseCheckRules.DirtyAfterRecalc`.
- Khoá phiên tính lại (077): phiên tính dài theo dấu "cần tính lại" giữ `RecalcLock.AcquireAsync(kind, companyId)` (advisory 2 số: 77001 giá xuất,
  77002 tỷ giá ghi sổ — số phải khớp hàm SQL) NGAY đầu giao dịch, đọc `conc_seq`; cuối phiên `insert … on conflict do nothing` + `select … for update`,
  conc_seq đổi → `CloseCheckRules.WithConcurrent(next, conc_from)`, đặt conc_from = null. Hàm mark_* lấy khoá chia sẻ: không được → ghi *_pending,
  constraint trigger hoãn áp lúc commit (không giữ khoá dòng trạng thái lâu — tránh deadlock). Thêm loại "cần tính lại" mới thì làm cùng mẫu này.
  Sửa / xoá chứng từ: hàm nạp đầu chứng từ "for update" (VoucherService.LoadHeaderForUpdate, TradeService.LoadHeader) gọi trước
  `RecalcLock.FailFastWhileRecalcAsync` — có phiên tính ở kết nối khác (`pid <> pg_backend_pid()`) thì `set local lock_timeout = '3s'`; lỗi 55P03 →
  409 ở ErrorMiddleware. Đường sửa / xoá chứng từ mới cũng gọi hàm này trước khi khoá dòng.
  Tính giá xuất (10/12) dùng `RecalcLock.AcquireSessionAsync` (khoá theo phiên kết nối, `await using`) và MỖI THÁNG MỘT GIAO DỊCH — mỗi giao dịch đọc
  conc_seq đầu tháng, cuối tháng cập nhật trạng thái như trên với `DirtyAfterRecalc(dirty, m, monthEnd)`. Tỷ giá ghi sổ vẫn một giao dịch (AcquireAsync).
- Trạng thái nghiệp vụ cuối kỳ dạng có kiểu: `PeriodEndService.JobStatesAsync`.
- Hạn dùng theo lô (090): đích danh theo lô thật; mặt hàng khác lô còn tồn suy theo nhập trước xuất trước (`LotExpiryRules`, mọi kho); `TradeEndpoints.LotsAsync` xếp FEFO — mọi chỗ tự chọn lô (nhập Excel, lắp ráp) theo hạn dùng; TL là lô mới mang hạn của lô đã bán.
- Nhập Excel: dòng ví dụ của tệp mẫu dựng THEO VỊ TRÍ cột — cột mới luôn thêm CUỐI danh sách Columns (chèn giữa làm lệch ví dụ; t057 / t074 kiểm).
- Khoản mục phí (096) đi theo dòng chứng từ như vụ việc: voucher_lines → ledger_entries (WriteLedger), bút toán huỷ chép lại.
- Lệnh chi (089): EndToEndId = số chứng từ (ổn định qua các lần xuất); khớp sao kê dùng `bank_statement_lines.client_reference` (camt EndToEndId) ∪ reference.
- TNDN tạm nộp tối thiểu: `CompanySettings.CitPrepayMinPercent` (087, mặc định 80) — dùng ở theo dõi nộp thuế (tách phần thiếu của quyết toán năm, hạn 30/01) và 03/TNDN (H, I).

## Nhận dạng chữ ảnh quét (10/12/2026)
- `OcrService` (singleton): Tesseract CLI cài trên máy chủ (`Ocr:Tesseract`, `Ocr:Tessdata`, `Ocr:Languages` = vie+eng); không có → `Available = false`,
  không lỗi. Ảnh lấy thẳng trong PDF bằng PdfPig (`PageImages`: ảnh lớn nhất / trang, JPEG giữ nguyên, khác → PNG) khi phủ
  ≥ `ScanCoverage` (50%) trang; trang không có ảnh như vậy (PDF vector, chữ đổi thành hình, chỉ có logo) → `RenderPage` dựng bằng PDFium (gói PDFtoImage,
  PNG xám 300 dpi, tối đa 12 triệu điểm ảnh, khoá `RenderLock` — PDFium không an toàn đa luồng; thiếu thư viện gốc → null, không lỗi).
  Gọi tiến trình bằng ArgumentList (không shell), thư mục tạm riêng, giới hạn 30 s / trang. Gói hoá đơn: OCR chỉ khi `PdfText.Read` null,
  tối đa `OcrMax` tệp / `OcrBudget`. Máy dev: winget UB-Mannheim.TesseractOCR + vie.traineddata ở C:/temp/tessdata (biến Ocr__Tesseract, Ocr__Tessdata;
  unit test thật cần ERP_TEST_TESSDATA=C:/temp/tessdata).

## Phân trang phía máy chủ (10/12/2026)
- Bảng rất lớn: API nhận `page, size, sort, dir, f` (JSON lọc theo khoá cột) → `GridQuery.From(ctx.Request)` (null = gọi kiểu cũ, trả đủ) +
  `q.Apply(rows, GridColumn[])` (lọc giống lưới web: không dấu trên chữ hiển thị, số `> < =`; sắp xếp tự nhiên; tổng cột `Total`) → `{ rows, total, totals }`.
  Khoá cột GridColumn phải trùng `key` cột của màn web. Web: `DataGrid remote={{ load, version }}` + `gridParams(q)`; màn báo cáo dùng `useRemoteGrid`.
  Đã áp: account-ledger (dòng số dư đầu kỳ do máy chủ thêm khi phân trang), voucher-register, general-journal (giới hạn 300.000 dòng khi phân trang),
  invoice-payments, voucher-anomalies (đếm theo dấu hiệu trên toàn bộ, tham số rule), danh sách /vouchers, /trade-vouchers (dòng động → `GridQuery.DictColumns`;
  `focus=id` → máy chủ trả trang chứa chứng từ, kết quả có `page`; DataGrid remote `reset` tách khỏi `version` để làm tươi giữ trang). Lật trang không lọc /
  sắp xếp: đường nhanh SQL (count + sum + offset / limit) — account-ledger, /vouchers, /trade-vouchers. `useRemoteGrid().run(p)` nhận tham số mới khi vừa setState.

## Tệp đính kèm (09/12/2026)
- Bảng `attachments` (metadata) + `attachment_data` (nội dung) — truy vấn danh sách / đếm không bao giờ join `attachment_data`.
- Nơi lưu nội dung (086): `attachments.storage` 'db' | 'disk'. Ghi / đọc nội dung CHỈ qua `AttachmentStore` (SaveAsync / ReadAsync — kiểm SHA-256);
  không insert / select `attachment_data` trực tiếp ở chỗ mới. Không xoá tệp trên đĩa trong giao dịch — `SweepAsync` dọn tệp mồ côi sau 1 ngày.
- 099 thêm 's3': `AttachmentStore.Mode` db / disk / s3, `External` (= ngoài CSDL, dùng thay `OnDisk` khi chỉ cần biết "không ở CSDL"). `S3Client` tự ký
  SigV4 (không SDK) — đổi phần ký phải chạy `S3SignerTests` (ví dụ của tài liệu AWS). Khoá S3 = `KeyOf` {đơn vị}/{sha[:2]}/{sha}; dọn kho chỉ xoá khoá
  đúng dạng đó (bucket có thể dùng chung). Khoá truy cập chỉ từ biến môi trường. Thử live: `tests/live/fake_s3.py` + t132.
  Gắn tệp cho đối tượng khác chứng từ: thêm cột khoá ngoại mới (cascade) vào `attachments`, không dùng cặp entity / id chung.
  Chủ tệp (078): `AttachmentOwners` ở `Domain/Attachments.cs` (chứng từ, đơn hàng — quyền chứng từ; tài sản, khế ước vay, đối tượng — quyền danh mục);
  thêm chủ mới = cột khoá ngoại + sửa ràng buộc `attachments_one_owner` (migration mới) + một dòng `AttachmentOwner` + `OWNERS` ở `components/Attachments.tsx`
  + `file_count` ở danh sách. Chỉ chứng từ theo kỳ khoá sổ. Nhật ký: tệp chứng từ entity "voucher", chủ khác theo tên bảng.
  Đề nghị thu / chi (080): chủ `cash_request`; bộ tệp khoá theo trạng thái chủ qua `FrozenSql` (đã gửi duyệt trở đi chỉ xem — hồ sơ người duyệt đã xem không bị
  đổi). Thống kê theo loại chủ dùng `AttachmentOwners.KindSql` / vòng lặp `All` — thêm chủ không phải sửa truy vấn dung lượng.
  Hạn mức dung lượng (080): `company_settings.attachment_quota_mb` (null = không giới hạn; API nhận 0 = bỏ hạn mức, trống = giữ); mọi chỗ ghi `attachments`
  phải gọi `AttachmentEndpoints.QuotaAsync` + `AttachmentRules.QuotaError` (tải lên: chặn; gói hoá đơn: bỏ tệp + cảnh báo). Used của QuotaAsync gồm cả
  `attachment_staging` (gói hoá đơn giữ tạm giữ chỗ, chưa quá 1 ngày): chuyển tệp giữ tạm → đính kèm thì trừ phần giữ tạm của chính các tệp đó.
  Danh mục dùng `CatalogScreen`: đặt `attachments: '<owner>'` ở spec là có cột Tệp + khung tệp (API danh sách phải trả `file_count`).
- Loại tệp nhận + chữ ký + kiểu xem: `AttachmentRules` (thêm loại thì thêm ở đó và `EXTENSIONS` của `components/Attachments.tsx`).
  Không bao giờ nhận HTML / SVG; nội dung trả về với loại từ danh sách cho phép + `nosniff` (web xem qua blob URL cùng gốc).
- Form chứng từ mới: tệp chọn trước khi lưu giữ ở state rồi `finishPending(id, files)` sau khi lưu.
- Tệp tải lên trước khi có chứng từ (gói hoá đơn mua): giữ ở `attachment_staging` theo token (người tải + đơn vị), chuyển sang `attachments`
  trong giao dịch lập chứng từ rồi xoá token; tự dọn sau 1 ngày. Giải nén / ghép tệp hoá đơn: `Domain/InvoiceBundle.cs` (không ghi ra đĩa).
  Ghép theo chữ trong PDF (bước cuối, chỉ khi tên / thư mục không đủ): `InvoiceBundle.ByContent` cần đủ MST người bán + ký hiệu + số hoá đơn; đọc chữ bằng
  `Infrastructure/PdfText` (PdfPig — chỉ đọc; tạo PDF vẫn là PDFsharp-MigraDoc 6.2.4). Giới hạn đọc mỗi lần tải: `PurchaseXmlEndpoints.PdfTextMax` / `PdfTextBudget`.

## Menu trái (09/12/2026)
- Chức năng mới: thêm vào `SCREENS` (registry.tsx) với `group` = nhóm cấp 1; muốn đặt vào nhóm con cấp 2 thì thêm mã vào `SUBGROUP`
  (chỉ tách nhóm từ ~6 chức năng). Thứ tự nhóm / nhóm con theo chức năng đầu tiên trong SCREENS.
- Vùng cuộn dọc dài trong khung giao diện dùng `components/ThinScroll` (vạch mảnh + núm kéo) thay thanh cuộn hệ thống. localStorage:
  `erp.side.closed` (nhóm thu gọn "phân hệ|nhóm[|nhóm con]"), `erp.side.recent` (gần đây mở / thu).
## Phạm vi dữ liệu theo người dùng, xung đột quyền (12/12/2026)
- Phạm vi (164) = `user_data_scopes` (đơn vị × người dùng × kho / mã thống kê / vụ việc). `CompanyScope` nạp phạm vi mỗi yêu cầu (`ctx.DataScope()`,
  `ctx.Scoped()`); người bị giới hạn bị **chặn mặc định** (403) ở mọi endpoint trong nhóm `CompanyScope` không gắn `.ScopeAware()`. Endpoint mới mà người
  bị giới hạn cần dùng: phải lọc / kiểm theo phạm vi rồi mới gắn `.ScopeAware()` — không gắn bừa. Danh sách chọn ngoài phạm vi mà form chứng từ có nạp:
  `.ScopeEmpty()` (trả rỗng); danh mục SimpleCrud đọc được: `SimpleCrud.ScopeReadable` / trả rỗng: `ScopeEmptyTables`.
- Quy tắc "trong phạm vi" có hai nơi phải giữ trùng nhau: hàm SQL `voucher_in_user_scope` / `order_in_user_scope` / `cash_request_in_user_scope`
  (danh sách, chứng từ có sẵn — dùng qua `DataScopeGuard` và hằng `VoucherFilter` / `OrderFilter` với tham số `@scoped`, `@scopeUser`) và
  `DataScopeRules` (dữ liệu nhập, thông báo theo dòng). Sửa một nơi sửa cả nơi kia + `DataScopeTests` + t211.
- Web: `SCOPED_SCREENS` (registry.tsx) = chức năng hiện cho người bị giới hạn; `restricted()` / `dataScope()` (session.ts) nạp từ `/data-scope/me`
  khi vào / đổi đơn vị. Thêm màn vào `SCOPED_SCREENS` thì chạy lại `ui/erp-211-shot.js` (bắt mọi API bị chặn khi mở / lập mới).
- Xung đột quyền: `SodRules.Defaults` (C#) nạp vào `sod_rules` lần đầu đơn vị dùng (`companies.sod_seeded`); quản trị (is_admin) vi phạm mọi quy tắc.
  Chấp nhận rủi ro không tự chấp nhận cho mình. `CatalogSpec.confirmSave` dùng cho cảnh báo trước khi lưu.

## Kiểm soát ngân sách khi phát sinh (12/12/2026)
- Cam kết **không lưu**, tính trực tiếp mỗi lần (`BudgetControlService.CommitmentsAsync`): đề nghị mua `open` chưa bị từ chối (yêu cầu duyệt mới nhất)
  = SL − SL đã lên đơn mua (open / done) − SL đang chờ; đơn mua = SL − SL trên dòng chứng từ ghi sổ (không tính phiếu giao); đề nghị chi submitted /
  approved, hoặc done mà phiếu chưa có / chưa ghi sổ. Tiền = tiền trước thuế × tỷ giá × phần còn / SL. TK của dòng đơn: `BudgetControl.PurchaseAccount`
  (cùng quy tắc ItemInfo: hàng kho → TK kho, dịch vụ → TK chi phí).
- Dòng ngân sách chỉ kiểm dòng chi phí (không kiểm thu nhập 5 / 7); khớp theo tiền tố TK + vụ việc + khoản mục phí (gồm con) + mã thống kê (gồm con).
- `BudgetGate.BeginAsync` đọc mức dùng trước khi ghi, `EnforceAsync` đọc lại sau khi ghi trong **cùng giao dịch**: chặn chỉ khi chế độ block, dòng vượt và
  mức dùng sau > trước (giảm / giữ nguyên không chặn). Lỗi chứa "Vượt ngân sách" (409) → web `saveWithBudgetOverride` hỏi lý do rồi gửi lại
  `budget_override_reason`. Thêm điểm ghi PR / PO / đề nghị chi mới thì phải bọc gate.

## Giao dịch liên kết (166, Nghị định 255/2026/NĐ-CP — thay NĐ 132/2020 + NĐ 20/2025, áp dụng từ kỳ tính thuế 2026)
- Kê khai chỉ từ năm 2026 (`RelatedParty.FirstYear`); năm trước báo lỗi (theo NĐ 132/2020, kê ngoài phần mềm).
- Bên liên kết = `rpt_parties` gắn đối tượng (`rpt_party_partners`, một đối tượng chỉ thuộc một bên). GDLK lấy từ sổ cái theo partner_id (dòng ‖ đầu chứng từ),
  loại KC; chỉ tính khi TK khớp ánh xạ `rpt_account_map` (đầu TK dài nhất theo chiều) **và** TK đối ứng thuộc danh sách thanh toán (`sale_contra` /
  `purchase_contra`) — giá vốn, kết chuyển, gốc cho vay không tính. Chỉnh tay theo dòng chứng từ `rpt_line_overrides` (có lý do) thắng ánh xạ.
- Lãi vay (9.1) = 635 gắn khế ước vay + TK / đối ứng khai thêm; khế ước `loan_contracts.cap_exempt` (điểm c) không chịu khống chế nhưng vẫn ở 9.1.
  8.1 = 515 gắn khế ước cho vay + TK khai. Khấu hao (10) = Có 214 đối ứng 154 / 62 / 632 / 641 / 642. Trần = 30% × (13), (13) ≤ 0 → trần 0 + cảnh báo.
- Chốt ghi `cit_adjustments` quý 4 nguồn `rpt:{năm}:interest` (B4), `rpt:{năm}:arm` (kind `rpt_adjust` → B6), `rpt:{năm}:carry` (B11) + `rpt_interest_usage`;
  dòng nguồn `rpt:` là dòng hệ thống — API điều chỉnh TNDN không cho tạo / sửa / xoá tay. Chốt / bỏ chốt theo thứ tự năm, và bị chặn khi đã có
  `cit_settlements` của năm (xoá phiếu chênh lệch quyết toán trước). Snapshot lúc chốt dùng để báo số liệu đổi sau chốt.

## Giao dịch nội bộ giữa các đơn vị (167)
- Quan hệ `intra_relations` một mỗi cặp đơn vị (A / B; branch: A cấp trên, B trực thuộc), mỗi đối tượng đại diện chỉ một quan hệ. Chứng từ nội bộ = dòng
  `voucher_lines` (không kể fx_adjust) có đối tượng dòng ‖ đầu chứng từ = đối tượng đại diện và ít nhất một vế khớp `intra_account_map` (đầu TK dài nhất).
  Vế nội bộ đổi TK + đảo chiều; vế kia theo `intra_contra_map` (ưu tiên đúng vế `source_dir`), không có thì cùng số TK nếu bên kia có TK chi tiết đó.
- Đồng bộ qua `intra_queue` (trigger câu lệnh insert / delete `ledger_entries` của đơn vị có quan hệ đang dùng) + `IntraWorker`; không gắn vào từng
  đường xoá / sửa chứng từ. Phiếu đối ứng là PK nháp lập bằng `VoucherService.SaveInTxAsync` / `UpdateInTxAsync` (giữ AmountVnd), trong savepoint.
  Phiếu đích không bao giờ sinh đối ứng ngược; phiếu bù trừ (`intra_offsets`) bỏ qua.
- Chữ ký (ngày, tiền tệ, tỷ giá, TK, số tiền từng dòng nội bộ) quyết định cập nhật: đích nháp → cập nhật; đích đã ghi sổ / ghép tay → `changed`; chữ ký
  trở lại như cũ → `ok`. Đích bị xoá tay → `target_deleted`, không tự lập lại (phải bấm Lập lại).
- Biên bản lưu snapshot số dư từng TK hai bên; xác nhận / bù trừ / kết xuất so số dư hiện tại (bỏ phiếu bù trừ của chính biên bản).
- Báo cáo nhiều đơn vị nhận đơn vị nội bộ bằng `unit_key(company)` / `partner_unit_key(partner)` (quan hệ trước, MST sau) — dùng hai hàm này thay so
  `tax_code` khi viết báo cáo nhóm mới.

## Hợp đồng xây dựng (168)
- Một hợp đồng xây dựng = một hợp đồng bán + một vụ việc (unique). Sổ của hợp đồng nhận diện qua **vụ việc trên dòng** hoặc `vouchers.contract_id` (PK không
  gắn được hợp đồng): hoá đơn theo tiến độ = Có − Nợ TK 337; doanh thu theo hoá đơn (thanh toán theo khối lượng) = Có − Nợ 511 (trừ KC); chi phí đã phát sinh
  = Nợ 154 + 62x chưa kết chuyển của vụ việc. Phiếu ghi nhận (PK, dòng có đối tượng khách + vụ việc) luôn bị loại khỏi các số này qua `construction_periods.voucher_id`.
- Kỳ ghi nhận tính **luỹ kế** rồi lập phiếu phần chênh lệch với kỳ trước (âm → đảo vế); chỉ xoá kỳ cuối. Dự toán / chấp thuận khoản thay đổi phải có hiệu
  lực sau kỳ cuối (đoạn 36). Lỗ dự kiến chỉ cảnh báo (VAS 15 không quy định trích trước). Giá vốn theo tỷ lệ không vượt chi phí đã phát sinh.

## Kiểm kê luân phiên (169)
- Biên bản luân phiên là `stocktakes` với `cycle = true` — dùng chung sửa / xử lý chênh lệch của kiểm kê kho; lập đầu biên bản qua `StockEndpoints.CreateHeaderAsync`.
  Đếm mù (`blind`): GET biên bản trả `blind_hidden` và null số sổ sách / đơn giá / chênh lệch khi còn dòng chưa nhập số thực tế.
- Lần đếm gần nhất của mặt hàng × kho = biên bản đã xử lý (luân phiên hoặc toàn kho) có dòng đã nhập số thực tế. Mặt hàng chưa xếp nhóm = C. Lịch dùng
  `CloseChecklistEndpoints.CalendarAsync` (ngày làm việc + ngày nghỉ của đơn vị).
- Mọi ngưỡng / tần suất / dung sai là tham số trong `cycle_count_policies` — không viết cứng; định dạng ngày trong chuỗi C# luôn `dd'/'MM'/'yyyy`.

## Kết nối nhà cung cấp hoá đơn điện tử (170)
- `einvoice_connections` nhiều kết nối / đơn vị; ký hiệu có `connection_id` (null = kết nối mặc định). Một ký hiệu chỉ phát hành qua một kết nối; không đổi kết
  nối / mẫu số của ký hiệu khi đã có hoá đơn phát hành qua nhà cung cấp thật. Mật khẩu chỉ lấy từ biến môi trường tên `secret_env` — không lưu CSDL.
- Thêm nhà cung cấp: lớp cài `IEInvoiceProvider` (Domain/EInvoice.cs, đăng ký trong `EInvoiceProviders.All`); khai báo `NeedsProviderTemplate`, `NeedsAgreement`,
  `FindAsync` (tra theo `transaction_uuid`), `GetSignedXmlAsync`, `TestAsync`.
- Phát hành lỗi không chắc chắn (mạng / hết giờ / 5xx) → ném `EInvoiceUncertainException` (502): hoá đơn `status='error'` giữ `transaction_uuid` + `provider_issued_at`
  = "chưa rõ kết quả"; lần phát hành / huỷ sau phải `FindAsync` trước, không lập lại nháp. Lỗi nghiệp vụ → xoá mã giao dịch.
- `ErpException` không còn sealed (để kế thừa). `provider_xml` = XML đã ký của nhà cung cấp, `/xml` và email ưu tiên bản này.
- Giờ gửi nhà cung cấp theo UTC+7: ngày lập trong quá khứ → 23:59:59 ngày đó; hôm nay → giờ hiện tại.
- (171) Hoá đơn "đã thanh toán" (gửi nhà cung cấp) = mọi chứng từ của hoá đơn đã ghi sổ và Nợ 111 / 112 hoặc phần còn nợ theo `DebtEndpoints.AgingAsync` = 0;
  chỉ hoá đơn gốc / thay thế còn hiệu lực; `provider_paid` = trạng thái đã gửi lần cuối (null = không theo dõi), chỉ gửi khi khác. PDF nhà cung cấp chỉ dùng khi
  hoá đơn còn hiệu lực. Tham số đồng bộ lưu qua `/einvoice/sync-settings` riêng — đừng gộp vào PUT `/einvoice/settings` (màn / kịch bản cũ gửi đè).
  `EInvoiceService` là partial (EInvoiceEndpoints.cs + EInvoiceSync.cs); sự kiện của tiến trình nền ghi `user_id` null, không ghi lần tra không đổi.

## Xử lý hoá đơn đã lập sai — NĐ 254/2026 + TT 91/2026 (172)
- Căn cứ hiện hành từ 01/7/2026: Nghị định 254/2026/NĐ-CP + Thông tư 91/2026/TT-BTC (thay NĐ 123/2020, NĐ 70/2025, TT 32/2025). Không còn **huỷ** hoá đơn đã
  phát hành: `CancelAsync` trả 409 khi hôm nay ≥ `ErrorNoticeRules.Tt91From`; chỉ bỏ nháp / lỗi. Kịch bản cần hoá đơn đã huỷ → giả dữ liệu cũ bằng SQL.
- 04/SS-HĐĐT theo ngày thông báo: < 01/6/2025 mẫu TT 78 (cancel/adjust/replace/explain, có XML); ≥ 01/6/2025 mẫu 9 cột (notify = loại 1, explain = loại 2),
  XML 2.1.1 theo QĐ 1233/QĐ-CT (Loai 1/2 = cột 8, không còn TCTBao) + Excel `/xlsx`.

## Phiên đăng nhập (181)
- Nhận diện trang đăng nhập dùng logo Cánh Buồm Đỏ lưu trong web và font Be Vietnam Pro cho tiêu đề. Ảnh WebP gốc được hòa với nền trang bằng CSS.
- Cụm điều khiển phối cảnh và mô tả phân khu ở cột đăng nhập trên màn hình rộng, ở dưới ảnh khi chiều rộng tối đa 900px.
- `LoginFactory` hiển thị sáu phân khu trên phối cảnh WebP có hiệu ứng nghiêng. Hiệu ứng mặc định dừng theo tùy chọn giảm chuyển động. `ForgotPasswordDialog` dùng thông tin công khai `/api/support` để mở trình soạn email hoặc gọi hotline. Quản trị viên xử lý yêu cầu bằng chức năng đặt lại mật khẩu ở màn Người dùng.
- Token mang claim `sid` = `login_sessions.sid`; `SessionGuard.CheckAsync` chạy ở JwtBearer OnTokenValidated (đệm 15 giây / sid, last_seen mỗi 60 giây) — thu hồi
  phiên luôn qua `SessionGuard.RevokeUserAsync` / cập nhật login_sessions rồi `Invalidate` để có hiệu lực ngay trên máy chủ này. 401 trả `{message, code:
  "session_ended"}`; web lưu message vào sessionStorage `erp.logoutReason`, màn đăng nhập hiện một lần. Thời hạn token = `login_policy.session_hours` (Jwt:Hours
  không dùng nữa). Khoá do đăng nhập sai: `users.locked_at / locked_until` (null = chờ quản trị), trả 423. IP lấy qua ForwardedHeaders (proxy loopback).

## Xác thực 2 lớp (182)
- Chính sách ở `login_policy.mfa_*`, đọc qua `SessionGuard.MfaPolicyAsync` (đệm 15 giây, `InvalidatePolicy` xoá cả hai). Quy tắc thuần ở `Domain/Mfa.cs`
  (`MfaRules.Required` = đã cài + cho ứng dụng → luôn hỏi trừ khi tắt; chưa cài → `Mandatory`). Mọi đường cấp phiên đi qua `SystemEndpoints.IssueSessionAsync`
  (đừng chèn phiên trực tiếp). Bí mật TOTP mã hoá bằng `MfaService.Protect` (Data Protection purpose "ScarletSails.Erp.Mfa.v1") — mất khoá → 409, quản trị đặt lại.
  Mã thử thách / mã email / mã thiết bị / mã khôi phục chỉ lưu SHA-256. Mã sai cộng `users.failed_count` (cùng ngưỡng khoá). Lỗi 410 = thử thách hết hạn → web quay về
  bước mật khẩu. Gửi mã email bằng cấu hình thư của `mfa_mail_company_id` (Mailer kind `mfa-code`).
- **Dapper: không dựng record positional có tham số mảng (`int[]`, `string[]`) hoặc `int?` lệch kiểu** — dùng lớp có setter hoặc đọc dynamic.
- Hộp thoại render trong `header.topbar` thừa hưởng màu chữ trắng nếu không đặt màu — `.dlg` đã đặt `color: var(--text)`.

## Quản trị AI (183)
- Mọi lời gọi mô hình đi qua `AiGateway` (`ResolveAsync` → `GuardAsync` → `CallAsync` → `LogAsync`); đừng tạo client Anthropic / HttpClient riêng trong tính năng.
  Khối tin nhắn dùng dạng chuẩn Anthropic (text / tool_use / tool_result / thinking); đường chat completions tự đổi qua lại. Chức năng mới thêm vào
  `AiRules.FeatureLabels` + ràng buộc `ai_usage.feature` (migration mới).
- Thứ tự nhà cung cấp: dòng `ai_providers` của đơn vị (is_active) → dòng company_id null → `Assistant:*` (nguồn "config"). Khoá mã hoá purpose
  "ScarletSails.Erp.AiKey.v1"; API không bao giờ trả khoá, nhật ký kiểm toán không ghi khoá.
- SDK Anthropic 13: `ClientOptions.ApiKey` gửi `Authorization: Bearer` — máy chủ giả / proxy phải nhận Bearer.
- Hạn mức: `ai_user_quotas.monthly_tokens` null = theo mặc định `ai_settings`, 0 = không giới hạn; tính theo tháng dương lịch: tổng token `ai_usage` của người dùng (mọi chức năng, kể cả kiểm tra kết nối).

## SSO OpenID Connect (190)
- Luồng ở `SsoEndpoints.MapPublic` (start → callback → complete) + `SsoService`. Không đặt token phiên / câu báo lỗi trên địa chỉ trang: callback luôn chuyển về
  `/#/sso?ticket=` (sso_tickets, băm SHA-256, 2 phút, một lần, cùng IP); trang đăng nhập web đổi mã ở `/auth/sso/complete`.
- Cấp phiên qua `IssueSessionAsync(..., "sso", ...)` — bỏ 2 lớp ERP (người dùng chọn tin nhà cung cấp), bỏ bắt đổi mật khẩu; IP kiểm trong đó.
- Nhận người dùng theo `sso_links` (provider, sub) trước, rồi mới khớp email / tên đăng nhập (đúng một tài khoản). Không bao giờ tự tạo tài khoản.
- Kiểm id_token bằng `JsonWebTokenHandler` + JWKS từ `ConfigurationManager` (cache theo nhà cung cấp + authority, `Forget` khi lưu). http:// chỉ nhận cho địa chỉ loopback.
- Redirect URI = `App:PublicBaseUrl` hoặc scheme + Host của yêu cầu (nginx giữ Host, Vite dev `changeOrigin: false`).
- Kiểm thử: `tests/live/fake_oidc.py <cổng> <điều khiển.json> <log.jsonl>` (mode: deny / bad_sig / wrong_aud / wrong_iss / expired / bad_nonce / token_error / no_id_token).

## Đăng nhập LDAP / AD (189)
- `LdapService.TryLoginAsync` chạy TRƯỚC tìm người dùng cục bộ trong `/auth/login`: Fallback (tắt / không có trên thư mục → mật khẩu ERP), Ok, InvalidPassword,
  NotLinked, Disabled, Unreachable. Callback `beforeBind` kiểm khoá ERP trước khi gửi mật khẩu người dùng lên AD — giữ thứ tự này.
- Máy chủ sập: quản trị đang hoạt động luôn vào được bằng mật khẩu ERP (break-glass); người khác chỉ khi `allow_local_fallback`.
- Phương thức phiên: 'ldap', 'ldap-mfa-<totp|email|recovery>', 'ldap-trusted-device' (SSO sẽ là 'sso…'). `mfa_challenges.first_factor` ghi yếu tố đầu.
  Phiên bắt đầu bằng 'ldap' / 'sso' bỏ qua bắt đổi mật khẩu ERP trong `IssueSessionAsync`, và `/auth/me/password` trả `external` (không nhắc hết hạn).
- Mật khẩu bind mã hoá bằng protector "ScarletSails.Erp.Ldap.v1", không bao giờ trả ra API. Giá trị đưa vào bộ lọc phải qua `LdapRules.EscapeFilter`.
- Kiểm thử dùng `tests/live/fake_ldap.py <cổng> <thư mục.json> <log.jsonl>` (BER tự viết, đọc lại tệp thư mục mỗi yêu cầu).

## Giới hạn IP (188)
- `IpAccessGuard` (singleton, giữ 15 giây): `AllowedAsync` khi đăng nhập — gọi trong `/auth/login` (sau mật khẩu đúng) và trong `IssueSessionAsync`
  (mọi đường cấp phiên, kể cả LDAP / SSO sau này: cứ đi qua `IssueSessionAsync` là được kiểm); `AllowedForUserAsync` ở mỗi yêu cầu (OnTokenValidated) — ngoài dải
  thì `SessionGuard.RevokeSidAsync(sid, "ip")`. Không cho lưu chính sách chặn chính người lưu. Khẩn cấp: `IpAccess__Disabled=true` hoặc SQL tắt `login_policy.ip_enabled`.
- IP người dùng = `RemoteIpAddress` sau `UseForwardedHeaders` (chỉ tin proxy loopback, lấy giá trị X-Forwarded-For cuối). Thêm tầng proxy khác phải khai KnownNetworks.
  Kịch bản live giả IP bằng header X-Forwarded-For (script chạy trên localhost).

## Trả lời dạng luồng (187)
- `AiGateway.CallAsync(..., stream: AiStreamObserver)` gọi dạng luồng cho cả hai chuẩn; kết quả cuối (`AiTurn`) giống gọi thường. Claude: gom sự kiện thô `ev.Json`
  bằng `AnthropicStreamAccumulator` (giữ mọi loại khối, thinking + chữ ký, bỏ khối không phải text trước khối fallback cuối); OpenAI: `OpenAiStreamAccumulator` → `FromOpenAi`.
- `AssistantService.ChatAsync(..., sink)`: một đường cho cả `/assistant/chat` và `/assistant/chat/stream` (SSE: start / delta / reset / tool / tool_done / done / error).
  Chữ đang chảy đổi [ĐT:mã] bằng `StreamUnmasker` (giữ mã bị cắt giữa hai đoạn). Luồng chỉ mở ở sự kiện start — lỗi trước đó vẫn là JSON `{message}`.
- Dừng = client huỷ yêu cầu (RequestAborted): lưu phần đã viết (bản che) + "(Đã dừng.)", khép tool_use dở bằng tool_result lỗi, nhật ký `cancelled`; lưu bằng
  `CancellationToken.None`. Web dùng `postStream` (lib/api.ts) — đọc SSE qua fetch, không dùng EventSource (cần header đăng nhập + POST).

## Cấu hình trợ lý + kho kiến thức (186)
- Chỉ dẫn hệ thống hỏi đáp = quy tắc cố định (`SystemPrompt`) + `PrivacyNote` + `ConfigNote` (kho kiến thức, tài liệu ghim, hướng dẫn chung / đơn vị) — phần quản trị
  nhập luôn đặt SAU và ghi là cấp dưới; mọi phần đều qua `AiMasker`. Thêm quy tắc an toàn mới thì đặt trong `SystemPrompt`, không đặt trong hướng dẫn quản trị.
- Công cụ trong một lượt = `AssistantService.UsableTools` (quyền − tắt − kho trống). `tools.total` ở trạng thái tính như người đủ quyền.
- Đọc tệp người dùng tải lên làm tài liệu: `KnowledgeBase.Extract` (XmlReader cấm DTD; không thêm thư viện Office).

## Bảo vệ dữ liệu AI (185)
- **Công cụ trợ lý mới phải khai báo quyền** trong `AssistantTools.ToolPerms` (không khai báo → chỉ sys.admin). Chỉ gửi công cụ có quyền; `RunAsync(allowed)` chặn lại.
- Mọi dữ liệu gửi mô hình đi qua `AiMasker` (lấy bằng `AiGateway.MaskerAsync`): chữ → `MaskText`, JSON → `MaskJson` (chỉ giá trị chuỗi); câu trả lời → `Unmask`;
  đầu vào công cụ → `ToolInput` ([ĐT:mã] → mã). Câu hỏi qua `AiGateway.BlockCheckAsync` trước khi gọi. Ghi `masked` vào `LogAsync`.
- Lưu hội thoại: `content` (gửi lại mô hình) là bản đã che, `display` là bản người dùng thấy.

## Ủy nhiệm lập hoá đơn — mục 6 01/ĐKTĐ-HĐĐT (180)
- `einvoice_registrations.delegation_role` null (tờ khai thường) / delegator (LDKUNhiem 1) / receiver (2), check chỉ với kind = change; `delegations jsonb`
  (`EInvoiceDelegation`: tên loại HĐ, mẫu 1–9, ký hiệu 6 ký tự, MST / số định danh + tên bên còn lại, mục đích, từ / đến ngày, phương thức thanh toán — mọi cột bắt
  buộc theo QĐ 1233 mục I.2). `Validate` / `BuildXml` rẽ sang `ValidateDelegation` / `BuildDelegationXml` khi có vai trò. **Mọi truy vấn "tờ khai đã chấp nhận
  hiện hành" phải lọc `delegation_role is null`** (AcceptedAsync, 01/TH-HĐĐT defaults, chứng thư sắp hết hạn). Params xoá mục 1–4, 7, 8 của tờ khai ủy nhiệm.

## Sổ thông báo của cơ quan thuế (179)
- `einvoice_tax_notices` (form tndt / dkdt / ssdt / rsdt / ktdl / bstt / nsd / sd / sdps / ktt / other — mẫu Phụ lục IV TT 91) + `einvoice_tax_notice_lines`
  (hoá đơn nêu trên thông báo, khớp `einvoice_id` theo mẫu + ký hiệu + số). `TaxNoticeRules` (EInvoiceTaxNotice.cs): hạn RSĐT = ngày nhận + 2 (mẫu 01/TB-RSĐT),
  BSTT bắt buộc nhập hạn theo thông báo; trạng thái open khi mẫu phải xử lý (rsdt, bstt, ktt) hoặc kết quả rejected; RSĐT trả lời = 04/SS loại 2 gắn
  `reply_error_notice_id` ở trạng thái sent / accepted (hiển thị "replied"). `IssueAsync` gọi `StopErrorAsync`: 01/TB-NSD đang hiệu lực (scope all / cash_register
  với ký hiệu M) chặn 409, trừ khi có 01/TB-SD hiệu lực từ sau thời điểm ngừng. Danh sách gộp kết quả 01/ĐKTĐ, 04/SS, 01/TH-HĐĐT (chỉ đọc). Việc cần làm `einvoice-tax-notice`.

## Căn cứ với người mua khi xử lý hoá đơn lập sai (178)
- `einvoices.buyer_ack_kind` agreement / notice / website / platform + `agreement_desc` / `agreement_date` (số / nội dung, ngày). `BuyerAckRules` (EInvoice.cs):
  bắt buộc khi hoá đơn xử lý có lý do 13 / 14 (bảng kê 01/BK-ĐCTT: lý do của bảng kê; không ghi lý do: mặc định theo loại), trừ mẫu 6 và ký hiệu (mới hoặc bị xử lý)
  `summary_transfer`; platform không cần số / ngày. Ngày căn cứ ≤ ngày lập hoá đơn xử lý, ≥ ngày lập hoá đơn bị xử lý (một hoá đơn). Không tự suy loại người mua —
  người dùng chọn (UI gợi ý thoả thuận khi khách có MST). Chỉ gửi `agreement_desc` (không loại) = agreement (tương thích cũ). Viettel `NeedsAgreement` vẫn đòi
  văn bản cho mọi hoá đơn xử lý (yêu cầu của nhà cung cấp).
- Bảng kê chiết khấu thương mại (điểm b khoản 5 Điều 10): `GET /rebates/settlements/{sid}/list.xlsx` (RebateListExport.cs) — chỉ bên bán + cách adjust;
  Thông tư không ban hành mẫu → chỉ số hoá đơn (ký hiệu mẫu số, ký hiệu, số, ngày — hoá đơn điện tử còn hiệu lực, không có thì số trên chứng từ), tiền, thuế điều chỉnh.

## Bảng tổng hợp 01/TH-HĐĐT (177)
- Hoá đơn lên bảng = ký hiệu `summary_transfer` (K, mẫu 1 / 2) + đã cấp số + trạng thái sent / issued / accepted / replaced, theo ngày lập; một hoá đơn chỉ ở một bảng
  còn hiệu lực (bảng `rejected` không tính). Dòng bảng là bản chụp (không tính lại khi xem) — bảng nháp dùng "Lập lại". Lần đầu / bổ sung tính theo kỳ + loại tiền
  (bỏ bảng không tiếp nhận); `seq_no` đánh trong kỳ, không dùng lại. Hoá đơn có `error_list_id` không vào bảng chung — bảng riêng (`error_list_id` trên bảng).

## Phiếu xuất kho điện tử (176)
- Mẫu số 6 (03/XKNB chữ N, 04/HGĐL chữ B) đi chung bảng `einvoices` (voucher_id = phiếu CK), thông tin vận chuyển ở `einvoices.transport` (jsonb snake_case);
  XML / PDF / kiểm tra ở `EInvoiceStockRules` + `RenderStock`, không qua `EInvoiceDoc` (chỉ dùng `Shell` để gửi nhà cung cấp). Loại phiếu theo kho nhận
  (inventory_account 157). Chỉ thay thế, không điều chỉnh. Nhà cung cấp mới phải bật `SupportsStockTransfer` khi có tài liệu gửi mẫu 6.
- Danh sách hoá đơn bán (`/einvoices`) chỉ lấy HD / TL — đừng lẫn CK.

## Bảng kê hoá đơn đã lập sai 01/BK-ĐCTT (174)
- Hoá đơn xử lý theo bảng kê: `einvoices.error_list_id`, `kind` replace / adjust, `related_id` null; quan hệ dựng bằng `EInvoiceService.ListRelationOf` →
  `EInvoiceDoc.Listed` (XML TCHDon 3 / 4 + SBKCLQuan / NBKCLQuan, không có KHMSHDCLQuan…). Kiểm "đang có bản thay thế" dùng `PendingReplaceSql` (cả đơn lẻ lẫn bảng kê).
- Nhà cung cấp chỉ gửi được khi `IEInvoiceProvider.SupportsListedInvoices` (sandbox); thêm nhà cung cấp mới phải có tài liệu cách gửi TCHDon 3 / 4.
- Số liệu bảng kê không lưu: tính lại từ XML hoá đơn lập sai + chứng từ hiện tại mỗi lần xem / tải (`ErrorListRowsAsync`).

## Định dạng XML 2.1.1 — QĐ 1233/QĐ-CT ngày 27/8/2026 (173)
- Nguồn: Quyết định 1233/QĐ-CT của Cục Thuế (thay QĐ 1306/QĐ-CT; 2.1.0 được nhận đến hết 31/12/2026). `EInvoiceRules.FormatVersion` = 2.1.1 cho hoá
  đơn + 04/SS; (module "Hoá đơn" `invoice` trên thanh bên gom màn HĐĐT + hoá đơn đầu vào, giữ khoá màn
  `sales/…` / `purchase/…` cũ — thêm màn hoá đơn mới thì đặt module `invoice`, chèn đúng nhóm trong khối "Hoá đơn" của registry.) Tờ khai 01/ĐKTĐ dùng hằng riêng `EInvoiceRegistrationRules.FormatVersion` (2.1.1 từ 175; tờ khai lập trước 01/7/2026 giữ
  `LegacyFormatVersion` 2.1.0 + mẫu cũ — `IsLegacy(regDate)` chọn bộ kiểm tra / XML; mẫu mới: thời hạn chứng thư kiểu ngày giờ, data_modes chọn nhiều thay data_mode). Đổi thẻ XML → đọc lại QĐ 1233, đừng nhớ.
- Loại hoá đơn (LHDCLQuan / LADHDDT, Phụ lục VI) theo ngày lập: < 01/7/2026 = 1, từ đó = 5 (`EInvoiceRules.LegalType`). Lý do điều chỉnh / thay thế
  LDDCTThe — `EInvoiceAdjustReasons` (Phụ lục XVII), lưu `einvoices.adjust_reason`; lập lại bản nháp giữ mã đã chọn.

## Chính sách mật khẩu (184)
- Mọi chỗ đặt mật khẩu dùng `PasswordRules.Check` (quy tắc) + `PasswordPolicyEndpoints.EnsureNewAsync` (không dùng lại, cần CSDL) + `PasswordPolicyEndpoints.SetAsync`
  (lưu băm cũ vào lịch sử, mốc đổi, cờ phải đổi) — đừng `update users set password_hash` trực tiếp.
- Bắt đổi mật khẩu kiểm trong `SystemEndpoints.IssueSessionAsync` (`LoginUser.MustChangePassword`) nên áp cho mọi đường đăng nhập; đường mới cấp phiên phải đi qua hàm này.
- POST / PUT `/users`: `must_change_password` bỏ trống = theo `pw_force_change` (mặc định bật) khi có đặt mật khẩu. **Kịch bản live tạo người dùng rồi đăng nhập bằng
  mật khẩu đó phải gửi `"must_change_password": False`.**
- Hết hạn / không đạt chính sách chỉ nhắc (quyết định người dùng 13/12) — không chặn đăng nhập. `password_policy_ok` cập nhật ở mỗi lần đăng nhập bằng mật khẩu.

## Nhật ký thay đổi theo trường (191)
- Ghi bằng trigger `erp_change_log()` (AFTER I/U/D FOR EACH ROW) — mọi đường ghi đều được ghi. Bảng mới cần nhật ký: migration mới
  `create trigger trg_change_log after insert or update or delete on X for each row execute function erp_change_log('<cột khoá>', '<cột cha>', '<bảng cha>')`,
  rồi thêm nhãn bảng / trường và quyền xem ở `ChangeLogRules` (TableLabels, FieldLabels, ViewPermission; bảng không có trong ViewPermission → 404).
- Ai / đơn vị / nguồn: `Db.OpenAsync` luôn `set_config('erp.user_id'|'erp.company_id'|'erp.source', …, false)` theo HttpContext hiện tại — kết nối mở ngoài yêu cầu
  (tiến trình nền) ghi người rỗng. Không mở kết nối Npgsql trực tiếp ngoài `Db` nếu muốn ghi đúng người.
- Không ghi: cột hệ thống (created/updated/posted_*, last_login_at, failed_count, locked_*…) và cột `%_enc` / `%_hash` / `%secret%` — cột bí mật mới phải đặt tên theo quy ước này.
- Dòng con (voucher_lines, trade_lines, order_lines…) lưu kiểu xoá hết rồi thêm lại: hiển thị ghép theo line_no (`ChangeLogRules.Collapse`).
- Mặc định giữ mãi; `change_log_settings.retention_years` > 0 thì ChangeLogPurgeWorker xoá phần quá hạn.

## Động cơ báo cáo chung (đợt 2 module Báo cáo)
- Báo cáo phân tích mới = một `EngineReport` trong `Features/ReportEngineSources.cs` + dòng ReportCatalog (route `/report-engine/<mã>/run`, tên = Title — unit test kiểm)
  + registry web `<ReportEngineScreen code=...>` (nhóm "Báo cáo phân tích") + biểu tượng. Endpoint tự đăng ký theo `ReportEngineSources.All`.
- Câu nguồn trả cột thô từng dòng, tham số @companyId / @from / @to / @draft / @f_<mã lọc>; biểu thức chiều / chỉ tiêu / cột chi tiết viết trên bí danh `b.`. Không ghép giá
  trị người dùng vào SQL — chỉ mã đã khai. Chỉ tiêu tỷ lệ / bình quân dùng Calc (tính lại từ tổng), không cộng.
- Số liệu phải khớp báo cáo có sẵn cùng nội dung (t240 đối chiếu); P&L bỏ voucher_type 'KC'. Nguồn tính bằng C# (Loader) tự xử lý lọc và trả dict theo khoá Key/Text/Sum.
- Sắp xếp / Top N làm ở ReportEngineRules.Build sau khi lấy dữ liệu (không ORDER BY chỉ tiêu ở SQL — Calc chỉ có sau khi cộng); dòng gộp kind "other"; TỔNG CỘNG luôn trên mọi lá.
- So sánh kỳ: chạy nguồn lần hai với kỳ so sánh, ghép lá theo (K1, K2) vào khoá "~mã" của Values (ReportEngineRules.Merge); cột cmp / cmp_diff / cmp_pct thêm ở Build.
  Chiều thời gian phải khai Time: true (khoá khác giữa hai kỳ → chặn so sánh). Kỳ tự chọn: compare=custom + cmp_from / cmp_to. Chiều Time phải có khoá "YYYY-MM" (so sánh kỳ dời tháng — ShiftMonths). Nhiều chỉ tiêu so sánh: cmp_measure="a,b" — chỉ tiêu đầu mã cột cmp / cmp_diff / cmp_pct, sau đó cmp.<mã>…. Kiểm tra trước khi xuất nhận cùng tham số so sánh, xét cả kỳ so sánh (ComparePeriod dùng chung). Khấu hao / phân bổ "đã chạy" = có dòng period_jobs của tháng (kể cả không phát sinh); báo cáo có số luỹ kế khai FromStart. Lần chạy cũ = PeriodEndService.StaleMonthsAsync (so chữ ký bút toán như màn Thực hiện cuối kỳ). Đối chiếu sổ cái dùng chung PeriodCloseCheckEndpoints.StockGapsAsync / PartnerMissingAsync — sửa một nơi. "Không hỏi lại" lưu sessionStorage erp.engine.ack theo khoá mục cảnh báo (khoá mục mới → hỏi lại).
- Màn hình /run giới hạn 20.000 dòng; POST /report-engine/<mã>/xlsx chạy lại cùng tham số với Excel.MaxRows — tham số đọc chung qua ParseRequest. Báo cáo phân tích mới
  cần khai các đường dẫn run, xlsx, check trong ReportCatalog (unit test kiểm).
- Menu Báo cáo có mục "Nhóm báo cáo" dựng từ MODULES (`report/group/<phân hệ>`) — phân hệ mới tự có nhóm; ẩn khi không có báo cáo xem được. Mỗi nhóm xổ ra báo cáo con (Shell, trạng thái localStorage `erp.side.repOpen`).
- Kiểm tra trước khi xuất: báo cáo khai `Checks` (+ `DraftTypes`) theo nguồn số liệu; quy tắc ở ReportEngineRules.Check (thuần, unit test), số liệu ở CheckFactsAsync. Web hỏi lại
  khi có mục warn / high; info không chặn.
- Lựa chọn cột (ẩn / thứ tự) lưu theo tài khoản ở `report_column_prefs` (196, theo người dùng, dùng chung mọi đơn vị) qua GET / PUT / DELETE
  `/report-engine/prefs?code=` — không khai ReportCatalog (thiết lập cá nhân, không qua cổng / nhật ký báo cáo). Máy chủ lọc mã cột lạ (ReportEngineRules.ColumnPrefs),
  chặn ẩn hết chỉ tiêu; lưu rỗng = xoá. Web giữ bản đệm `erp.engine.cols.<user id>.<mã>`; khoá cũ `erp.engine.cols.<mã>` được đẩy lên một lần rồi bỏ.
- Mẫu điều kiện lọc (saved_filters.payload) chở phần ngoài điều kiện lọc dưới khoá `_cols` (ReportFrame `PRESET_EXTRA` / `splitPreset`, prop `presetExtra`) —
  không bao giờ vào params. Áp mẫu có `_cols` = dùng bộ cột đó và lưu theo tài khoản; mẫu không có giữ cột đang dùng. Mẫu áp lúc gắn màn (từ Trung tâm báo cáo)
  chạy trước hiệu ứng nạp cột của màn cha → cờ `colsFromPreset` để không bị nạp đè.
- Xuất nền (197): cùng đường dẫn POST /report-engine/<mã>/xlsx với `background: true` (cổng 195 / nhật ký xuất như xuất ngay) → dòng `report_exports`;
  ReportExportWorker nhận việc bằng FOR UPDATE SKIP LOCKED (nhiều máy chủ được), chạy `ReportEngineEndpoints.ExportAsync` (dùng chung với xuất ngay — chỉ cần companyId,
  không HttpContext). Tải `/report-engine/exports/<id>/file` chỉ chủ việc + đúng đơn vị, xét lại quyền xuất. Máy chủ dừng giữa chừng → việc trả về hàng chờ;
  chết đột ngột → tác vụ dọn báo lỗi sau TimeoutMinutes + 5. Web: `lib/exportJobs.ts` (queueExport, useExportWatcher ở Shell — chỉ thẻ đưa việc vào mới tự tải về).
- CSV (198): cùng POST .../xlsx với `format: "csv"` (chỉ kèm `background: true`). RFC 4180, UTF-8 BOM, số bất biến không phân cách nghìn, ngày yyyy-MM-dd,
  ô chữ đầu = + - @ thêm dấu ' (chặn công thức). Liệt kê từng dòng (ReportEngineCsv.Streamable: nguồn SQL, không cộng nhóm / so sánh / sắp theo chỉ tiêu) đọc luồng
  BuildSql tới CsvMaxRows, cộng dồn TỔNG CỘNG; còn lại dựng như Excel + cột "Loại dòng". Tệp tạm → zip khi > CsvZipAboveMB; `file_ext` xlsx | csv | zip.
- PDF nhiều tệp (199): `format: "pdf"` chỉ xuất nền; dựng như Excel (500.000 dòng) rồi chia ReportExportRules.Parts theo PdfRowsPerFile, mỗi phần Pdf.WriteTable với
  tiêu đề phụ "Phần i / n — dòng a – b / tổng"; 1 phần → .pdf, nhiều → zip ("<tên> - phần 01 của n.pdf"). Định dạng của việc đọc từ `request->>'format'`
  (file_ext chỉ là đuôi tệp kết quả — zip dùng chung CSV / PDF). Dựng PDF chạy Task.Run trong worker để quá hạn / huỷ trả việc về được.
- CSV có `csv_style`: standard (RFC 4180) | excel-vn (; + dấu phẩy thập phân + dd/MM/yyyy) — `ReportEngineCsv.CsvStyle`.

## Trung tâm báo cáo / phân quyền từng báo cáo (195)
- Màn báo cáo mới: thêm vào `Domain/ReportCatalog.Data.cs` (mã = khoá màn hình, phân hệ / quyền đúng registry — unit test kiểm) kèm đường dẫn API **riêng** của báo cáo
  (đúng như web gọi, `{x}` = tham số). Không khai danh mục dùng chung / thao tác ghi: tắt báo cáo sẽ chặn mọi endpoint khai cho nó. Màn nghiệp vụ dùng chung một endpoint báo
  cáo thì chặn theo báo cáo đó (vd /payroll/employees khi in bảng lương chi tiết cần quyền Bảng thanh toán tiền lương).
- Máy chủ dò endpoint lúc chạy (`ReportGate`, chỉ GET trừ đường dẫn xuất); đường dẫn không dò được hiện ở /admin/report-center `unresolved` (t239 kiểm rỗng).
- Web gửi `X-Screen` (khoá màn đang mở) ở mọi yêu cầu — dùng cho xuất chung /export/* và nhật ký; không dựa vào header này cho bảo mật số liệu.
- Web gửi `X-Erp-Device` (mã thiết bị ngẫu nhiên, localStorage `erp.device`) ở các yêu cầu /auth/* — máy chủ băm SHA-256 lưu `login_devices` (212) để báo đăng nhập từ thiết bị mới; chỉ để cảnh báo, không phải yếu tố xác thực.
- Công cụ AI cùng số liệu với báo cáo bảo mật: quyền dạng `report:<mã báo cáo>` trong `AssistantTools.ToolPerms`; nơi gọi truyền `ReportGate.CanAsync(...)` thay `HasPerm`.
- Dapper không dựng record có tham số mảng (int[] → System.Array): đọc qua lớp có thuộc tính rồi đổi sang record.

## Lịch sử nhập dữ liệu (194)
- Điểm nhập tệp mới (Excel / XML / sao kê…) gắn `.RecordImport(nguồn, ImportShape, ...)` (Features/ImportHistoryEndpoints.cs) và khai nguồn ở `ImportHistoryRules.Sources`
  (tên, màn web, loại chứng từ hoàn tác được). Kết quả trả về phải theo một dạng trong `ImportShape` (hoặc thêm dạng + unit test) — bộ lọc đọc kết quả, không sửa luồng nhập.
  Điểm nhập lấy tệp không qua form (ghép phần…) gọi `ImportCapture.SetFiles`.
- Chứng từ hoàn tác được phải trả `voucher_id` trong kết quả khi đã ghi; dấu trạng thái (`ImportHistoryService.FingerprintAsync`) khác lúc nhập → hoàn tác bỏ qua. Thêm loại
  bản ghi hoàn tác được = thêm doc_kind (migration đổi check) + dấu trạng thái + nhánh xoá theo đúng luồng xoá thường.
- Tệp gốc dùng chung kho tệp đính kèm theo SHA-256: đổi `AttachmentStore.SweepAsync` thì giữ phần union import_runs (file_deleted_at is null).

## Vận hành hệ thống / tác vụ nền (193)
- Tác vụ nền mới KHÔNG viết BackgroundService riêng: thêm `JobDef` vào `JobRegistry` (Features/OpsJobs.cs) — chu kỳ thật lấy qua `JobControl.Interval(def)` (màn hình có thể đặt chu kỳ riêng / tạm dừng — 213; không đọc `def.Interval` trực tiếp khi cần chu kỳ đang áp dụng); khoá cấu hình bật / chu kỳ, độ trễ khởi động, LogEveryRun
  (false cho tác vụ chạy dày < 5 phút), tên logger (nhật ký lỗi gom theo tên này), `Work` trả `JobResult(số việc, câu tóm tắt, số lỗi, câu lỗi)`. Lỗi: ném ngoại lệ hoặc
  trả Errors > 0; JobRunner ghi job_status / job_runs và LogError. Tác vụ của chính nhật ký lỗi / theo dõi dùng QuietErrors (LogWarning).
- Sao lưu / khôi phục thử do script máy chủ chạy (deploy/backup-db.sh, restore-drill.sh) và tự ghi `ops_backup_runs` — API không chạy pg_dump. Đổi cột ops_backup_runs
  thì sửa cả hai script. Giá trị chữ đưa vào SQL qua stdin với hàm `q` (nhân đôi dấu nháy), không qua `psql -v` (Windows hỏng chữ có dấu).
- Tên trường JSON chứa chữ số: chính sách snake_case không tách ("ErrorSpike24h" → "error_spike24h") — dùng `[property: JsonPropertyName(...)]` cho bản ghi nhận vào.

## Nhật ký lỗi hệ thống (192)
- Lỗi nghiệp vụ dùng `ErpException` (4xx) — không ghi nhật ký lỗi. Lỗi hệ thống để nổi lên ErrorMiddleware (ghi + mã lỗi) hoặc `log.LogError(ex, ...)` khi bắt trong
  tiến trình nền — ErrorLogLoggerProvider tự ghi (cần có ngoại lệ). Lỗi đã dự liệu, không cần quản trị xem → LogWarning.
- Code của chính nhật ký lỗi (ErrorLogWriter, tác vụ error-notify / error-purge — tên logger "ErrorLogWorker") chỉ LogWarning — tránh vòng lặp; thêm lớp ghi mới thì thêm tên vào `ErrorLogLoggerProvider.Excluded`.
- Không đưa dữ liệu nhạy cảm vào thông điệp ngoại lệ (giá trị dòng, mật khẩu, token): thông điệp được lưu và có thể gửi AI (đã che theo chính sách AI) / email quản trị.
  Query string được che theo `ErrorRules.SensitiveKey` (code, state, token, ticket, password, secret, key…); thân yêu cầu không lưu.
- Gom nhóm: số / GUID / hex dài trong thông điệp và đoạn đường dẫn → `#` / `{id}`; vị trí gom theo tên tệp (không số dòng). Đổi quy tắc chuẩn hoá làm lỗi cũ / mới tách nhóm.

## Passkey / WebAuthn (216)
- API chung đổi tên trường sang snake_case: tuỳ chọn đưa thẳng cho `navigator.credentials` phải trả bằng `PasskeyEndpoints.WebAuthnJson` (PropertyNamingPolicy = null). Dữ liệu từ trình duyệt gửi lên vẫn snake_case (client_data_json…), nhị phân dạng base64url.
- Trình duyệt không gửi header Origin với GET cùng nguồn — gợi ý RP ID / origin lấy ở web (window.location), không ở máy chủ.
- Thử nghiệm WebAuthn: API dùng thiết bị giả Python thuần (tests/live/t257.py), UI dùng CDP `WebAuthn.addVirtualAuthenticator` (ui/erp-257-shot.js).

## SAML 2.0 (217)
- Dùng chung bảng `sso_providers` (kind = 'saml'), `sso_links`, `sso_tickets` và `SsoService.FinishAsync` với OIDC — khớp tài khoản / bắt buộc SSO / IP như nhau.
- Chỉ SP-initiated: ACS bắt InResponseTo khớp `saml_requests` (một lần); RelayState mang ID yêu cầu. Không có antiforgery cho ACS (IdP POST chéo miền) — chống giả dựa vào yêu cầu một lần + chữ ký.
- Kiểm chữ ký: không tin `SignedXml` mặc định — tự kiểm Reference URI = #ID của chính phần tử, ID duy nhất, transforms chỉ enveloped + exc-c14n, SHA-256+ (chống XSW / hạ thuật toán). Assertion mã hoá chưa hỗ trợ (báo lỗi rõ).
- Thử live: `tests/live/fake_saml.py <cổng> <thư mục>` viết XML sẵn dạng exc-c14n rồi ký bằng `openssl dgst` (không cần thư viện XML-DSig Python).

## Trợ lý AI lập chứng từ — Agent (218)
- Mô hình KHÔNG có công cụ ghi: chỉ `propose_voucher` → lưu `ai_actions` chờ duyệt. Ghi sổ sách chỉ ở `POST /assistant/actions/{id}/approve` do chính người hỏi bấm, kiểm lại cấu hình đơn vị + quyền + phạm vi dữ liệu tại lúc duyệt, lập NHÁP bằng `VoucherService.CreateAsync` (người lập = người duyệt). Thêm loại thao tác mới: thêm vào `AiAgentRules.Kinds` + check của `ai_actions.kind` (migration mới) + nhánh approve riêng; giữ nguyên nguyên tắc "đề xuất → người duyệt → chạy bằng quyền người duyệt".
- Đề xuất được CHẠY THỬ bằng `SaveInTxAsync` trong giao dịch rồi rollback — số chứng từ (voucher_sequences) và nhật ký trong giao dịch cũng bị huỷ.
- Khi bật che dữ liệu, số 10 chữ số (dạng MST) bị che trong câu hỏi gửi mô hình → mô hình không thấy số tài khoản ngân hàng; dùng mã TK ngân hàng.
- Thử live: `fake_ai.py` câu có "LẬP: {json}" → gọi propose_voucher; t259 tạo đơn vị T259 riêng.
- 219: mỗi loại thao tác (`AiAgentRules.Kinds`) có quyền nghiệp vụ riêng (`KindPerms`) kiểm cả lúc gửi công cụ lẫn lúc duyệt; thêm loại mới = thêm kind + quyền + check SQL (migration) + nhánh RunAsync / ApproveAsync + hiển thị thẻ. Sửa chứng từ giữ `target_stamp` = coalesce(updated_at, created_at) lúc đề xuất, duyệt so lại (chống ghi đè). Danh mục đọc từ tham số GỐC (giá trị ***…*** / [ĐT:mã] không ghi vào danh mục). Thử live: `GỌI <công cụ>: {json}` trong câu hỏi gửi fake_ai.

## Định dạng ngày giờ trong chuỗi máy chủ
- Trong chuỗi nội suy viết `{x:dd'/'MM'/'yyyy}` và `{x:HH':'mm}` (dấu trong nháy đơn) hoặc `ToString(..., CultureInfo.InvariantCulture)` — '/' và ':' trần là dấu tách theo culture máy chủ. Định dạng gửi hệ thống ngoài (XML, mã) luôn InvariantCulture. `CultureFormatTests` chạy dưới fi-FI / de-DE.
- 220 lịch hỏi trợ lý: chạy bằng quyền người lập dựng lại từ vai trò mỗi lần (`AiScheduleService.OwnerAsync`, như `ReportScheduleService.OwnerProblemAsync`); lịch chỉ gọi `ChatAsync` — thao tác ghi vẫn qua đề xuất chờ duyệt, KHÔNG thêm đường tự duyệt. Tác vụ nền mới → cập nhật danh sách trong t237 (JOBS) và số đếm erp-237.
- 223: đề xuất SỬA (chứng từ, hoá đơn, đơn hàng) phải truyền số hiện tại vào input lưu (VoucherNo / OrderNo) — `SaveOrderInTx` cấp số mới khi OrderNo trống. Kịch bản kiểm trạng thái trợ lý (`/assistant/status` → agent) theo từng trường, không so cả khối (đã vỡ 2 lần khi thêm trường).

## CRM đợt 1 (224–227)
- Giai đoạn cơ hội lưu theo MÃ (`crm_opportunities.stage`) trong quy trình (`pipeline_id`); `won` / `lost` cố định trong mọi quy trình — truy vấn / báo cáo cứ dùng hai mã này. Đơn vị mới: `CrmPipelineEndpoints.EnsureDefaultAsync` tạo quy trình mặc định khi dùng lần đầu. Lịch sử giai đoạn ghi bằng trigger (mọi đường đổi stage).
- Phạm vi CRM (227): mọi truy vấn / thao tác cơ hội, lead, hoạt động mới phải qua `CrmScope` (điều kiện SQL với @vis / @me, Ensure*Async, EnsureAssignableAsync). Kịch bản thử cần thao tác chéo người dùng thì cấp `crm.all` cho vai trò thử.
- Tìm trùng điện thoại: 9 chữ số cuối (`CrmRules.PhoneTail`), email lower, MST. Lucide `Contact` trùng tên kiểu DOM — thiếu import tsc không báo.
- Phiếu yêu cầu (228): hạn phản hồi / giải quyết chốt lúc tiếp nhận theo `crm_sla_policies` (khởi tạo mặc định từ `CaseRules.DefaultSla`, quản trị sửa); phản hồi đầu = trao đổi không nội bộ đầu tiên hoặc lúc giải quyết; trạng thái SLA tính trong SQL (`CrmCaseEndpoints`) và `CaseRules.SlaState` — giữ khớp.
- Hồ sơ 360° (229): nguồn mới thêm vào dòng thời gian phải theo quyền của màn gốc (voucher.view / report.view → nếu thiếu thì thêm vào `hidden`) và `CrmScope` cho dữ liệu CRM; chỉ số doanh số / công nợ lấy từ `SegmentsAsync` để khớp màn Phân hạng.
- Quy tắc chăm sóc (230): sự kiện mới thêm vào `CrmCareService.CandidatesAsync` phải trả cột (ref_key, partner…, fire) với ref_key ổn định cho một sự kiện (chặn trùng qua crm_care_log) và lọc fire trong [start_date, hôm nay]; thêm vào `CareRules.Triggers` (giới hạn số ngày) + web. Tác vụ nền thêm mới → cập nhật JOBS t237 và số dòng erp-237.
- Chỉ tiêu (231): doanh thu theo người dùng CRM không đo được (vouchers.salesperson_id là đối tượng nhân viên, không có liên kết users ↔ nhân viên) — chỉ tiêu người phụ trách / nhóm dùng giá trị cơ hội thắng. Nếu sau này thêm liên kết người dùng ↔ nhân viên thì mở `TargetRules.Measurable`.
- Quảng cáo (232): mọi kênh gửi quảng cáo mới phải đi qua kiểm đồng ý `crm_consents` lúc gửi + nhãn / khung giờ / giới hạn 24 giờ từ `crm_marketing_settings` (mặc định NĐ 91/2020, tham số hoá). Ghi đồng ý / từ chối chỉ qua `CrmCampaignEndpoints.SetConsentAsync` (cập nhật trạng thái + thêm `crm_consent_events`); không xoá lịch sử theo đơn vị (Đ11.7). Tin chăm sóc / giao dịch của doanh nghiệp không phải viễn thông KHÔNG được NĐ 91 miễn rõ (Đ3.1–3.2) — đừng dùng kênh chiến dịch để lách.
- Đề xuất CRM của trợ lý (234): thao tác CRM ghi qua hàm dùng chung nhận `CrmActor` (`CrmEndpoints.SaveActivityAsync`, `CrmCaseEndpoints.SaveInTxAsync`) — chạy thử bằng `new CrmActor(company, user, Can(crm.all))` từ `AgentCall.Can`, duyệt bằng `CrmActor.Of(ctx)`. Thêm thao tác CRM mới: kind vào `AiAgentRules.CrmKinds` + `Kinds` + `KindPerms` (crm.edit) + check SQL (migration) + nhánh RunAsync / ApproveAsync + nhãn web (`CRM` trong AiAgentScreens). Chữ (tiêu đề, nội dung) đọc từ tham số gốc rồi `Unmask`; mã đọc từ tham số đã đổi [ĐT:mã].
- Đề xuất CRM sửa đối tượng (235): lưu target_id + target_stamp (cơ hội: coalesce(updated_at, created_at); phiếu: max(crm_case_events.at)), duyệt so lại → 409. Hàm dùng chung: `SetStageAsync`, `StatusInTxAsync` / `CommentInTxAsync`, `CrmLeadEndpoints.SaveInTxAsync`. MST / SĐT / email bị che mặc định — kịch bản live muốn thử phải tạm tắt `ai_privacy.mask_*` và bật lại trong finally.
- Chống quét dữ liệu (236): middleware `ScrapeGuardMiddleware` đếm mọi /api (trừ /api/ping) sau UseAuthentication; GET có đoạn đường dẫn toàn số = mở từng bản ghi. Điểm xuất tệp MỚI phải gọi `ScrapeGuard.ConsumeExportAsync` (số dòng, trước khi trả tệp) + `StampAsync` (dấu chân trang) — xuất nền: `PrecheckExportAsync` khi nhận việc. Bộ đếm trong bộ nhớ một tiến trình. Khẩn cấp `ScrapeGuard__Disabled=true`.
- Trợ lý AI tìm người liên hệ theo tên (238, `CrmRules.MatchContacts`): không dấu, bỏ danh xưng, trùng nguyên họ tên trước rồi mới đủ chữ; không thấy thì chỉ báo SỐ người liên hệ (không gửi danh sách tên cho AI), trùng nhiều người mới liệt kê các tên khớp. Chuyển khách tiềm năng dùng chung `CrmLeadEndpoints.ConvertInTxAsync` (màn hình / chạy thử / duyệt); đề xuất giữ dấu updated_at của lead, lead bị sửa → duyệt 409.
- Điểm xuất tệp riêng (237): endpoint trả `Results.File` Excel / PDF dữ liệu nghiệp vụ mà không qua /export/* hay báo cáo động thì gắn `.DataExport(ExportKind.Data | Form | Document)` — `ExportGuardMiddleware` (sau UseAuthorization) giữ phản hồi, trừ hạn mức (dòng = số `<row>` của mọi trang tính, PDF = 0; +1 tệp; vượt → 429 `export_quota`) và đóng dấu: Data khi bật dấu, Form chỉ khi bật thêm `stamp_forms`, Document không ghi. KHÔNG gắn: hoá đơn điện tử PDF / XML, mọi tệp XML nộp thuế / ngân hàng, mẫu nhập liệu, tệp đính kèm, in một chứng từ, xuất dữ liệu cá nhân (quyền chủ thể dữ liệu). Ghi dấu lên tệp dựng sẵn bằng `ExportStamp.XlsxStamp` / `PdfStamp` (giữ chân trang cũ, chèn headerFooter đúng thứ tự lược đồ).
- Chống quét nâng cao (239): ngưỡng theo tài khoản lấy qua `ScrapeGuard.LimitsAsync(userId, s)` (vai trò → `scrape_role_limits`, null = mức chung) — không đọc thẳng `s.UserPerMinute` / `s.ExportRowsPerDay` / `s.ExportFilesPerDay`. Bản ghi mồi nhận diện theo `ScrapeRules.HoneyPaths` / `HoneyParams`: thêm màn / API mở chi tiết đối tượng / mặt hàng / khách tiềm năng theo mã ở đường dẫn hoặc tham số mới thì bổ sung vào đó. Sự kiện honeytoken gắn với bản ghi qua chuỗi "(bản ghi mồi #id)" cuối detail (dùng đếm lượt mở).
- Công cụ trợ lý (233): công cụ cần biết người hỏi dùng `AssistantTools.Caller` (null = chạy nội bộ, không giới hạn) — CRM áp `CrmScope.VisibleAsync(conn, co, userId, can(crm.all))`; số liệu tổng hợp cho màn hình nên viết thành hàm dùng chung để trợ lý gọi lại. Thêm công cụ → cập nhật số trong EInvoiceAssistantTests, t229, t230.
- Hướng dẫn theo màn hình (240): nội dung chuẩn ở `web/src/guides/<tiền tố mã màn>.ts` (quy ước docs/HUONG_DAN_MAN_HINH.md, kiểm `node tests/guides-check.mjs`). Thêm / đổi màn, nút, kiểm tra quan trọng thì cập nhật hướng dẫn của màn đó; đổi mã màn thì đổi khoá + liên kết [[...]].
- Hộp chat hướng dẫn (241): tìm hướng dẫn chạy trên trình duyệt (`lib/helpSearch.ts`, chỉ màn người dùng mở được) rồi gửi tối đa 4 đoạn cho `POST /assistant/help`; máy chủ coi đoạn hướng dẫn là tài liệu tham khảo, không lưu hội thoại, ghi ai_usage 'help'. Hộp chat KHÔNG được có công cụ đề xuất (agent) — thêm công cụ đọc mới vào AssistantTools là tự có ở hộp chat khi bật Tra dữ liệu thật. Lỗi API tự ghi vào `lib/helpChatBus.ts` qua api.ts / failText: đường dẫn mới của chính hộp chat / AI cần bỏ qua thì thêm vào IGNORED.
- Chuông thông báo (242): `GET /notifications` tính từ dữ liệu nghiệp vụ, chỉ lưu phần đã đọc (`notification_reads`). Thêm nguồn mới: một khối `Try(...)` trong `NotificationEndpoints.PersonalAsync`, khoá phải ổn định cho một sự kiện (việc gộp giữ nguyên khoá, số tăng → chưa đọc lại), route là mã màn xử lý, tôn trọng quyền và phạm vi dữ liệu. Lượt web tự hỏi định kỳ phải gửi tiêu đề `BACKGROUND` (X-Background) để không gia hạn phiên.
- Nhập chứng từ hàng loạt: trigger chặn ghi sổ khi chưa duyệt chỉ chạy lúc commit, nên màn có bước Kiểm tra (chạy thử rồi huỷ) phải gọi `ApprovalEndpoints.ImportGateAsync` cho từng chứng từ khi savepoint còn mở, trả `pending`, commit xong gọi `NotifyBatchAsync`.
- Dò mã hàng cho dòng hoá đơn mua đọc từ tệp (246): chỉ qua `InvoiceItemMatch` / `PurchaseXmlEndpoints.ParseLookup.ResolveAsync`. Hoá đơn chờ (`purchase_xml_parked`) không lưu mã tự ghép, dò lại khi đọc; `ItemId` ở dòng: null = theo danh mục, 0 = người dùng bỏ mã tự ghép. Không tự tạo mặt hàng khi người dùng chưa chọn.
- Đọc ảnh chứng từ (247): số liệu từ ảnh / AI không bao giờ ghi sổ thẳng — vào bảng chờ, người dùng soát, tạo chứng từ nháp. Gửi ảnh ra ngoài phải qua tuỳ chọn đơn vị `scan_ai`, kiểm ở máy chủ. Khoá bảng ghép mã có dấu hai chấm ("S:", "P:", "K:") không phải MST người bán.
- AI qua CLI (248): mọi chỗ gọi AI thay mặt một người đang thao tác phải truyền `userId` cho `AiGateway.ResolveAsync`; việc chạy tự động thì không. Tài khoản cá nhân chỉ phục vụ chính người đó. Nội dung đi vào dòng lệnh trên máy (mô hình, mức suy nghĩ) phải qua biểu thức kiểm ở cả hai đầu.
- Kế hoạch sản xuất (267): mọi chỗ tính nhu cầu tự đề xuất lệnh phải lấy số chốt qua `ProductionPlanStore.ActiveAsync` rồi truyền `MrpOptions`. Phần đã ra lệnh đọc ở view `production_plan_orders` (lệnh huỷ = 0, lệnh kết thúc = số đã xong). Lập lệnh từ ô kế hoạch phải gọi `CheckAsync` trước, `LinkAsync` sau.
- Hoạch định (268): mọi lần gọi `Mrp.Run` có đề xuất phải lấy tuỳ chọn từ `Inputs.Options(...)` để áp số ngày giữ nguyên và nhắc điều chỉnh. Thêm nguồn hoặc nhu cầu gắn chứng từ thì điền `MrpFlow.Doc`, `Line`, `Total`, nếu không sẽ không nhắc và không truy được. Phần mềm chỉ tự sửa lệnh sản xuất, không tự sửa chứng từ với bên ngoài.
- Xếp lịch (269): giờ từng ngày của công đoạn đã xếp nằm ở `production_operation_days`; tính tải luôn qua `Routing.Allocate`, không gọi thẳng `Spread`. Chỗ nào đổi ngày, giờ hoặc trung tâm của công đoạn phải xoá các dòng này. Công đoạn đang làm hoặc dời tay giữ nguyên khi xếp, trừ khi đã quá ngày kết thúc. Lịch đã xếp không sửa `due_date` của lệnh; MRP và khả năng đáp ứng lấy ngày qua `RoutingStore.PlacedDatesAsync`, `due_date` giữ ở `MrpFlow.Due` để không đề xuất làm thêm khi chỉ lịch trễ.
- Nhiều nhà máy (270): đọc qua `PlantStore.ContextAsync` (null = đơn vị không bật, mọi `plant_id` phải bỏ qua). Đọc `routing_operations` phải lọc nhà máy bằng `PlantStore.RoutingAt`, không thì lấy cả quy trình riêng của mọi nhà máy. Khoá mặt hàng trong kết quả `Mrp.Run` khi tính mọi nhà máy không phải `item_id`: đổi bằng `Inputs.Keys.Back`. Kho `is_transit` là hàng đi đường, chỉ `PlantTransferEndpoints` được ghi; nơi tính tồn sẵn dùng phải loại.
- Chi phí vượt mức (273): vật tư (`Excess`, 266) và nhân công, chi phí chung cố định (`Abnormal`) cùng trừ khỏi `entries.Costs` trước khi chia giá thành, cùng ghi vào chứng từ `voucher3_id` của period_jobs. Giờ chuẩn chỉ tính báo cáo làm lần đầu (`rework_for_id is null`, `qc_check_id is null`), giờ bỏ qua dòng điều chỉnh do kiểm. Chi phí chung ghi vào vụ việc chung của nhà máy so với công suất của nhà máy đó nếu có khai, không thì công suất cả đơn vị.
- Chất lượng sản xuất (272): kiểm tiến độ công đoạn chỉ qua `QcCheckStore.EnsureProgressAsync` (đã bỏ `Routing.ProgressProblem`). Số đạt của công đoạn = tổng `good_qty`, gồm dòng điều chỉnh âm do kết luận kiểm (`qc_check_id`); số chờ làm lại = `rework_qty` − đạt, hỏng của báo cáo `rework_for_id`. Chỗ nào tính "đã làm" của lần đầu phải lọc `rework_for_id is null`. Lệnh `is_rework` không lấy định mức theo bộ định mức, không vào định mức hải quan. Phiếu giao kiểm qua `QcCheckStore.SyncDeliveryAsync` trong dựng chứng từ.
- Điều hành xưởng (274): báo cáo công đoạn (văn phòng hay trạm) đều qua `RoutingEndpoints.CreateReportAsync` trong giao dịch của người gọi; trạm ghi dưới tên người tạo trạm (`shopfloor_stations.created_by`). Trạm xác thực bằng header `X-Station-Token` (chỉ lưu SHA256), không dùng JWT; mọi thao tác ghi của trạm phải có `client_id` duy nhất và trả 200 khi gửi lại. Giờ trạm gửi qua `At()` (không nhanh hơn 2 phút, không cũ hơn 3 ngày). OEE tính qua `Domain/Oee.cs`, cộng dồn rồi mới chia; ca không có hoạt động ở trạm không tính thời gian có kế hoạch.
- Điều hành xưởng đợt 2 (275): dòng `production_report_workers` là sản lượng từng người gửi HRM — tháng trong `shopfloor_output_closes` bị trigger chặn thêm, xoá (cả khi xoá báo cáo dây chuyền); sửa số chỉ qua PUT /shopfloor/output (lịch sử, lý do). Dòng đã gửi mà bị xoá vào `production_worker_output_voids` để gửi số 0. HRM nhận theo `sourceRef = ERP-SL-{id}` (gửi lại thì cập nhật). Chỉ số `asset_meter_readings.source = 'auto'` do hàm `asset_auto_meter_rebuild` ghi lại từ báo cáo công đoạn, không ghi tay. Công đoạn của lệnh tra quy trình qua `order_op_routing(op_id)` (mã công đoạn lương, khuôn). Gọi ra HRM qua `HrmClient`, khoá mã hoá DataProtection, http chỉ cho localhost.
- Kết nối máy (277): bộ thu ở `tools/ScarletSails.MachineGateway` (dự án riêng, không tham chiếu API; bài thử ở ScarletSails.Erp.Tests tham chiếu nó). Bộ thu xác thực bằng header `X-Gateway-Token` (băm), cấu hình máy lưu ở `machine_links.config` qua `MachineEndpoints.NormalizeConfig` — không bao giờ lưu mật khẩu, chỉ tên biến môi trường. Tự ghi dừng máy qua `MachineRules.Apply` (lần dừng `source = 'machine'`); trạm kết thúc lần dừng thì xoá `machine_links.stop_since`. Số máy đếm của lượt luôn qua `MachineEndpoints.QtySinceAsync` (số cộng dồn `machine_counter_samples`: mốc là mẫu cuối trước lúc bắt đầu). Bộ thu không tự tin cậy chứng thư OPC UA: chỉ qua `machine_gateways.trusted_certs`. Trạng thái chưa biết / mất tín hiệu không bao giờ ghi thành dừng máy.
- Nhận gia công (271): hàng của khách chỉ nằm ở `toll_docs`, không bao giờ ghi `stock_entries` hay bút toán (trừ phiếu Phần được giữ). Chỗ nào đọc lệnh sản xuất để lấy thành phẩm của đơn vị (nguồn hoạch định, nhập kho, giá thành) phải lọc `toll_order_id is null`. Mỗi đơn một vụ việc riêng; vụ việc đó không được để ngoài lần tính giá thành. Đổi `toll_docs` hoặc báo hoàn thành thì gọi `TollStore.EnsureBalancedAsync`.
- Hàng không đạt (282): hạ cấp = lệnh lắp ráp một linh kiện tạo bằng `AssemblyEndpoints.CreateConversionAsync` + `ExecuteCoreAsync` trong giao dịch của người gọi; lần xử lý giữ `assembly_order_id`, không ghi `voucher_id` (huỷ qua `DeleteOrderAsync`). Bồi thường (kho và SX) dùng chung `QcEndpoints.ValidateCompensationsAsync` (chỉ TK chi tiết đầu 1388 / 334, đối tượng bắt buộc). Bút toán Có 154 đối ứng 1388 / 334 được `RecoverySql` coi là thu hồi — muốn ghi Có 154 đối ứng 1388 / 334 mà không giảm giá thành thì phải dùng loại chứng từ GT / KC hoặc sửa điều kiện này. Dòng phiếu kế toán muốn vụ việc bên Có khác bên Nợ: `CreditJobSplit: true` + `CreditJobId`.
- Biểu đồ kiểm soát (283): chỉ tiêu của SPC nhận diện theo kế hoạch + **tên** chỉ tiêu (kế hoạch lưu lại thì `qc_plan_criteria` bị xoá, lập lại). Giá trị đo của chỉ tiêu có `subgroup_size` > 1 luôn ghi qua `QcRules.Measure` / `QcEndpoints.SaveResultAsync` (giá trị từng đơn vị ở `qc_inspection_values` / `qc_check_values`, `measured` = trung bình). Mọi công thức ở `Domain/Spc.cs`; biểu đồ chỉ lấy nhóm con có đúng n giá trị theo cỡ hiện tại. Bộ giới hạn `qc_spc_limits` áp cho nhóm con có ngày ≥ `effective_from`; nhóm con trước bộ đầu dùng giới hạn thử. Dapper không ánh xạ cột mảng vào record vị trí — dùng lớp có thuộc tính. Phép kiểm mặc định 1, 2, 5, 6 (`Spc.DefaultTests`, người dùng chọn).
- Điểm bất thường SPC (284): mọi chỗ lưu kết quả phiếu kiểm phải gọi `SpcSignals.EvaluateAsync(conn, tx, companyId, "inspection" | "check", id)` sau khi ghi kết quả (trả `spc_signals` cho web). Chỉ xét khi có bộ giới hạn chốt; phạm vi: bộ riêng của mặt hàng nếu có, không thì bộ chung (`SpcEndpoints.ScopeItemAsync`). Điểm đã đóng không bị mở lại khi lưu lại kết quả còn vi phạm.
- Số khuyết tật c / u (294): biểu đồ thuộc tính p, c, u dùng chung chỉ tiêu rỗng `''`, phân biệt bằng `chart` (`qc_spc_limits.chart`, `qc_spc_signals.chart`; chỉ tiêu định lượng có `qc_spc_signals.chart` null) — truy vấn / xoá điểm bất thường của biểu đồ thuộc tính phải lọc thêm `chart`, khoá duy nhất là (phiếu, chỉ tiêu, `coalesce(chart, '')`). Số khuyết tật của phiếu: có dòng `qc_defect_counts` thì `nonconformities` = tổng các dòng; `inspected_units` null = cỡ mẫu.
- Tỷ lệ hỏng công đoạn (295): mọi chỗ thêm / xoá / đổi số đạt, hỏng, cần làm lại của `production_operation_reports` phải gọi `SpcSignals.EvaluateDayAsync(conn, tx, companyId, operationId, ngày)` (đang gọi ở `RoutingEndpoints.CreateReportAsync` — dùng chung cho trạm —, xoá báo cáo, kết luận / huỷ kết luận kiểm công đoạn). `qc_spc_limits` / `qc_spc_signals` có một nguồn: `plan_id` hoặc `work_center_id`; điểm bất thường của trung tâm có `item_id` trống = bộ của cả trung tâm. Lệnh hàng đợi của trạm (`stationApi.flush`) trả `{ errors, notices }`.
- Tổ trưởng duyệt tại trạm (296): thao tác của tổ trưởng ở trạm không có phiên — mỗi yêu cầu `/station/leader/*` gửi mã + PIN, kiểm bằng `StationEndpoints.LeaderAsync` (khoá như đăng nhập). Người xác nhận một dòng sản lượng là `confirmed_by` (người dùng) **hoặc** `confirmed_worker_id` + `confirmed_station_id` (tổ trưởng): chỗ nào đổi trạng thái / số của `production_report_workers` phải xoá cả hai cặp khi về chưa xác nhận; lịch sử ghi `user_id` hoặc `worker_id` + `station_id`.
- Bộ thu số liệu (297): mọi bản ghi bộ thu gửi ERP đặt tên trường snake_case bằng `JsonPropertyName` (ERP đọc snake_case; tên camelCase mặc định bị bỏ qua lặng lẽ). Bí mật của bộ thu (mật khẩu, khoá riêng) không bao giờ vào cấu hình ERP: chỉ lưu tên biến môi trường / đường dẫn tệp trên máy bộ thu.
- Đo kiểm tại trạm (285): cấu hình đo nằm ở `routing_operations` (trạm tra qua `order_op_routing`), không chép sang công đoạn của lệnh. Phiếu đo `qc_station_samples` tách khỏi `qc_checks` vì nhiều truy vấn chặn số lượng công đoạn đọc `qc_checks` theo `operation_id` không lọc loại. Mọi chỗ dựng khoá nhóm con / điểm bất thường phải tính đủ ba nguồn: I (phiếu kiểm nhập), C (phiếu kiểm công đoạn / giao hàng), S (phiếu đo tại trạm).
- Công suất bình thường (286): một dòng `normal_capacities` là cả đơn vị (plant, job null), một nhà máy (plant) hoặc một phân xưởng (job + `normal_capacity_centers`; mỗi trung tâm thuộc một phân xưởng). Thứ tự so: vụ việc của chi phí = phân xưởng → vụ việc chung nhà máy → cả đơn vị; TK 623 chỉ so với phân xưởng. Công suất tháng = `normal_capacity_months` nếu có, không thì `hours`.
- Phân xưởng (287): `work_centers.cost_job_id` là vụ việc tập hợp chi phí chung của trung tâm (không phải vụ việc lệnh). Tính giá thành theo vụ việc: chi phí ghi vụ việc phân xưởng chỉ chia cho vụ việc có giờ tại trung tâm của phân xưởng (`ShopHoursAsync` → `CostPools(shops:)`), ưu tiên hơn căn cứ chung và phạm vi nhà máy.
- Khả năng đáp ứng (288): lệnh điều chuyển giữa nhà máy đã nằm trong `MrpEndpoints.ProductionFlowsAsync` — đừng cộng thêm `PlantTransferEndpoints.FlowsAsync` ở chỗ đã gọi hàm này. Phiếu chuyển kho của lần xuất / trả lại điều chuyển đi vào kho đi đường; phiếu xuất kho điện tử lấy kho nhận thật từ lệnh (`EInvoiceService.TransferOfAsync`).
- Chia dòng đơn bán theo kho (18/12): `AvailabilityEndpoints.SplitLineInTxAsync` không xoá dòng (giữ id cho `trade_lines.order_line_id`), thêm dòng sau dòng gốc và dời `line_no`; phần đã lập chứng từ (cả nháp, `delivery_line_id is null`) ở lại dòng gốc. Tiền theo `OrderLineSplit` (cùng cách làm tròn với `TradeRules.ComputeLine` để `SameLines` khi sửa đơn đã có hoá đơn vẫn khớp).
- Xếp lại giờ, ca (291): thay đổi từ xưởng ghi bằng trigger vào `shift_replan_events` (đừng gọi `RebuildAsync` trong giao dịch của trạm); bảng mới có ảnh hưởng tới giờ còn lại của công đoạn thì thêm trigger `erp_shift_replan_mark`. Mọi lần `RebuildAsync` xoá đúng các dòng đã thấy lúc bắt đầu. Việc đang chạy = `shopfloor_runs.status <> 'done'`.
- Quyết toán hải quan (290): mã loại hình hải quan ghi ở `vouchers.customs_type` (hoá đơn mua nhập khẩu; HD, TL, TM, XK) và `toll_orders.customs_type` (E21 / E23); hằng số, phân cột chỉ tiêu ở `Domain/CustomsSettlement.cs` — thêm loại chứng từ kho mới thì xét lại `Material` / `Product`. SXXK tính từ sổ kho, gia công tính từ sổ hàng của khách (271). Tồn đầu kỳ: báo cáo đã chốt liền trước (`to_date = from − 1`) → nhập tay → sổ. Bản chốt đọc `snapshot`.
- Định mức hải quan có vật tư khách giao (18/12): trong `CustomsNorms` khoá vật tư âm = vật tư khách giao (`SuppliedKey` / `IsSupplied` / `ItemOf`) — mọi chỗ tra mặt hàng theo `MaterialId` của bảng định mức phải qua `ItemOf`. Lệnh của đơn nhận gia công chỉ vào bảng khi đơn có `customs_type`.
- Xếp giờ, ca (289): lịch ngày (269) là gốc; `ShiftPlanStore.RebuildAsync` lập lại toàn bộ giờ, ca của đơn vị — gọi sau mọi chỗ đổi lịch ngày (lưu xếp lịch, dời công đoạn). Ca lấy từ `shopfloor_shifts` gán trung tâm; trung tâm chưa gán ca không có giờ. Giờ lưu timestamptz, tính theo giờ Việt Nam (`ShopfloorStore.Utc/Vn`).
- Làm thêm giờ (292): mọi chỗ cần khung ca của trung tâm (xếp giờ, ca, bảng giờ, ca, OEE, ca hiện tại ở xưởng / trạm) nạp qua `ShiftCalendar` (ca + giờ nghỉ + làm thêm), đừng tự đọc `work_center_shifts`. `WorkCalendar.Capacity` gồm giờ làm thêm; `NormalCapacity` / `PlannedCapacity` không gồm — công suất bình thường (286), OEE ngày làm việc dùng hai cái này. Mã ca `Làm thêm` (`Overtime.Code`) dành riêng. Giới hạn BLLĐ chỉ cảnh báo, không chặn; tiền lương làm thêm thuộc HRM.
- Ghim giờ, ca (293): `shift_pin_at` chỉ đúng khi lịch ngày không bị đặt lại — mọi chỗ ghi lại `start_date` / `end_date` / ngày của công đoạn (dời ngày, lập lại lịch, sửa công đoạn lệnh, lưu xếp lịch phần không cố định) phải xoá `shift_pin_at`, `shift_pin_set_at`. Ghim đặt `manual_dates = true`; lịch ngày của công đoạn ghim do `ShiftPlanStore.RebuildAsync` viết lại theo giờ đã xếp. Ghim trước (`shift_pin_set_at`) giữ chỗ; việc đang chạy ở trạm luôn trước ghim.
- Chuẩn bị theo thứ tự (301): nhóm chuẩn bị ở `routing_operations.setup_group_id`, chụp sang `production_order_operations.setup_group_id` ở mọi chỗ chụp quy trình (`RoutingStore.SnapshotAsync`, `ReworkStore.SnapshotAsync`) — chỗ chụp mới phải chép theo. Ma trận chỉ dùng ở bảng giờ, ca (`ShiftPlan` + `SetupMatrix`); lịch ngày, tải năng lực vẫn tính `setup_hours` của quy trình. Công đoạn đã báo số / đang chạy truyền nhóm null (đã chuẩn bị). Cùng nhóm: chỉ dòng riêng của nhóm, không có thì 0 — dòng "từ bất kỳ" không áp. Có ghim mang nhóm thì `ShiftPlan.Run` xếp hai lần (lần hai lấy việc liền trước của công đoạn ghim theo lần một).
- Gom theo nhóm chuẩn bị (302): cờ `work_centers.setup_sequence`, nạp vào `SetupMatrix(rules, sequenced)`. `ShiftPlan.DayLoop` chọn việc kế bằng `Next` — trung tâm gom: trong các việc của trung tâm còn trong ngày (công đoạn trước của chuỗi đã xếp) lấy việc có (giờ chờ + giờ chuẩn bị) nhỏ nhất, bằng nhau theo thứ tự lệnh, việc dở hôm trước trước; không gom thì giữ thứ tự lệnh như cũ. Không đổi ngày của lịch ngày. Tìm việc liền trước trên máy theo giờ vào ca (`Begin`), không theo giờ hiện tại.
- Lịch ngày, tải năng lực theo ma trận chuẩn bị (18/12, không đổi CSDL): giờ còn lại của công đoạn = `Routing.Remaining(shift_setup_hours ?? setup_hours, ...)` — chỉ khi công đoạn có nhóm (`case when setup_group_id is not null`). Dùng ở `ScheduleEndpoints.OpRow.SetupUsed` (lịch ngày, bảng lịch, xếp giờ, ca), `RoutingStore.LoadAsync` (tải năng lực), giờ còn lại ở công đoạn lệnh. `ShiftOp.Setup` = giờ chuẩn bị đã nằm trong giờ từng ngày (SetupUsed), `ShiftOp.RoutingSetup` = giờ quy trình dùng khi ma trận không có dòng — không gộp hai giá trị (gộp thì xếp lại bị lệch). Đổi trung tâm (làm thay), sửa trung tâm / nhóm / giờ chuẩn bị ở công đoạn lệnh thì xoá `shift_setup_*`. MRP dự kiến luôn theo quy trình.
- Cổ tức, lợi nhuận phải trả dùng TK 332 (TT99/2025, 306): B03 / B03I [36] = CFO(421,332); B01 332 ở [319] / [136]. Không tự tách 3388 (nhiều khoản phải trả khác) — chỉ cảnh báo khi Nợ 421 / Có 3388 và kỳ có chi tiền đối ứng 3388. Thêm TK mới vào mọi đơn vị theo mẫu 060 / 168 / 306.
- Xoá nợ / dự phòng hàng tồn kho (305): phiếu xoá nợ là chứng từ ghi giảm đích danh (debt_settlements) các hoá đơn đã chọn — huỷ bằng xoá phiếu (đối trừ xoá dây chuyền). Phiếu của bad_debt_writeoffs / bad_debt_recoveries / inventory_provisions bị khoá ở `VoucherService.EnsureNotAssemblyCost`; màn riêng xoá bản ghi trước rồi gọi `DeleteInTxAsync`. Dự phòng hàng tồn kho so mức cần có với số dư cả TK 2294 (như 2293) và chỉ huỷ lần lập sau cùng; B01 [261] chi phí trả trước dài hạn tách theo lịch phân bổ (`PrepaidTerms`, tiền tố TK tạm "L242", cùng cách "L341").
- Kho theo việc (307): máy cầm tay `/#/kho` xác thực bằng mã máy (`wms_devices.token_hash`, header X-Wms-Token, như trạm xưởng), nhân viên là `shopfloor_workers` (một máy một người, `wms_logins`). Chứng từ do máy lập dùng `wms_devices.created_by` làm người lập. Việc cất không lưu "số phải cất" độc lập: `WmsStore.SyncAsync` tính lại từ dòng hoá đơn mua đã ghi sổ ở vị trí nhận (trừ phần chờ kiểm / không đạt) trừ việc đã cất + đã bỏ — gọi trước mọi chỗ đọc / làm việc cất. Phiếu điều chuyển vị trí có `wms_tasks.bin_move_id` chỉ bỏ bằng Huỷ cất (`BinEndpoints.EnsureNotWmsAsync`). Dapper không khớp cột `text[]` với tham số `string[]` của hàm dựng record — dùng lớp có thuộc tính.
- Soạn hàng (308): số "đang soạn" của đơn / lệnh không lưu riêng — `WmsPickStore.ReservedAsync` tính từ phiếu mở / soạn xong (số phiếu − giao thiếu) cộng phiếu đã giao mà chứng từ chưa ghi sổ (trừ điều chuyển, đã ghi vào lệnh). Gợi ý lô theo tồn lô cả kho (`LotStore.UsableAsync`), ô theo mặt hàng (vị trí chưa theo lô). Mỗi lần lấy lập phiếu điều chuyển vị trí về vị trí chờ giao (`wms_pick_tasks.bin_move_id`, khoá ở `BinEndpoints.EnsureNotWmsAsync`). Báo thiếu tìm lại ô khác ghi `from_short_id` để huỷ báo thiếu chỉ xoá đúng phần đó. Giao (`ShipAsync`) lập chứng từ từ vị trí chờ giao, ghi sổ trong savepoint; `plant_transfer_moves` ghi sau khi ghi sổ.
- Bán hàng hiện trường (310): điện thoại `/#/ban` dùng tài khoản người dùng (quyền `dms.field`, token như màn văn phòng), chỉ điểm bán trong tuyến của mình (`DmsStore.MyRoutesForAsync`). Mọi thao tác ghi có `client_id` (uuid của điện thoại) để gửi lại không trùng; lần ghé gọi theo `dms_visits.client_id` (hàng đợi không biết id máy chủ). Một nhân viên một lần ghé đang mở (chỉ mục duy nhất), một đơn mỗi lần ghé. Giá do máy chủ tính (`DmsStore.PriceAsync`), lập đơn qua `TradeEndpoints.SaveOrderInTx` trong savepoint: 409 (hạn mức) → lưu nháp, lý do ở `dms_visits.order_hold`; quy trình duyệt → `ApprovalEndpoints.SubmitAsync`. Tiền thu → PT nháp (Nợ TK tiền mặt tuỳ chọn / Có 131), thủ quỹ ghi sổ qua `/dms/collections/{id}/confirm`. Vị trí: chỉ khi vào / ra điểm / đổi vị trí / điểm mới, ngoài giờ làm máy chủ bỏ toạ độ; `dms-retention` xoá ảnh, toạ độ lần ghé quá hạn. Phạm vi người phụ trách: `DmsStore.VisibleAreasAsync` (null = có `dms.manage`), dữ liệu thuộc khu vực của điểm bán hoặc của tuyến; đính kèm dms_* kiểm ở `AttachmentEndpoints.ScopeAsync`. Cột `time` của Postgres: đọc `::interval` (TimeSpan), ghi chuỗi `@x::time` (Dapper không nhận TimeOnly). Dapper không phân biệt hoa thường tên tham số: không để `i.UserId` và `userId` cùng một đối tượng tham số.
- Đề nghị giá tại điểm bán (317): `DmsLineInput.Price` = đơn giá cuối trước thuế theo đơn vị của dòng; giá quy định lấy từ lần tính không có đề nghị (`DmsStore.PriceAsync`). Quá ngưỡng (`DmsRules.PriceNeedsApproval`) → đơn nháp + `dms_price_requests` pending; trigger trên `orders` / `vouchers` chặn mở đơn, lập chứng từ (ER001) cho mọi đường ghi; mở đơn chỉ qua `DmsStore.OpenHeldOrderAsync` (hạn mức nợ, quy trình phê duyệt). Trong ngưỡng ghi tình trạng `auto`.
- Ngân sách khuyến mại khi lưu (19/12): `PromotionBudgetGate.BeginAsync` (khoá chương trình có ngân sách theo id, trước khi ghi) / `EnforceAsync` (sau khi ghi) nằm trong `TradeEndpoints.SaveOrderInTx` và `TradeService.SaveCoreAsync` — mọi đường lập đơn bán / hoá đơn bán đều qua. Chỉ chặn khi lần lưu làm tăng số đã dùng. Vượt truyền bằng tham số `promoOverride` (bên gọi kiểm quyền `promo.override`), không đọc từ input trong service. Đường mới mở lại đơn đã huỷ phải gọi gate. Công thức đã dùng: `PromotionStore.UsedAmount / UsedGift`.
- Xác nhận giao tại điểm bán (318): `dms_deliveries` gắn một chứng từ (phiếu giao hàng XK `is_delivery` hoặc HD) cho người giao; điện thoại gọi `/dms/deliver`, văn phòng `/dms/deliveries`. Phiếu nhập kho (NK) cũng có `is_delivery` = nhập lại hàng giao không nhận: Nợ 15x / Có 157 theo giá vốn dòng phiếu giao gốc (`TradeRules.DeliveryReturnCost`), số đã giao của đơn và số được lập hoá đơn trừ phần này (`trade_order_qty`, phần còn lập hoá đơn). Truy vấn nào đếm phiếu giao hàng theo `is_delivery` phải kèm `voucher_type = 'XK'`. Phiếu giao chờ xác nhận thì không lập hoá đơn được. Lý do `dms_reasons.kind`: `no_order` / `delivery`. Serial cùng ngày có nhập lại: `Serials.Walk` tìm thứ tự hợp lệ trong ngày.
- Giám sát bán hàng hiện trường (311): điểm phải ghé từng ngày tính theo lịch sử giao tuyến (`Dms.RouteUserOn` trên `dms_route_history`, ai giữ tuyến ngày đó thì người đó phải ghé) và `Dms.PlannedDays`. Chỉ tiêu doanh số không có bảng riêng: lấy `crm_targets` tháng của nhân viên bán hàng ghi trên tuyến, thực hiện qua `CrmTargetEndpoints.MeasureAsync`; `dms_targets` chỉ giữ số điểm có mua / điểm mua hàng trọng điểm. Ảnh câu khảo sát và ảnh hàng trả là ảnh của lần ghé (`attachments.dms_visit_id`, tìm qua `dms_photos.client_id`) — không thêm chủ đính kèm. Câu khảo sát đã có trả lời giữ id, không xoá / đổi loại; chọn nhiều ghi theo thứ tự khai, nối "; ". Đề nghị trả hàng chỉ gắn phiếu TL của chính điểm bán, mỗi phiếu một đề nghị; phiếu bị xoá (`voucher_id` set null) thì gắn lại được. Bản đồ: `components/TileMap.tsx` tự vẽ (không thư viện), nền `Dms:MapTiles`. Bảng HTML đơn giản dùng lớp `tbl` / `tbl small` (CSS ở app.css).
- Trưng bày, khuyến mại / bảng giá theo kênh (312): đối tượng khách (kênh = kênh điểm bán, không có thì mã thống kê khu vực; khu vực gồm khu vực con) dùng chung `PromotionStore.TargetCte` / `TargetMatch(alias)` / `TargetSpec(alias)` cho khuyến mại và bảng giá bán; chọn giá `TradeRules.PickPrice`: bảng riêng của khách → `PriceCandidate.Spec` lớn hơn → bảng chung. Khuyến mại chỉ chọn qua `PromotionStore.CandidatesAsync` (văn phòng /promotions/apply và điện thoại); ngân sách đã dùng = dòng đơn SO chưa huỷ + dòng HD không lập từ đơn (giá > 0 là giảm, = 0 là tặng), chỉ kiểm khi áp; chứng từ đang sửa loại trừ qua `order_id` / `voucher_id`; lập đơn trên điện thoại khoá `for update` chương trình có ngân sách. Khoá ngoại kênh / khu vực / loại điểm bán ở khuyến mại, bảng giá, trưng bày không set null (xoá → 409). Thưởng trưng bày trừ trên hoá đơn = phiếu TL như chiết khấu theo doanh số (`rebate_invoice_id`, `allowance_account` = TK của chương trình, `TradeService.RebuildInTxAsync` ghi sổ); TL của `dms_display_rewards.voucher_id` bị chặn sửa / xoá ở `TradeService.EnsureNotPeriodEnd`, hoá đơn bị trừ chặn ở `EnsureNotReferenced` — chỉ huỷ ở màn trưng bày. Tặng hàng = đơn SO nháp qua `TradeEndpoints.SaveOrderInTx`. Chưa chi thưởng bằng tiền (chờ kế toán).
- Nhà phân phối (314): điểm bán thuộc nhà phân phối = `DmsStore.DistributorForAsync` (khu vực gần nhất đi lên khu vực cha, nhà phân phối đang dùng). Đơn thứ cấp `dms_npp_orders` không phải đơn bán của đơn vị (không hạn mức nợ / duyệt / tồn kho đơn vị); lần ghé có `order_id` hoặc `npp_order_id` — truy vấn "đơn của lần ghé" dùng view `dms_visit_orders` (cột source 'SO' / 'NPP'). Ngân sách khuyến mại (`PromotionStore`) cộng dòng đơn thứ cấp chưa huỷ. Tồn nhà phân phối = sổ số lượng `dms_npp_stock` (receipt / return / sale / count) ngoài sổ sách. Người của nhà phân phối: quyền `dms.npp` + `dms_distributor_users`; mọi điểm /dms/npp dùng `DmsNppEndpoints.NppAsync` (người NPP → chính NPP mình, văn phòng → chọn trong khu vực, ghi cần dms.manage). Quyết toán hỗ trợ dùng chung `DmsDisplayEndpoints.AllowanceAsync` (chứng từ giảm giá gắn hoá đơn); `TradeService` chặn sửa / xoá chứng từ do quyết toán lập, hoá đơn đang được trừ, chứng từ NPP đã xác nhận nhận. Web: `can('a|b')` = có một trong các quyền (dùng cho màn hai nhóm người).
- Bán trên xe (313): xe = kho riêng (`dms_vans.warehouse_id` duy nhất, không bin / WMS). Bán = `DmsStore.CreateOrderAsync` (route.WarehouseId = kho xe) + HD từ đơn (`order_line_id`, lô FEFO `sell: true`) trong cùng giao dịch → chỉ số, ngân sách khuyến mại, OrderStatusSync dùng chung với đơn thường; hoá đơn điện tử phát hành sau commit (`EInvoiceService.PrepareAsync` + `IssueAsync`), lỗi ghi `dms_visits.einvoice_error`. Xuất lên xe / trả về = CK ghi sổ (`TransferAsync`); CK trả về (`dms_van_settlements.return_voucher_id`) chặn sửa / xoá ở `TradeService.EnsureNotPeriodEnd`. Chênh lệch đếm = biên bản kiểm kê nháp kho xe (không tự hạch toán thừa / thiếu).
- Bổ sung ô soạn, đếm trên máy (309): `WmsReplStore.CheckAsync` (khoá advisory `wmsr:<kho>`) tính lại nhu cầu mỗi lần gọi — không có bộ lập lịch; gọi sau lấy ở ô cố định (`AfterPickAsync`, báo thiếu thì `force` + coi số thiếu là đã mất), khi đọc danh sách / bảng điều hành. Báo thiếu bổ sung chuyển đúng số còn thiếu qua `carry`; ô đã báo thiếu bị loại khỏi nguồn tới khi có phiếu điều chuyển vị trí chạm ô sau thời điểm đó hoặc ô được đếm (`wms_count_bins`). Việc soạn mới trừ phần giữ cho bổ sung đang mở (`WmsPickStore.AllocatorAsync`). Phiếu điều chuyển vị trí của bổ sung khoá ở `BinEndpoints.EnsureNotWmsAsync`. Đếm trên máy: dòng biên bản vẫn mặt hàng × vị trí, số thực tế = tổng `wms_count_scans` (`WmsCountStore.SetLineAsync`), lô / serial chỉ ở lần quét; Xong ô ghi 0 cho dòng chưa có số; Đếm lại xoá lần quét và dòng sổ sách 0 do quét thêm. Năng suất / bảng điều hành gộp mốc thời gian ở `WmsOpsEndpoints.Activity`.
- Kết nối CSDL (rà soát 20/12): một yêu cầu chỉ giữ một kết nối tại một thời điểm. Bộ lọc / middleware phải trả kết nối trước khi gọi `next`; hàm tự mở kết nối (`FinancialEndpoints.BuildFinancial`, `PeriodEndService`…) không gọi trong lúc đang giữ kết nối khác; không giữ kết nối trong lúc chờ dịch vụ ngoài (AI, hoá đơn điện tử, thư). Kiểm bằng `Maximum Pool Size=1`.
  Cách làm (21/12): hàm cần dữ liệu thì có overload nhận `IDbConnection` đang giữ; gọi dịch vụ tự mở kết nối (VoucherService, TradeService, ApprovalEndpoints.Notify…,
  EmailAsync) thì `await tx.DisposeAsync(); await conn.DisposeAsync();` trước (đóng hai lần vô hại) hoặc đọc trong khối `await using (var c0 = …) { }`; ghi
  `ai_usage` sau khi chờ AI bằng `AiGateway.LogAsync(Db…)`. Việc chạy lâu cần độc quyền: không dùng khoá advisory theo phiên (buộc giữ kết nối) — dùng
  `Lease.TryAcquireAsync(db, key, ttl)` (bảng `app_leases`, 321; hết hạn tự nhả khi máy chủ chết giữa chừng).
- Sửa / xoá theo mã: gọi `OwnRecord.EnsureAsync` (bản ghi thuộc đơn vị, không thì 404) trước mọi lý do chặn khác, để không lộ dữ liệu đơn vị khác qua lời báo. Bảng chung nhiều đơn vị (`consolidation_links`…) phải lọc theo `user_companies` của cả các bên.
- Ngày trong nội dung gửi lên: `JsonDates` chặn ngày thiếu (01/01/0001) hoặc năm ngoài 1900–2200 cho mọi bản ghi nhận JSON. Đọc nội dung chạy trước mọi bộ lọc nên lỗi chỉ được ghi lại, báo ở `RequirePerm` / `RequireAnyPerm` (sau khi kiểm quyền), ở `CompanyScope` khi điểm cuối không có kiểm quyền riêng, ở nhóm `/api` khi không có cả hai — bộ lọc kiểm quyền mới phải gọi `JsonDates.ThrowIfBad` sau khi cho qua. Trường ngày được phép bỏ trống thì khai `DateTime?`; nơi nhận tự điền thì khai `= default` và tự kiểm ở điểm cuối nhận trực tiếp.
- Bảo vệ trình duyệt: API gửi header ở `SecurityHeaders`; trang web có CSP trong index.html (`web/vite.config.ts`, chỉ bản build) — không viết mã `<script>` thẳng trong index.html, thêm nguồn ngoài (ảnh, phông, API) thì phải khai vào CSP; header của nginx ở `deploy/nginx-security-headers.conf`.
- Giao diện (UAT 20/12): màu CHỮ nhấn (liên kết, nút đang chọn) dùng `var(--primary-text)`, không dùng `--primary` (ở nền tối `--primary` là nền nút chính, chữ xanh đó không đủ tương phản). Bảng đơn giản dùng lớp `.tbl` hoặc `.grid-table`; cặp ngày "Từ … đến …" trên thanh công cụ bọc trong `<span className="tb-range">`; nút chỉ có biểu tượng phải có `title` + `aria-label`; ô chọn không nằm trong `<label>` thì có `aria-label`. Kiểm bằng axe-core (docs/UAT_UIUX_20261220.md).
- Cỡ hiển thị (zoom trang): CSS `zoom` trên <html> + biến `--z`. Đơn vị vw / vh viết `calc(Nvw / var(--z, 1))`; đặt vị trí phần tử nổi theo chuột / khung phần tử thì dùng `pageRect`, `viewW`, `viewH`, chia `clientX/Y` cho `pageZoom()` (lib/theme.ts) — getBoundingClientRect / clientX là toạ độ đã phóng, còn top / left / width đặt vào sẽ bị phóng thêm lần nữa.
- Màn hẹp ≤ 900 px (điện thoại, máy tính bảng dọc): Shell dùng menu ngăn kéo (`.app.nav-open`, nút `nav-burger`), thanh trên chỉ còn biểu tượng (chữ trong chip đặt trong `.top-chip-text`). Màn mới không đặt chiều rộng cứng lớn hơn màn hình; thêm nút / chip lên thanh trên thì kiểm ở 390 px.
- Thông báo đẩy (320): nghiệp vụ gọi `Push.Enqueue(new PushMessage(companyId, userIds, title, body, data))` — không chờ gửi; `PushSender` gửi nền qua FCM HTTP v1. `data` phải có khoá để app mở đúng màn (`type`, `doc_kind` + `doc_id`); company_id tự thêm. Không có `Push:FcmServiceAccountFile` thì `Push.Enabled` = false, mọi lần xếp hàng bị bỏ qua.
- App điện thoại (mobile/, Flutter): gọi đúng API như web — không có API riêng cho app trừ `/push/devices*`, `/mobile/*`. Màn app mới / đổi thì cập nhật cả `mobile/lib/features/me/help_page.dart` và docs/HUONG_DAN_APP_DIEN_THOAI.md. Cấu hình Firebase chỉ qua `--dart-define`, không đưa tệp google-services / GoogleService-Info / khoá ký vào repo. Web ESS dựng vào gói ở `web/ess` (deploy/build.ps1).
- Hành trình đơn bán (21/12, sales/order-journey): quy tắc bước ở `OrderJourneyRules` (Domain/OrderJourney.cs — thêm bước / điều kiện vướng thì sửa ở đây + OrderJourneyTests);
  số liệu ở `OrderJourneyEndpoints` dùng đúng công thức đã giao / đã lập HĐ của danh sách đơn (`trade_order_qty`, `delivery_line_id`, chứng từ nháp riêng).
  Lệnh sản xuất gắn đơn qua vụ việc của đơn (`production_orders.job_id = orders.job_id`, không có cột đơn bán trên lệnh); thu tiền qua `DebtEndpoints.AgingAsync`
  (đối trừ đích danh + tự trừ theo hạn), không có liên kết phiếu thu → đơn.
- Hành trình đơn mua (21/12, purchase/order-journey): cùng endpoint `/orders/{id}/journey` (đơn PO → `PurchaseAsync`, bước ở `OrderJourneyRules.PurchaseStages`).
  Hoá đơn mua `invoice_later` chưa có `invoice_receipt_id` = đã nhận hàng, chưa nhận hoá đơn; trả tiền gồm cả chứng từ NH của lần nhận hoá đơn (thuế).
  Phiếu kiểm / xử lý hàng không đạt gắn chứng từ nhập (`qc_inspections.voucher_id`), không gắn đơn — chứng từ trả NCC từ phiếu kiểm không trừ đã nhận của đơn.
