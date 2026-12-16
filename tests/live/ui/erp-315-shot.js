// Agent Đối chiếu ngân hàng (254): việc chờ theo sao kê — dòng gần trùng / nộp thuế không chọn được, sửa tài khoản thì tự chọn dòng, lập một phần, việc vẫn chờ.
// Chạy trong lúc `python tests/live/t309.py run ui` còn đợi Enter (đơn vị T309). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/315-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-bank-match').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(900);
    await t('agent-mode').selectOption('auto'); await p.waitForTimeout(300);
    say(flat(await p.locator('.dlg').last().innerText()).includes('Tự ghi sổ tối đa mỗi dòng') && await t('agent-mode').locator('option').count() === 2, 'cấu hình: hai mức, không có lập nháp'); await shot('cau-hinh');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click();

    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1800);
    const it = t('agent-items').locator('.agent-item', { hasText: '04/03' });
    const row = (s) => it.locator('tbody tr', { hasText: s });
    say(await row('Nop thue').locator('input').count() === 0 && await row('ung truoc').locator('input').count() === 0, 'nộp thuế, gần trùng: không chọn được, có lý do'); await shot('viec-cho');
    const btn = it.getByRole('button', { name: /Lập và ghi sổ/ });
    say(await btn.isDisabled(), 'chưa chọn dòng nào: nút tắt');
    await row('hoi nghi').locator('input[type=checkbox]').check(); await p.waitForTimeout(200);
    say(flat(await btn.innerText()).includes('1 dòng') && flat(await it.innerText()).includes('ra 700.000'), 'chọn dòng AI gợi ý: cộng tiền ra'); await shot('chon');
    await btn.click(); await p.waitForTimeout(2500);
    say(await row('hoi nghi').count() === 0 && await row('Nop thue').count() === 1, 'lập xong dòng đó, việc vẫn chờ dòng khác'); await shot('sau-lap');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
