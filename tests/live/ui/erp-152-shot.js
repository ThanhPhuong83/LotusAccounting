// Ảnh + kiểm tra sổ nguồn vốn kinh doanh S44-DN và sổ chi phí đầu tư xây dựng S45-DN (sau `python tests/live/t152.py run`, trước clean): năm nay — S44 TK 411
// dòng "Cộng số phát sinh tăng (ghi Có)" 820tr, cuối kỳ 720tr, có ô Người góp vốn; S45 TK 241 cột khoản mục phí, ô Công trình, cuối kỳ 10tr.
// Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-152';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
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
  const rowsText = async () => (await p.locator('.dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));

  await p.goto(E + '/#/gl/capital-ledger'); await p.waitForTimeout(2000);
  let rows = await rowsText();
  const inc = rows.find((t) => t.includes('Cộng số phát sinh tăng (ghi Có)')) ?? '';
  const close = rows.find((t) => t.includes('Số dư cuối kỳ')) ?? '';
  say(inc.includes('820.000.000') && close.includes('720.000.000'), `S44: ${inc} | ${close}`);
  say((await p.locator('.report-params').innerText()).includes('Người góp vốn') && (await p.locator('.report-head').innerText()).includes('S44-DN'), 'S44: ô Người góp vốn, mẫu S44-DN');
  await p.screenshot({ path: `erp/${name}-s44.png` });

  await p.goto(E + '/#/assets/construction-ledger'); await p.waitForTimeout(2000);
  rows = await rowsText();
  const head = (await p.locator('.dg-table thead').innerText()).replace(/\s+/g, ' ');
  const close45 = rows.find((t) => t.includes('Số dư cuối kỳ')) ?? '';
  say(head.includes('XL - Chi phi xay lap') && head.includes('Chưa phân khoản mục') && close45.includes('10.000.000'), `S45: ${close45}`);
  say((await p.locator('.report-params').innerText()).includes('Công trình'), 'S45: ô Công trình (vụ việc)');
  await p.screenshot({ path: `erp/${name}-s45.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
