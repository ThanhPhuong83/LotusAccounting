// Ảnh + kiểm tra sổ chi tiết thanh toán với người mua bằng ngoại tệ S32-DN (sau `python tests/live/t151.py run`, trước clean): năm nay, loại tiền tự chọn
// USD — bảng đối tượng KH01 cuối kỳ 60 USD / 1.560.000; chi tiết có tỷ giá 25.000 / 25.500, dòng đánh giá lại không tỷ giá; chọn KH01 lọc chi tiết;
// sổ S33 TK 1122 chưa có ngoại tệ thì nhắc. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-151';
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
  const top = p.locator('.split-top .dg-table tbody tr');
  const bottom = p.locator('.split-bottom .dg-table tbody tr');

  await p.goto(E + '/#/ar/fx-ledger'); await p.waitForTimeout(2500);
  const sums = (await top.allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  const kh = sums.find((t) => t.includes('KH01')) ?? '';
  say(kh.includes(' 60 ') && kh.includes('1.560.000'), `đối tượng: ${kh}`);
  const rows = (await bottom.allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(rows.length >= 4 && rows.some((t) => t.includes('25.000')) && rows.some((t) => t.includes('25.500')), `chi tiết ${rows.length} dòng có tỷ giá`);
  const head = (await p.locator('.report-head').innerText()).replace(/\s+/g, ' ');
  say(head.includes('S32-DN') && head.includes('USD') && head.includes('1.560.000'), 'tiêu đề: mẫu S32-DN, USD, cuối kỳ');
  await p.screenshot({ path: `erp/${name}-ar.png` });
  await top.filter({ hasText: 'KH01' }).first().click(); await p.waitForTimeout(1500);
  say((await p.locator('.report-head').innerText()).includes('Khach ngoai'), 'chọn KH01: lọc chi tiết theo đối tượng');

  await p.goto(E + '/#/gl/fx-ledger'); await p.waitForTimeout(2000);
  say((await p.locator('.check-strip').innerText().catch(() => '')).includes('chưa có phát sinh ngoại tệ'), 'S33 TK 1122 chưa có ngoại tệ: nhắc chọn loại tiền');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
