// Kiểm tra danh sách NCC có rủi ro (sau `python tests/live/t174.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-174';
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

  await p.goto(E + '/#/tax/risky-suppliers'); await p.waitForTimeout(1500);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('0109999998') && g.includes('Bỏ địa chỉ kinh doanh') && g.includes('NCC01') && g.includes('Ngừng hoạt động'), 'danh sách NCC có rủi ro');
  await p.screenshot({ path: `erp/${name}-list.png` });

  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'Chi nhanh NCC' }).first().dblclick(); await p.waitForTimeout(1500);
  const d = await p.locator('.dlg').first().innerText();
  say(d.includes('NCC có rủi ro về thuế') && d.includes('0108888888') && d.includes('Ngừng hoạt động'), 'hoá đơn mua NCC02: dải cảnh báo');
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/tax/risky-purchases'); await p.waitForTimeout(1800);
  const r = await p.locator('.dg-table').first().innerText();
  const body = await p.locator('body').innerText();
  say(r.includes('0000003') && r.includes('0000002') && body.includes('Hoá đơn lập từ ngày thông báo'), 'báo cáo hoá đơn mua của NCC rủi ro');
  await p.screenshot({ path: `erp/${name}-report.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
