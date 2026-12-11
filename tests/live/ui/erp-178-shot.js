// Kiểm tra giá thành định mức / kế hoạch (sau `python tests/live/t178.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-178';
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

  await p.goto(E + '/#/costing/standard-costs'); await p.waitForTimeout(1500);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('TP1') && g.includes('100.000') && g.includes('TP2') && g.includes('50.000'), 'danh mục giá thành định mức');
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.goto(E + '/#/costing/cost-variance'); await p.waitForTimeout(1500);
  const v = await p.locator('.dg-table').first().innerText();
  say(v.includes('San pham TP1') && v.includes('933.333') && v.includes('1.000.000') && v.includes('-6,7%'), 'báo cáo so sánh thực tế / định mức');
  await p.screenshot({ path: `erp/${name}-variance.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
