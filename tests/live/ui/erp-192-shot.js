// Kiểm tra kiểm kê theo vị trí trên web (sau `python tests/live/t192.py ui`, trước clean): biên bản đã xử lý (cột vị trí, phiếu điều chuyển), lập biên bản mới
// theo vị trí trên màn (ô đánh dấu chỉ bật với kho có vị trí), nhập số thực tế từng vị trí. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-192';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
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

  // 1) Danh sách: biên bản theo vị trí, phiếu xử lý gồm phiếu điều chuyển.
  await p.goto(E + '/#/inventory/stocktakes'); await p.waitForTimeout(1800);
  const rows = (await p.locator('.split-fill .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(rows.some((t) => t.includes('(theo vị trí)') && t.includes('VT') && t.includes('Đã xử lý')), `danh sách kiểm kê (${rows[0] ?? ''})`);
  await p.locator('.split-fill .dg-table tbody tr', { hasText: '(theo vị trí)' }).first().dblclick(); await p.waitForTimeout(1200);
  let dlg = (await p.locator('.dlg').innerText()).replace(/\s+/g, ' ');
  say(dlg.includes('theo vị trí') && dlg.includes('Vị trí') && dlg.includes('Chưa xếp vị trí') && dlg.includes('A3') && dlg.includes('điều chuyển vị trí VT'),
    'biên bản đã xử lý: cột vị trí, phiếu điều chuyển');
  await p.screenshot({ path: `erp/${name}-done.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

  // 2) Lập biên bản mới theo vị trí trên màn.
  await p.locator('.toolbar button', { hasText: 'Kiểm kê mới' }).click(); await p.waitForTimeout(600);
  const box = p.locator('.dlg input[type=checkbox]');
  say(await box.isDisabled(), 'chưa chọn kho: ô theo vị trí tắt');
  await p.locator('.dlg .fld', { hasText: 'Kho' }).locator('input').first().click(); await p.keyboard.type('KHO1'); await p.waitForTimeout(300);
  await p.locator('.combo-opt', { hasText: 'KHO1' }).first().click(); await p.waitForTimeout(300);
  say(!(await box.isDisabled()), 'kho có vị trí: ô theo vị trí bật');
  await box.check();
  await p.screenshot({ path: `erp/${name}-create.png` });
  await p.locator('.dlg button', { hasText: 'Lập biên bản' }).click(); await p.waitForTimeout(1800);
  dlg = (await p.locator('.dlg').innerText()).replace(/\s+/g, ' ');
  const lineRows = (await p.locator('.dlg table.lines-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(dlg.includes('theo vị trí') && lineRows.length === 5, `biên bản mới: ${lineRows.length} dòng theo vị trí`);
  // Nhập thực tế dòng A @ A3 = 4 (khớp) rồi lưu.
  const a3 = p.locator('.dlg table.lines-table tbody tr', { hasText: 'A3' }).first().locator('input').first();
  await a3.click(); await a3.fill('4'); await a3.press('Tab');
  await p.locator('.dlg button', { hasText: /^\s*Lưu\s*$/ }).click(); await p.waitForTimeout(1200);
  await p.screenshot({ path: `erp/${name}-editor.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
