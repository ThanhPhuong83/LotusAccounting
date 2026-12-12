// Kiểm tra nhập liệu vị trí trên web (sau `python tests/live/t193.py run`, trước clean): danh mục vị trí có nút Nhập từ Excel → màn nhập (danh mục vị trí,
// xếp hàng vào vị trí); phiếu xuất kho lấy 5 hàng A ở KHO1 (A1 còn 4) → liên kết "chia theo vị trí" tách thành A1 4 + A2 1, ghi sổ được.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-193';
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

  // 1) Danh mục vị trí → Nhập từ Excel.
  await p.goto(E + '/#/inventory/bins'); await p.waitForTimeout(1500);
  await p.locator('button', { hasText: 'Nhập từ Excel' }).first().click(); await p.waitForTimeout(1500);
  const body = (await p.locator('body').innerText()).replace(/\s+/g, ' ');
  say(p.url().includes('inventory/bin-import'), 'nút Nhập từ Excel mở màn nhập');
  say(body.includes('Vị trí trong kho') || body.includes('vị trí'), 'màn nhập chọn sẵn danh mục vị trí');
  await p.screenshot({ path: `erp/${name}-import.png` });

  // 2) Phiếu xuất kho: hàng A, 5 cái ở KHO1 → gợi ý A1 (còn 4) → chia theo vị trí.
  await p.goto(E + '/#/inventory/issues'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const rows = p.locator('.dlg .trade-lines tbody tr');
  const row = rows.first();
  await row.locator('input').first().click(); await p.keyboard.type('A'); await p.waitForTimeout(500);
  await p.locator('.combo-opt', { hasText: 'Hang A' }).first().click(); await p.waitForTimeout(600);
  const q = row.locator('td').nth(3).locator('input').first();
  await q.click(); await q.fill('5'); await q.press('Tab'); await p.waitForTimeout(400);
  say((await row.locator('.bin-pick input').first().inputValue()) === 'A1', 'gợi ý A1');
  const link = row.locator('.bin-pick button', { hasText: 'chia theo vị trí' });
  say((await link.count()) === 1 && (await link.innerText()).includes('còn 4'), 'liên kết chia theo vị trí (A1 còn 4)');
  await p.screenshot({ path: `erp/${name}-before.png` });
  await link.click(); await p.waitForTimeout(500);
  const bins = [];
  for (let k = 0; k < await rows.count(); k++) {
    const bi = rows.nth(k).locator('.bin-pick input');
    if (await bi.count()) bins.push(`${await bi.first().inputValue()}:${await rows.nth(k).locator('td').nth(3).locator('input').first().inputValue()}`);
  }
  say(bins.join(',') === 'A1:4,A2:1', `tách dòng theo vị trí (${bins.join(', ')})`);
  say((await p.locator('.dlg .bin-pick button', { hasText: 'chia theo vị trí' }).count()) === 0, 'hết liên kết sau khi tách');
  await p.screenshot({ path: `erp/${name}-split.png` });
  await p.locator('.dlg button', { hasText: 'Lưu và ghi sổ' }).click(); await p.waitForTimeout(2000);
  say((await p.locator('.dlg').count()) === 0 || !(await p.locator('.dlg').innerText()).includes('Lưu và ghi sổ'), 'ghi sổ phiếu xuất hai vị trí');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
