// Loại thuế, kỳ tính thuế (243): màn Nộp thuế có dòng thuế nhà thầu, hộp Nộp thuế chọn kỳ, Chứng từ nộp thuế → ghi loại / kỳ; tuỳ chọn khai thuế nhà thầu.
// Chạy sau `python tests/live/t298.py run` (đơn vị T298), trước clean — có ghi kỳ thật. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/305-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await p.goto(E + '/#/' + k); await p.reload(); await p.waitForTimeout(2200); };
    const t = (id) => p.locator(`[data-testid="${id}"]`);

    await go('tax/payments');
    const sum = flat(await p.locator('.plain-table').first().innerText());
    say(sum.includes('Thuế GTGT nhà thầu nước ngoài') && sum.includes('Thuế TNDN nhà thầu nước ngoài'), 'bảng tổng hợp có dòng thuế nhà thầu');
    await shot('theo-ky');
    await p.locator('.dg-table tbody tr', { hasText: 'Tháng 09/2026' }).first().dblclick(); await p.waitForTimeout(1200);
    say(await t('tax-period').inputValue() === 'M:2026-09-30', 'mở từ dòng tháng 9: chọn sẵn kỳ tháng 9'); await shot('nop-thue');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click(); await p.waitForTimeout(300);

    await t('tax-view').getByRole('button', { name: 'Chứng từ nộp thuế' }).click(); await p.waitForTimeout(1200);
    await shot('chung-tu');
    const row = p.locator('.dg-table tbody tr', { hasText: 'chưa ghi kỳ' }).first();
    say(await row.count() === 1, 'có chứng từ mới ghi loại, chưa ghi kỳ');
    await row.dblclick(); await p.waitForTimeout(1200);
    const inp = t('tax-alloc').locator('input').first(); await inp.fill('10000000'); await inp.blur();
    await t('tax-alloc').locator('[data-testid=tax-period]').first().selectOption('M:2026-08-31');
    await p.locator('.dlg').last().getByRole('button', { name: 'Thêm dòng' }).click(); await p.waitForTimeout(900);
    await t('tax-alloc').locator('[data-testid=tax-period]').nth(1).selectOption('M:2026-09-30'); await p.waitForTimeout(300);
    const second = await t('tax-alloc').locator('input').nth(1).inputValue();
    say(second === '2.000.000', `dòng thứ hai điền phần còn lại 2.000.000 (${second})`);
    await shot('ghi-ky');
    await t('tax-alloc-save').click(); await p.waitForTimeout(1500);
    const g = flat(await p.locator('.dg-table').last().innerText());
    say(g.includes('Thuế GTGT tháng 08/2026: 10.000.000; Thuế GTGT tháng 09/2026: 2.000.000'), 'đã ghi hai kỳ cho một chứng từ');

    await go('sys/settings');
    say(await t('contractor-tax-period').inputValue() === 'D', 'tuỳ chọn: mặc định từng lần phát sinh'); await shot('tuy-chon');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
