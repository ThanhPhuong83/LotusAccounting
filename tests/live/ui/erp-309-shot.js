// Nhập kho từ ảnh phiếu (247): tải ảnh chụp nghiêng + phiếu giao hàng, soát cạnh ảnh gốc, gợi ý mã, thêm mã, sửa số, tạo chứng từ nháp.
// Chạy sau `python tests/live/t302.py run` (đơn vị T302, API có Tesseract), trước clean — có tạo chứng từ thật, chụp lại thì clean + run. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
const IMG = 'C:/temp/uicheck/scan/';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1720, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/309-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await p.goto(E + '/#/inventory/receipt-scans'); await p.reload(); await p.waitForTimeout(2000); await shot('trong');
    say(await t('scan-mode').locator('option').nth(1).evaluate((o) => o.disabled), 'đơn vị chưa bật AI: không chọn được cách đọc AI');
    await p.locator('input[type=file]').first().setInputFiles([IMG + 'giao-hang.png', IMG + 'phieu-lech.png']);
    await t('scan-form').waitFor({ timeout: 60000 }); await p.waitForFunction(() => document.querySelectorAll('[data-testid=scan-item]').length === 2, null, { timeout: 60000 }); await p.waitForTimeout(1500);
    const form = t('scan-form');
    say(await form.locator('tbody tr').count() === 2 && (await t('scan-missing').innerText()).includes('2 dòng chưa có mã'), 'phiếu giao hàng: 2 dòng, đều chưa có mã'); await shot('giao-hang');
    say(await t('scan-create').isDisabled(), 'thiếu mã: nút tạo chứng từ bị khoá');
    say(await p.locator('.scan-img img').evaluate((i) => i.naturalWidth > 0), 'ảnh gốc hiện bên cạnh');

    await t('scan-add-item').first().click(); await p.waitForTimeout(1000);
    const dlg = p.locator('.dialog, [role=dialog]').last();
    await dlg.locator('input').nth(0).fill('GIAY'); await dlg.getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(2500);
    say((await t('scan-missing').innerText()).includes('1 dòng chưa có mã'), 'thêm mã GIAY ngay trên dòng → còn 1 dòng');
    const cb = form.getByRole('group', { name: 'Mặt hàng dòng 2' }).locator('input').first();
    await cb.click(); await cb.fill('GHE02'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(2000);
    say(await t('scan-missing').count() === 0, 'chọn mã có sẵn cho dòng 2 → đủ mã');
    const q = form.locator('tbody tr').nth(1).locator('td').nth(3).locator('input'); await q.click(); await q.fill('3'); await q.blur(); await p.waitForTimeout(1800);
    say(flat(await form.locator('tfoot').innerText()).includes('4.650.000') && flat(await form.innerText()).includes('5.000.000'), 'sửa thực nhập 4 → 3: tổng 4.650.000, vẫn hiện dòng cộng trên phiếu'); await shot('da-soat');
    await p.reload(); await p.waitForTimeout(2500);
    say(await form.locator('tbody tr').nth(1).locator('td').nth(3).locator('input').inputValue() === '3', 'tải lại trang: phần đã sửa còn nguyên');
    await t('scan-create').click(); await p.waitForTimeout(800);
    const okb = p.getByRole('button', { name: 'Đã soát, tạo chứng từ' }); if (await okb.count()) await okb.click();
    await p.waitForTimeout(3000);
    say(await t('scan-item').count() === 1 && await p.getByText('Đã tạo chứng từ nháp').count() === 1, 'tạo nháp xong: còn 1 phiếu, có liên kết mở chứng từ');
    say(flat(await form.innerText()).includes('khác số tổng trên phiếu'), 'phiếu cộng sai: cảnh báo'); await shot('lech');

    await p.goto(E + '/#/sys/settings'); await p.waitForTimeout(1800);
    await t('scan-ai').scrollIntoViewIfNeeded(); await shot('tuy-chon');
    say(await t('scan-ai').inputValue() === 'off', 'tuỳ chọn đơn vị: mặc định không dùng AI');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
