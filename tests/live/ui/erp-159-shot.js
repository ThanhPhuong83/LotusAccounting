// Ảnh + kiểm tra đối trừ nhiều đối tượng / bỏ đối trừ hàng loạt (sau `python tests/live/t159.py run`, trước clean): xem trước 2 nhà cung cấp, bỏ chọn 1, áp dụng;
// bỏ đối trừ hàng loạt từ 01/01/2026 → NCC1, xác nhận. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-159';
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

  await p.goto(E + '/#/ap/settlements'); await p.waitForTimeout(1800);
  await p.locator('.toolbar button', { hasText: 'Đối trừ nhiều đối tượng' }).click(); await p.waitForTimeout(1800);
  let dlg = p.locator('.dlg');
  const rows = await dlg.locator('tbody tr').count();
  const txt = await dlg.innerText();
  say(rows === 2 && txt.includes('NCC01') && txt.includes('NCC02') && txt.includes('2.000.000'), `đối trừ nhiều đối tượng: 2 nhà cung cấp, 2.000.000 (${rows})`);
  await p.screenshot({ path: `erp/${name}-batch.png` });
  await dlg.locator('tbody tr', { hasText: 'NCC02' }).locator('input[type=checkbox]').uncheck();
  await dlg.locator('button', { hasText: 'Đối trừ 1 đối tượng' }).click(); await p.waitForTimeout(1500);
  say(await p.locator('.dlg').count() === 0, 'áp dụng 1 đối tượng → đóng hộp thoại');
  await p.locator('.toolbar button', { hasText: 'Bỏ đối trừ hàng loạt' }).click(); await p.waitForTimeout(800);
  dlg = p.locator('.dlg');
  const from = dlg.locator('.toolbar input').first();
  await from.fill('01/01/2026'); await from.press('Tab');
  await dlg.locator('button', { hasText: 'Xem' }).click(); await p.waitForTimeout(1500);
  const u = await dlg.innerText();
  say(u.includes('NCC01') && !u.includes('NCC02') && u.includes('1.200.000'), 'bỏ đối trừ hàng loạt: xem trước NCC1 1.200.000');
  await p.screenshot({ path: `erp/${name}-undo.png` });
  p.on('dialog', (d) => d.accept());
  await dlg.locator('.dlg-foot button, button', { hasText: 'Bỏ đối trừ 1 đối tượng' }).click(); await p.waitForTimeout(800);
  await p.locator('.dlg button', { hasText: /^Bỏ đối trừ$/ }).last().click(); await p.waitForTimeout(1500);
  say(await p.locator('.dlg').count() === 0, 'xác nhận bỏ đối trừ → đóng');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
