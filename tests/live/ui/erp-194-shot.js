// Kiểm tra vị trí trên lệnh lắp ráp / tháo dỡ và tính giá thành (sau `python tests/live/t194.py run`, trước clean): lập lệnh lắp ráp — ô vị trí hàng chính
// (gợi ý A1 — vị trí đang chứa nhiều SP nhất sau tính giá thành), cột vị trí linh kiện (gợi ý A1 cho LK1), lưu → chi tiết lệnh có vị trí; màn Tính giá thành tháng 01 có cột Vị trí (A1).
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-194';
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

  // 1) Lệnh lắp ráp mới: kho KHO1 (mặc định) → hàng SP → gợi ý A1 (5 SP do tính giá thành nhập, A2 còn 3).
  await p.goto(E + '/#/inventory/assembly'); await p.waitForTimeout(1500);
  await p.locator('.toolbar button', { hasText: 'Lệnh lắp ráp' }).click(); await p.waitForTimeout(800);
  const dlg = p.locator('.dlg');
  await dlg.locator('xpath=.//label[contains(., "Hàng lắp ráp")]/following-sibling::*[1]//input').first().click(); await p.keyboard.type('SP'); await p.waitForTimeout(400);
  await p.locator('.combo-opt', { hasText: 'San pham' }).first().click(); await p.waitForTimeout(400);
  say((await dlg.innerText()).includes('Vị trí để hàng'), 'ô vị trí để hàng lắp ráp');
  const hb = dlg.locator('.form-grid input[placeholder^="Vị trí"]').first();
  say((await hb.inputValue()) === 'A1', `gợi ý vị trí đang chứa nhiều SP nhất (${await hb.inputValue()})`);
  await dlg.locator('button', { hasText: 'Thêm dòng' }).first().click(); await p.waitForTimeout(300);
  const row = dlg.locator('table.plain-table tbody tr').first();
  await row.locator('input').first().click(); await p.keyboard.type('LK1'); await p.waitForTimeout(400);
  await p.locator('.combo-opt', { hasText: 'Linh kien 1' }).first().click(); await p.waitForTimeout(400);
  const lb = row.locator('input[placeholder^="Vị trí"]').first();
  say((await lb.count()) === 1 && (await lb.inputValue()) === 'A1', `cột vị trí linh kiện, gợi ý A1 (${(await lb.count()) ? await lb.inputValue() : '-'})`);
  const q = row.locator('td').nth(2).locator('input').first();
  await q.click(); await q.fill('1'); await q.press('Tab');
  await p.screenshot({ path: `erp/${name}-order.png` });
  await dlg.locator('button', { hasText: 'Lưu lệnh' }).click(); await p.waitForTimeout(1500);
  const card = (await p.locator('.card').last().innerText()).replace(/\s+/g, ' ');
  say((await p.locator('.dg-table thead').first().innerText()).includes('Vị trí'), 'danh sách lệnh có cột vị trí');
  say(card.includes('vị trí A1') && card.includes('Vị trí') && card.includes('A1'), 'chi tiết lệnh có vị trí');
  await p.screenshot({ path: `erp/${name}-detail.png` });

  // 2) Tính giá thành tháng 01/2026: cột Vị trí A1.
  await p.goto(E + '/#/costing/run'); await p.waitForTimeout(1500);
  await p.locator('.tb-field select').nth(0).selectOption('1');
  await p.locator('.tb-field select').nth(1).selectOption('2026'); await p.waitForTimeout(1800);
  const th = (await p.locator('table.plain-table thead').allInnerTexts()).join(' ');
  const bins = await p.locator('table.plain-table tbody input[placeholder="Chưa xếp vị trí"]').evaluateAll((xs) => xs.map((x) => x.value));
  say(th.includes('Vị trí') && bins[0] === 'A1', `tính giá thành: cột vị trí (${bins.join(',')})`);
  await p.screenshot({ path: `erp/${name}-costing.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
