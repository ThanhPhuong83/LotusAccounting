// Kiểm tra hộp Điều chỉnh CCDC (sau `python tests/live/t168.py run`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-168';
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

  await p.goto(E + '/#/assets/tools'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'CC1' }).first().click();
  await p.locator('.toolbar button', { hasText: 'Điều chỉnh' }).click(); await p.waitForTimeout(800);
  const d = await p.locator('.dlg').innerText();
  say(d.includes('Điều chỉnh CCDC CC1') && d.includes('Chưa phân bổ') && d.includes('10.000.000'), `hộp điều chỉnh CCDC: còn 10tr (${d.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-adjust.png` });
  await p.keyboard.press('Escape');
  await p.goto(E + '/#/assets/fixed'); await p.waitForTimeout(1200);
  say((await p.locator('.toolbar button', { hasText: 'Điều chỉnh' }).count()) === 0, 'màn TSCĐ không có nút Điều chỉnh (dùng Đánh giá lại)');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
