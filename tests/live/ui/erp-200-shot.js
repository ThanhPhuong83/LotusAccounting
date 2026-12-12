// Kiểm tra serial trên lệnh lắp ráp / tính giá thành (sau `python tests/live/t200.py run`, trước clean): chi tiết lệnh có serial hàng chính + cột Serial
// linh kiện; hộp sửa lệnh có nút "Serial n/sl" hàng chính và cột Serial dòng linh kiện, mở hộp chọn serial; Tính giá thành có cột Serial thành phẩm.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-200';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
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

  // 1) Lệnh lắp ráp SP (đã huỷ thực hiện, còn nháp): chi tiết có serial.
  await p.goto(E + '/#/inventory/assembly'); await p.waitForTimeout(1500);
  const rows = p.locator('.dg-table tbody tr').filter({ hasText: 'May lap rap' });
  let card = '';
  for (let k = 0; k < await rows.count(); k++) {
    await rows.nth(k).click(); await p.waitForTimeout(700);
    card = (await p.locator('.card').last().innerText()).replace(/\s+/g, ' ');
    if (card.includes('serial S1, S2')) break;
  }
  say(card.includes('serial S1, S2') && card.includes('L1, L2'), 'chi tiết lệnh: serial hàng chính + linh kiện');
  await p.screenshot({ path: `erp/${name}-detail.png` });
  await p.locator('.toolbar button', { hasText: 'Sửa' }).click(); await p.waitForTimeout(800);
  const dlg = p.locator('.dlg').first();
  const pb = dlg.locator('[data-testid="product-serials"]');
  say(await pb.count() === 1 && (await pb.innerText()).includes('2/2'), `nút serial hàng chính (${await pb.count() ? await pb.innerText() : '-'})`);
  const th = await dlg.locator('table.plain-table thead').first().innerText();
  say(th.includes('Serial'), 'cột Serial dòng linh kiện');
  say((await dlg.locator('table.plain-table tbody tr').first().innerText()).includes('2/2'), 'dòng LK: 2/2 serial');
  await p.screenshot({ path: `erp/${name}-order.png` });
  await pb.click(); await p.waitForTimeout(600);
  const sd = p.locator('.dlg', { hasText: 'Serial — SP' });
  say(await sd.count() === 1, 'mở hộp chọn serial hàng chính');
  await p.screenshot({ path: `erp/${name}-pick.png` });
  await sd.locator('button', { hasText: 'Chọn' }).click(); await p.waitForTimeout(300);
  await dlg.locator('button', { hasText: 'Huỷ' }).first().click().catch(() => {}); await p.waitForTimeout(300);

  // 2) Tính giá thành 01/2026: cột Serial thành phẩm F1, F2.
  await p.goto(E + '/#/costing/run'); await p.waitForTimeout(1500);
  await p.locator('.tb-field select').nth(0).selectOption('1');
  await p.locator('.tb-field select').nth(1).selectOption('2026'); await p.waitForTimeout(1800);
  const ch = (await p.locator('table.plain-table thead').allInnerTexts()).join(' ');
  const cb = (await p.locator('table.plain-table tbody').allInnerTexts()).join(' ');
  say(ch.includes('Serial') && cb.includes('2/2'), 'tính giá thành: cột Serial thành phẩm 2/2');
  await p.screenshot({ path: `erp/${name}-costing.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
