// Agent Thu hồi công nợ (254): khoản quá hạn, gửi thư có sửa lời nhắn + xem mẫu, ghi lời hẹn trả; màn Thư nhắc nợ có thẻ Lời hẹn trả nợ.
// Chạy trong lúc `python tests/live/t310.py run ui` còn đợi Enter (đơn vị T310). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/316-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const k6 = t('agent-items').locator('.agent-item', { hasText: 'K6' });
    await k6.locator('summary').first().click();
    await k6.getByRole('button', { name: 'Gửi thư nhắc' }).click(); await p.waitForTimeout(1500);
    say(flat(await k6.innerText()).includes('AI viết, đọc lại trước khi gửi') && (await k6.locator('textarea').inputValue()).includes('trân trọng sự hợp tác'), 'lời nhắn AI viết, có nhắc đọc lại');
    await k6.locator('summary', { hasText: 'Xem mẫu thư' }).click(); await p.waitForTimeout(600); await shot('gui-thu');
    await k6.locator('textarea').fill('Nhờ Quý khách xem giúp.'); await p.waitForTimeout(200);
    say(!flat(await k6.innerText()).includes('AI viết'), 'sửa lời nhắn: bỏ nhãn AI');
    await k6.getByRole('button', { name: 'Gửi thư', exact: true }).click(); await p.waitForTimeout(3000);
    say(await t('agent-items').locator('.agent-item', { hasText: 'K6' }).count() === 0, 'gửi xong, việc rời danh sách');
    const k2 = t('agent-items').locator('.agent-item', { hasText: 'K2' });
    await k2.getByRole('button', { name: 'Ghi lời hẹn trả' }).click(); await p.waitForTimeout(300); await shot('loi-hen');
    await k2.getByRole('button', { name: 'Ghi lời hẹn', exact: true }).click(); await p.waitForTimeout(2000);
    say(await t('agent-items').locator('.agent-item', { hasText: 'K2' }).count() === 0, 'ghi lời hẹn trả');
    await p.goto(E + '/#/ar/reminders'); await p.waitForTimeout(1500);
    await t('reminder-view').getByRole('button', { name: 'Lời hẹn trả nợ' }).click(); await p.waitForTimeout(1200);
    const g = flat(await p.locator('.dg-table').last().innerText());
    say(g.includes('Đang chờ') && g.includes('Không trả đủ') && g.includes('Đã trả đủ'), 'danh sách lời hẹn trả nợ'); await shot('ds-loi-hen');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
