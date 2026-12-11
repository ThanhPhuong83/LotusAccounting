// Kiểm tra lãi lỗ theo bộ phận / kênh / khu vực trên web (sau `python tests/live/t186.py ui`, trước clean): cột theo mã thống kê, chưa gắn mã, tổng cộng;
// đổi tiêu thức phân bổ, gộp theo mã cấp 1. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-186';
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

  await p.goto(E + '/#/gl/segment-profit'); await p.waitForTimeout(1200);
  const dates = p.locator('.toolbar .date-input input.inp');
  await dates.nth(0).fill('01/03/2026'); await dates.nth(0).press('Enter');
  await dates.nth(1).fill('31/03/2026'); await dates.nth(1).press('Enter'); await p.waitForTimeout(1500);
  const head = (await p.locator('.dg-table thead').first().innerText()).replace(/\s+/g, ' ');
  say(head.includes('HCM') && head.includes('HN') && head.includes('HP') && head.includes('Chưa gắn mã') && head.includes('Tổng cộng'), `cột: ${head.slice(0, 160)}`);
  const row = async (t) => (await p.locator('.dg-table tbody tr', { hasText: t }).first().innerText()).replace(/\s+/g, ' ');
  const profit = await row('Lợi nhuận sau phân bổ');
  say(profit.includes('15.000.000') && profit.includes('42.000.000'), `lợi nhuận sau phân bổ (${profit})`);
  const alloc = await row('Chi phí chung phân bổ');
  say(alloc.includes('20.000.000') && alloc.includes('-40.000.000'), `phân bổ theo doanh thu (${alloc})`);
  say((await p.locator('.split').innerText()).includes('Chi phí chung chưa gắn mã: 40.000.000'), 'ghi chú chi phí chung 40 tr');
  await p.screenshot({ path: `erp/${name}-revenue.png` });

  const sels = p.locator('.toolbar select.tb-select');
  await sels.nth(1).selectOption('gross'); await p.waitForTimeout(1200);
  const alloc2 = await row('Chi phí chung phân bổ');
  say(alloc2.includes('15.000.000') && alloc2.includes('5.000.000'), `theo lãi gộp (${alloc2})`);
  await sels.nth(0).selectOption('top'); await p.waitForTimeout(1200);
  const head2 = (await p.locator('.dg-table thead').first().innerText()).replace(/\s+/g, ' ');
  const direct = await row('Lợi nhuận trực tiếp');
  say(head2.includes('MB') && head2.includes('MN') && !head2.includes('HCM') && direct.includes('65.000.000'), `gộp cấp 1 (${head2.slice(0, 100)} | ${direct})`);
  await p.screenshot({ path: `erp/${name}-top.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
