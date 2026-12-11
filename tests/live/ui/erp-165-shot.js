// Ảnh + kiểm tra Biểu đồ kho (sau `python tests/live/t165.py run`, trước clean): KPI, chú giải, tooltip, ảnh sáng / tối; lối tắt Lệnh sản xuất.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-165';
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

  await p.goto(E + '/#/inventory/charts'); await p.waitForTimeout(1500);
  const di = p.locator('.toolbar input:not(.date-native)');
  await di.nth(0).fill('01/01/2026'); await di.nth(0).press('Tab');
  await di.nth(1).fill('30/04/2026'); await di.nth(1).press('Tab'); await p.waitForTimeout(1800);
  const kpi = await p.locator('.kpis').innerText();
  say(kpi.includes('7.600.000') && kpi.includes('10.600.000') && kpi.includes('3.000.000'), `KPI kho (${kpi.replace(/\s+/g, ' ').slice(0, 240)})`);
  say((await p.locator('.legend').first().innerText()).includes('Nhập kho'), 'chú giải hai chuỗi nhập / xuất');
  await p.locator('svg.chart rect').nth(16).hover(); await p.waitForTimeout(300);
  say((await p.locator('.chart-tip').innerText()).includes('10.100.000'), 'tooltip T1: nhập 10.100.000');
  await p.screenshot({ path: `erp/${name}-light.png` });
  await p.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark')); await p.waitForTimeout(400);
  await p.screenshot({ path: `erp/${name}-dark.png` });
  await p.goto(E + '/#/inventory/production-orders'); await p.waitForTimeout(1200);
  say((await p.locator('body').innerText()).includes('Thêm lệnh'), 'Kho › Lệnh sản xuất mở màn lệnh sản xuất');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
