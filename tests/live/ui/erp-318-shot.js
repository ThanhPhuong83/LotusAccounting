// Agent Thuế: việc chờ có tờ khai bổ sung kèm chứng từ đổi, nút lập nháp; sáu agent trên thẻ Agent; hướng dẫn mở được.
// Chạy trong lúc `python tests/live/t312.py run ui` còn đợi Enter (đơn vị T312). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/318-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    say(await t('agent-list').locator('.agent-card').count() === 6, 'thẻ Agent: đủ sáu agent'); await shot('sau-agent');
    await t('agent-tax-review').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(900);
    say(flat(await p.locator('.dlg').last().innerText()).includes('So lại tờ khai đã nộp'), 'ô cấu hình'); await shot('cau-hinh');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click();
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const list = t('agent-items');
    say(await list.locator('.agent-item', { hasText: 'đã nộp: sổ sách nay khác tờ khai' }).locator('.agent-docs .link-btn').count() > 0, 'tờ khai đã nộp lệch sổ: có chứng từ bấm mở được'); await shot('viec-cho');
    await list.locator('.agent-item', { hasText: 'số liệu đã đổi sau khi lập' }).getByRole('button', { name: 'Cập nhật số liệu tờ khai' }).click(); await p.waitForTimeout(2500);
    await p.evaluate(() => window.scrollTo(0, 99999)); await shot('viec-cho-2');
    say(await list.locator('.agent-item', { hasText: 'số liệu đã đổi sau khi lập' }).count() === 0, 'bấm cập nhật: việc xong');
    await list.locator('.agent-item', { hasText: 'chưa ghi kỳ' }).first().getByRole('button', { name: 'Mở màn' }).click(); await p.waitForTimeout(1800);
    say(p.url().includes('tax/payments'), 'mở đúng màn tiền thuế');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
