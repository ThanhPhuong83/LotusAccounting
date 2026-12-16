// Tiền nộp thuế chưa ghi kỳ (từ 01/07/2026): cảnh báo, ô Đã nộp chưa ghi kỳ, hộp Nộp thuế chọn sẵn kỳ hạn sớm nhất, Gợi ý ghi kỳ → ghi một lần.
// Chạy sau `python -I tests/live/t305.py run ui` (đơn vị T305), trước clean — có ghi kỳ thật. Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/311-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await p.goto(E + '/#/' + k); await p.reload(); await p.waitForTimeout(2200); };
    const t = (id) => p.locator(`[data-testid="${id}"]`);

    await go('tax/payments');
    const body = flat(await p.locator('.page-pad').first().innerText());
    say(body.toLowerCase().includes('đã nộp chưa ghi kỳ') && body.includes('27.000.000') && body.includes('chưa trừ vào kỳ nào'), 'có ô và cảnh báo tiền nộp chưa ghi kỳ');
    await shot('theo-ky');
    await p.getByRole('button', { name: 'Nộp thuế', exact: true }).click(); await p.waitForTimeout(1500);
    say(await t('tax-period').inputValue() === 'M:2026-05-31', 'hộp Nộp thuế: chọn sẵn kỳ còn nợ hạn sớm nhất (tháng 5)');
    say(flat(await p.locator('.dlg').last().innerText()).includes('chưa trừ vào kỳ nào'), 'nói rõ không ghi kỳ thì chưa trừ');
    await shot('nop-thue');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click(); await p.waitForTimeout(300);

    await t('tax-view').getByRole('button', { name: 'Chứng từ nộp thuế' }).click(); await p.waitForTimeout(1200);
    await t('tax-suggest').click(); await p.waitForTimeout(1500);
    const boxes = t('tax-suggest-list').locator('input[type=checkbox]');
    say(await boxes.count() === 2 && !(await boxes.nth(0).isChecked()) && await boxes.nth(1).isChecked(), 'hai chứng từ; chứng từ cần soát thuế nhà thầu không tích sẵn');
    say(flat(await t('tax-suggest-list').innerText()).includes('Còn thuế nhà thầu chưa nộp cùng tài khoản'), 'có nhắc soát thuế nhà thầu');
    await shot('goi-y');
    await boxes.nth(0).check(); await t('tax-suggest-save').click(); await p.waitForTimeout(1800);
    const g = flat(await p.locator('.dg-table').last().innerText());
    say(g.includes('Thuế GTGT tháng 05/2026: 5.000.000') && g.includes('Thuế GTGT tháng 07/2026: 20.000.000; Thuế GTGT tháng 08/2026: 2.000.000'), 'đã ghi kỳ hai chứng từ');
    say(await t('tax-suggest').isDisabled(), 'hết chứng từ chờ: nút Gợi ý tắt');
    await shot('da-ghi');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
