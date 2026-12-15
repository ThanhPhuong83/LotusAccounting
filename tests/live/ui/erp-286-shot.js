// Kiểm kê: biên bản đã xử lý có nút Huỷ xử lý, hộp xác nhận nêu các phiếu bị xoá; Đề xuất thanh toán báo khoản ứng trước đã tạm trừ.
// Dữ liệu và lệnh huỷ giả lập trong trình duyệt — KHÔNG ghi dữ liệu. Chạy: node erp-286-shot.js
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const head = { id: 77, stocktake_no: 'KK-THU', stocktake_date: '2026-12-08T00:00:00', warehouse_id: 1, warehouse_code: 'K1', warehouse_name: 'Kho', description: null, members: null,
  status: 'done', surplus_voucher_no: 'NK-THU', surplus_voucher_id: 1, shortage_voucher_no: 'XK-THU', shortage_voucher_id: 2, lines: 1, counted: 1, diff_lines: 1, surplus_value: 100, shortage_value: 0 };

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let undone = 0, ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1450, height: 900 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    const cur = () => (undone ? { ...head, status: 'draft', surplus_voucher_no: null, shortage_voucher_no: null } : head);
    await pg.route(/\/api\/stocktakes(\?|$)/, (r) => r.fulfill({ json: [cur()] }));
    await pg.route('**/api/stocktakes/77', (r) => r.request().method() === 'GET' ? r.fulfill({ json: { header: cur(), lines: [{ item_id: 1, item_code: 'A1', item_name: 'Hang A', unit: 'Cai',
      group_name: null, cost_method: 'average', system_qty: 7, system_value: 700, unit_cost: 100, actual_qty: 8, note: null }] } }) : r.abort());
    await pg.route('**/api/stocktakes/77/undo', (r) => { undone++; return r.fulfill({ json: {} }); });
    await pg.route('**/api/ap/due-invoices*', (r) => r.fulfill({ json: { account: '331', due_by: '2026-12-31T00:00:00', advances: [{ partner_id: 1, partner_code: 'NCC03', partner_name: 'N', advance: 3000000 }],
      rows: [{ partner_id: 1, partner_code: 'NCC03', partner_name: 'N', advance: 0, kind: 'voucher', voucher_id: 5, opening_id: null, voucher_type: 'MH', doc_no: 'MH1', invoice_no: '1', doc_date: '2026-12-01T00:00:00',
        due_date: '2026-12-01T00:00:00', amount: 10000000, paid: 3000000, remaining: 7000000, days_overdue: 14 }] } }));
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await pg.goto(E + '/#/inventory/stocktakes'); await pg.reload(); await pg.waitForTimeout(2000);
    await pg.getByText('KK-THU').first().dblclick(); await pg.waitForTimeout(1000);
    const btn = pg.getByRole('button', { name: 'Huỷ xử lý' });
    say(await btn.count() === 1, 'biên bản đã xử lý: có nút Huỷ xử lý');
    await pg.screenshot({ path: 'erp/erp-286-stocktake.png' });
    await btn.click(); await pg.waitForTimeout(400);
    const dlg = pg.locator('[role=dialog]').last();
    const text = await dlg.innerText();
    say(text.includes('NK-THU') && text.includes('XK-THU'), 'hộp xác nhận nêu các phiếu bị xoá');
    await dlg.getByRole('button', { name: 'Huỷ xử lý' }).click(); await pg.waitForTimeout(1000);
    say(undone === 1 && await pg.getByRole('button', { name: 'Xử lý chênh lệch' }).count() >= 1, 'huỷ xong: biên bản mở lại để sửa, xử lý lại');
    await pg.goto(E + '/#/ap/payment-proposal'); await pg.reload(); await pg.waitForTimeout(2000);
    say(await pg.getByText(/không trả lại phần này: NCC03/).count() === 1, 'đề xuất thanh toán: báo khoản ứng trước đã tạm trừ');
    say(errs.length === 0, 'không lỗi trang' + (errs.length ? ': ' + errs.join(' | ') : ''));
  } catch (e) { console.log('BAD lỗi: ' + e.message); ok = false; }
  await browser.close();
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
