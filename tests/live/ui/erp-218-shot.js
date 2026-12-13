// Kiểm tra đồng bộ hoá đơn điện tử với nhà cung cấp (sau `python tests/live/t218.py run`, trước clean; máy chủ giả lập fake_sinvoice.py đang chạy):
//   * Cấu hình hoá đơn điện tử: thẻ "Đồng bộ với nhà cung cấp, chữ ký số" (tự tra mã CQT, tự báo thanh toán, số ngày, báo trước chứng thư) — lưu được.
//   * Hoá đơn điện tử: cột Thanh toán (NCC), nút Đồng bộ nhà cung cấp, menu dòng cập nhật thanh toán / lấy lại tệp, chi tiết có bước lấy PDF / thanh toán,
//     tải PDF = bản thể hiện của nhà cung cấp.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-218';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');

  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 }, acceptDownloads: true });
  const p = await ctx.newPage();
  const errs = [];
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().replace(E, '')); });
  await p.goto(E);
  await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
  await p.waitForTimeout(1500);
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; s.scope = null; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1500);
  const rows = () => p.locator('.dg-table').first().locator('tbody tr');

  // 1) Cấu hình: thẻ đồng bộ.
  await p.goto(E + '/#/sales/einvoice-settings'); await p.waitForTimeout(2500);
  const card = p.locator('[data-testid=einv-sync-card]');
  say(await card.count() === 1, 'có thẻ đồng bộ với nhà cung cấp');
  const ct = flat(await card.innerText());
  say(await p.locator('[data-testid=sync-refresh]').isChecked() && await p.locator('[data-testid=sync-payment]').isChecked()
    && await p.locator('[data-testid=sync-cert]').inputValue() === '30' && ct.includes('HSM') && ct.includes('01/ĐKTĐ-HĐĐT'), `thẻ đồng bộ: ${ct.slice(0, 160)}`);
  await p.fill('[data-testid=sync-cert]', '45');
  await p.locator('[data-testid=sync-save]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('body').innerText()).includes('Đã lưu thiết lập đồng bộ'), 'lưu thiết lập đồng bộ');
  await card.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-settings.png`, fullPage: true });
  await p.fill('[data-testid=sync-cert]', '30');
  await p.locator('[data-testid=sync-save]').click(); await p.waitForTimeout(1000);

  // 2) Hoá đơn điện tử: cột thanh toán, đồng bộ.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(2500);
  let g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Thanh toán (NCC)') && (g.match(/Đã thanh toán/g) || []).length >= 2, `cột Thanh toán (NCC): ${g.slice(0, 200)}`);
  await p.locator('[data-testid=einv-sync]').click(); await p.waitForTimeout(2500);
  say(flat(await p.locator('body').innerText()).includes('Đồng bộ xong'), 'nút đồng bộ nhà cung cấp');
  await p.screenshot({ path: `erp/${name}-list.png`, fullPage: true });

  // Menu dòng: cập nhật thanh toán / lấy lại tệp.
  const r2 = rows().filter({ hasText: '550.000' }).first();
  await r2.click({ button: 'right' }); await p.waitForTimeout(500);
  const menu = flat(await p.locator('body').innerText());
  say(menu.includes('Cập nhật thanh toán lên nhà cung cấp') && menu.includes('Lấy lại tệp từ nhà cung cấp'), 'menu dòng có cập nhật thanh toán / lấy lại tệp');
  await p.screenshot({ path: `erp/${name}-menu.png` });
  await p.locator('text=Cập nhật thanh toán lên nhà cung cấp').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('body').innerText()).includes('không đổi'), 'cập nhật thanh toán: không đổi');

  // Chi tiết: lịch sử lấy PDF, thanh toán.
  await r2.click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Chi tiết' }).click(); await p.waitForTimeout(1500);
  const det = flat(await p.locator('.dlg').last().innerText());
  say(det.includes('Lấy bản thể hiện PDF') && det.includes('Trạng thái thanh toán') && det.includes('đã thanh toán'), `chi tiết: PDF, thanh toán: ${det.slice(0, 200)}`);
  await p.screenshot({ path: `erp/${name}-detail.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(400);

  // Tải PDF: bản của nhà cung cấp.
  const [dl] = await Promise.all([p.waitForEvent('download'), p.locator('.toolbar button', { hasText: 'PDF' }).first().click()]);
  const fs = require('fs');
  const buf = fs.readFileSync(await dl.path());
  say(buf.slice(0, 4).toString() === '%PDF' && buf.toString('latin1').includes('GIA LAP VIETTEL'), 'tải PDF = bản thể hiện nhà cung cấp');

  say(errs.length === 0, `không lỗi: ${errs.join(' | ')}`);
  await ctx.close();
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
