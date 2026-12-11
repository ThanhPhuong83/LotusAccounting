// Ảnh + kiểm tra tạo quy trình phê duyệt mẫu (sau `python tests/live/t157.py run`, rồi `t157.py check`, trước clean): hộp thoại 5 mẫu, vai trò mặc định
// (Kế toán trưởng có sẵn, Giám đốc sẽ tạo), cảnh báo vai trò chưa có người, tạo ở trạng thái chưa dùng → danh sách 5 quy trình; mở lại → mẫu đã có bị khoá.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-157';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/sys/approval-rules'); await p.waitForTimeout(1500);
  await p.locator('.toolbar button', { hasText: 'Tạo quy trình mẫu' }).click(); await p.waitForTimeout(1200);
  const dlg = p.locator('.dlg');
  const rows = await dlg.locator('.plain-table tbody tr').count();
  const checked = await dlg.locator('.plain-table tbody input[type=checkbox]:checked').count();
  const txt = await dlg.innerText();
  say(rows === 5 && checked === 5, `hộp thoại: 5 mẫu, đã chọn cả 5 (${rows}/${checked})`);
  say(txt.includes('Kế toán trưởng (') && txt.includes('Vai trò Giám đốc (sẽ tạo)') && txt.includes('≤ 20.000.000'),
    'mặc định: vai trò Kế toán trưởng có sẵn, Giám đốc sẽ tạo; cột cấp hiện hạn mức');
  say(txt.includes('vai trò chưa có người dùng nào'), 'cảnh báo vai trò chưa có người');
  say(!(await dlg.locator('label', { hasText: 'Dùng ngay' }).locator('input').isChecked()), 'mặc định: tạo ở trạng thái chưa dùng');
  await p.screenshot({ path: `erp/${name}-dialog.png` });
  await dlg.locator('button', { hasText: 'Tạo 5 quy trình' }).click(); await p.waitForTimeout(2500);
  const list = await p.locator('.dg-table tbody').innerText();
  const n = await p.locator('.dg-table tbody tr').count();
  say(n === 5 && list.includes('Chi tiền (phiếu chi, giấy báo nợ)') && list.includes('Giám đốc'), `danh sách: 5 quy trình mẫu (${n})`);
  await p.screenshot({ path: `erp/${name}-list.png` });
  // Mở lại: các mẫu đã có bị khoá.
  await p.locator('.toolbar button', { hasText: 'Tạo quy trình mẫu' }).click(); await p.waitForTimeout(1200);
  const dis = await p.locator('.dlg .plain-table tbody input[type=checkbox]:disabled').count();
  say(dis === 5 && (await p.locator('.dlg').innerText()).includes('đã có quy trình cùng tên'), `mở lại: 5 mẫu đã có, không chọn được (${dis})`);
  await p.keyboard.press('Escape');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
