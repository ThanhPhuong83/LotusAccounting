// Agent Kiểm tra, hạch toán hoá đơn mua (253): cấu hình ba mức, việc chờ có gợi ý AI (phải bấm Dùng), tạo dịch vụ, lập nháp, ghi sổ nháp.
// Chạy trong lúc `python tests/live/t308.py run ui` còn đợi Enter (đơn vị T308). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/314-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);

    await t('agent-invoice-post').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(1000);
    const dlg = p.locator('.dlg').last();
    await t('agent-mode').selectOption('auto'); await p.waitForTimeout(300);
    say(flat(await dlg.innerText()).includes('Tự ghi sổ tối đa mỗi hoá đơn') && await t('agent-use-ai').isChecked(), 'mức tự ghi sổ: hiện điều kiện; AI đang bật'); await shot('cau-hinh');
    await dlg.getByRole('button', { name: 'Huỷ', exact: true }).click(); await p.waitForTimeout(300);

    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const list = t('agent-items');
    const a51 = list.locator('.agent-item', { hasText: '-51,' });
    const row = (s) => a51.locator('tbody tr', { hasText: s });
    say(flat(await a51.innerText()).includes('AI gợi ý: BAN01') && await a51.getByRole('button', { name: 'Lập nháp' }).isDisabled(), 'gợi ý AI hiện ra, chưa dùng thì chưa lập được'); await shot('viec-cho');
    await row('Bàn gỗ loại').getByRole('button', { name: 'Dùng' }).click();
    await row('Cước vận chuyển').getByRole('button', { name: 'Dùng' }).click(); await p.waitForTimeout(300);
    say(await row('Cước vận chuyển').locator('input.inp[aria-label^="Tài khoản"]').inputValue() === '6427', 'dùng gợi ý dịch vụ: tài khoản 6427');
    await row('bịa đặt').locator('select').selectOption('service'); await p.waitForTimeout(300);
    say(!(await a51.getByRole('button', { name: 'Lập nháp' }).isDisabled()), 'đủ mã: lập được'); await shot('du-ma');
    await a51.getByRole('button', { name: 'Lập nháp' }).click(); await p.waitForTimeout(2500);
    say(await list.locator('.agent-item', { hasText: '-51,' }).count() === 0, 'lập nháp xong, việc rời danh sách');
    const a33 = list.locator('.agent-item', { hasText: '-33,' });
    await a33.getByRole('button', { name: 'Ghi sổ' }).click(); await p.waitForTimeout(2500);
    say(await list.locator('.agent-item', { hasText: '-33,' }).count() === 0, 'ghi sổ nháp agent lập');
    await p.locator('select[aria-label="Tình trạng"]').selectOption('done'); await p.waitForTimeout(1200);
    say(flat(await list.innerText()).includes('Agent tự ghi sổ vì đủ điều kiện'), 'thẻ đã xong: có hoá đơn agent tự ghi sổ'); await shot('da-xong');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
