// Ảnh + kiểm tra mã thống kê trên chứng từ hàng (sau `python tests/live/t137.py run`, trước clean): form hoá đơn bán có cột Mã thống kê
// (dòng mang đúng mã), báo cáo Tổng hợp phát sinh theo mã thống kê TK 5111 dạng cây (KENH ⊃ CH, ON ⊃ thẳng + FB; KV) (mã cha đậm, mã con thụt vào, tổng cộng không cộng trùng),
// danh mục cột Số chứng từ. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-137';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(2000);
  await p.locator('.dg-table tbody tr', { hasText: '1.100.000' }).first().dblclick(); await p.waitForTimeout(2000);
  const head = (await p.locator('.dlg thead th').allInnerTexts()).join('|');
  say(head.includes('Mã thống kê'), `form hoá đơn bán có cột Mã thống kê`);
  const vals = (await p.locator('.dlg tbody input').evaluateAll((xs) => xs.map((x) => x.value))).join('|');
  say(vals.includes('KENH-ON-FB') && vals.includes('KENH-CH'), `dòng hàng hiện đúng mã KENH-ON-FB, KENH-CH (${vals.slice(0, 160)})`);
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/gl/summary-stat'); await p.waitForTimeout(1500);
  await p.locator('input.inp.w-80').fill('5111');
  await p.locator('.btn.btn-primary').first().click(); await p.waitForTimeout(1800);
  const rows = await p.locator('.dg-table tbody tr').allInnerTexts();
  const flat = rows.map((r) => r.replace(/\s+/g, ' ').trim());
  say(flat.length === 6 && flat[0].startsWith('KENH ') && flat[4].startsWith('KENH-ON-FB') && flat[5].startsWith('KV '), `cây 6 dòng: ${flat.join(' | ').slice(0, 220)}`);
  const bold = await p.locator('.dg-table tbody tr').first().locator('span.b').count();
  say(bold >= 1, 'dòng mã cha in đậm');
  const total = (await p.locator('.dg-total').first().innerText()).replace(/\s+/g, ' ');
  say(total.includes('1.400.000') && !total.includes('2.500.000'), `tổng cộng không cộng trùng dòng nhóm (${total.slice(0, 120)})`);
  await p.screenshot({ path: `erp/${name}-report.png` });

  await p.goto(E + '/#/gl/stat-codes'); await p.waitForTimeout(1500);
  const th = (await p.locator('.dg-table thead').innerText());
  say(th.includes('Số chứng từ'), 'danh mục có cột Số chứng từ');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
