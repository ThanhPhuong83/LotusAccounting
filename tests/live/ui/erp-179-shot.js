// Kiểm tra phân tích tài chính — các chỉ số (sau `python tests/live/t179.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-179';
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

  await p.goto(E + '/#/analysis/ratios'); await p.waitForTimeout(2500);
  const side = await p.locator('body').innerText();
  say(side.includes('Phân tích tài chính') && side.includes('Các chỉ số phân tích') && side.includes('Doanh thu'), 'menu Phân tích tài chính');
  const t = await p.locator('[data-testid=ratio-table]').innerText();
  say(t.includes('Cơ cấu tài chính và cơ cấu tài sản') && t.includes('Hệ số khả năng thanh toán lãi vay') && t.includes('Kỳ luân chuyển vốn lưu động')
    && t.includes('20 ≤ H ≤ 60') && t.includes('25,5') && t.includes('29,41'), 'bảng chỉ số kỳ này / kỳ trước / tiêu chuẩn');
  say((await p.locator('[data-testid=ratio-table] td.text-err').count()) > 0, 'chỉ số ngoài tiêu chuẩn tô đỏ');
  say((await p.locator('[data-testid=ratio-table] .text-ok svg').count()) > 0 && (await p.locator('[data-testid=ratio-table] span.text-err svg').count()) > 0, 'mũi tên tốt / xấu');
  await p.screenshot({ path: `erp/${name}-ratios.png`, fullPage: true });
  await p.locator('button', { hasText: 'Tiêu chuẩn' }).click(); await p.waitForTimeout(800);
  say((await p.locator('.dlg').innerText()).includes('Tiêu chuẩn chỉ số tài chính'), 'hộp tiêu chuẩn');
  await p.screenshot({ path: `erp/${name}-std.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
