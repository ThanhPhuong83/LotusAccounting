// Ảnh chứng từ chi phí mua hàng bằng ngoại tệ (081): danh sách Chi phí mua hàng → mở chứng từ USD (loại tiền, tỷ giá, bảng chi phí "Số tiền (USD)",
// thuế theo nguyên tệ, quy đổi VND); tối. Chạy t106.py run trước (đơn vị thử T106), xong t106.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'purchase-cost-fx';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const go = async (key) => { await p.goto(E + '/#/'); await p.waitForTimeout(300); await p.goto(E + '/#/' + key); await p.waitForTimeout(1800); };
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });

  await go('purchase/costs');
  await shot('1-list');
  await p.locator('tr', { hasText: 'Cuoc tau quoc te' }).first().dblclick(); await p.waitForTimeout(2000);
  const head = await p.locator('.costs-table thead').innerText().catch(() => '');
  console.log('cost header:', JSON.stringify(head), head.includes('Số tiền (USD)') ? 'OK' : 'BAD');
  const foot = await p.locator('.trade-costs-foot').innerText().catch(() => '');
  console.log('cost foot:', JSON.stringify(foot), foot.includes('1.220,01') && foot.includes('quy đổi') ? 'OK' : 'BAD');
  const amt = await p.locator('.costs-table tbody tr').first().locator('input').nth(1).inputValue().catch(() => '');
  console.log('first cost amount:', amt, amt.includes('1.000,01') ? 'OK' : 'BAD');
  await shot('2-editor');
  await p.locator('.trade-costs').scrollIntoViewIfNeeded();
  await shot('3-costs');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go('purchase/costs');
  await p.locator('tr', { hasText: 'Cuoc tau quoc te' }).first().dblclick(); await p.waitForTimeout(2000);
  await p.locator('.trade-costs').scrollIntoViewIfNeeded();
  await shot('4-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
