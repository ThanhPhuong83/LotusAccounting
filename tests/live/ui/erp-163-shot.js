// Ảnh + kiểm tra Tính giá bán (sau `python tests/live/t163.py run`, trước clean): tính thử theo giá vốn bình quân + 20%. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-163';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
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

  await p.goto(E + '/#/sales/pricing'); await p.waitForTimeout(1500);
  await p.locator('.toolbar button', { hasText: 'Tính thử' }).click(); await p.waitForTimeout(1500);
  const t = await p.locator('.plain-table tbody').innerText();
  say(t.includes('A163') && t.includes('132.000') && t.includes('chưa có'), 'tính thử: A163 132.000, C163 chưa có giá vốn');
  const btn = await p.locator('.toolbar button', { hasText: 'Cập nhật giá' }).innerText();
  await p.screenshot({ path: `erp/${name}-pricing.png` });
  say(/\(\d+\)/.test(btn), `nút cập nhật có số mặt hàng chọn sẵn (${btn})`);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
