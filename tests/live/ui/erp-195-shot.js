// Kiểm tra sức chứa vị trí trên web (sau `python tests/live/t195.py run`, trước clean): danh mục vị trí có cột sức chứa / còn trống / % đầy, form có ô sức chứa;
// phiếu nhập kho hàng A gợi ý vị trí bỏ qua vị trí đã đầy (A1 chặn, A2 quá sức chứa) → A3; ô vị trí ghi "trống" / "đầy"; nhập 25 vào A5 (trống 20) → cảnh báo.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-195';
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

  // 1) Danh mục vị trí.
  await p.goto(E + '/#/inventory/bins'); await p.waitForTimeout(1500);
  const head = (await p.locator('.dg-table thead').first().innerText()).replace(/\s+/g, ' ');
  say(['Sức chứa', 'Còn trống', '% đầy', 'Chặn khi đầy'].every((t) => head.includes(t)), 'danh mục: cột sức chứa');
  const a1 = (await p.locator('.dg-table tbody tr', { hasText: 'A1' }).first().innerText()).replace(/\s+/g, ' ');
  say(a1.includes('180'), `A1 đầy 180% (${a1})`);
  await p.screenshot({ path: `erp/${name}-bins.png` });
  await p.locator('.dg-table tbody tr', { hasText: 'A1' }).first().dblclick(); await p.waitForTimeout(800);
  say((await p.locator('.dlg').innerText()).includes('Chặn khi vượt sức chứa'), 'form vị trí: sức chứa, chặn khi vượt');
  await p.locator('.dlg').screenshot({ path: `erp/${name}-form.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 2) Phiếu nhập kho: hàng A → gợi ý A3 (A1, A2 đầy).
  await p.goto(E + '/#/inventory/receipts'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const row = p.locator('.dlg .trade-lines tbody tr').first();
  await row.locator('input').first().click(); await p.keyboard.type('A'); await p.waitForTimeout(500);
  await p.locator('.combo-opt', { hasText: 'Hang A' }).first().click(); await p.waitForTimeout(600);
  const bin = row.locator('.bin-pick input').first();
  say((await bin.inputValue()) === 'A3', `gợi ý bỏ qua vị trí đầy (${await bin.inputValue()})`);
  await bin.click(); await p.waitForTimeout(400);
  const opts = (await p.locator('.combo-opt').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(opts.some((t) => t.includes('A1') && t.includes('đầy')) && opts.some((t) => t.includes('A5') && t.includes('trống 20')), `ô vị trí ghi trống / đầy (${opts.join(' | ')})`);
  await p.locator('.combo-opt', { hasText: 'A5' }).first().click(); await p.waitForTimeout(300);
  const q = row.locator('td').nth(3).locator('input').first();
  await q.click(); await q.fill('25'); await q.press('Tab'); await p.waitForTimeout(400);
  say((await row.innerText()).includes('còn trống 20 — vượt sức chứa'), 'cảnh báo vượt sức chứa');
  await p.screenshot({ path: `erp/${name}-receipt.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
