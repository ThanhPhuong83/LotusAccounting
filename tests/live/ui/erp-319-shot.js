// Agent Dòng tiền: việc thiếu tiền có ba nhóm khoản, kế hoạch trả nhà cung cấp, ô cấu hình.
// Chạy trong lúc `python tests/live/t313.py run ui` còn đợi Enter (đơn vị T313). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/319-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-cash-watch').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(900);
    say(flat(await p.locator('.dlg').last().innerText()).includes('Tồn quỹ tối thiểu muốn giữ'), 'ô cấu hình'); await shot('cau-hinh');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click();
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const it = t('agent-items').locator('.agent-item', { hasText: 'mức muốn giữ' });
    say(flat(await it.innerText()).includes('có thể xin giãn') && flat(await it.innerText()).includes('NCC hai'), 'thiếu tiền: nêu khoản xin giãn'); await shot('viec-cho');
    await t('agent-items').locator('.agent-item', { hasText: 'Trả nhà cung cấp trong' }).getByRole('button', { name: 'Mở màn' }).click(); await p.waitForTimeout(1800);
    say(p.url().includes('ap/payment-proposal'), 'mở Đề xuất thanh toán');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
