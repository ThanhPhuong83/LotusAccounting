// Agent Tồn kho, đặt hàng: bảng đặt hàng của nhà cung cấp, lập đơn mua nháp, danh sách kèm theo; màn Gợi ý đặt hàng hiện lượng đang chờ.
// Chạy trong lúc `python tests/live/t315.py run ui` còn đợi Enter (đơn vị T315). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/321-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-stock-watch').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(900);
    say(flat(await p.locator('.dlg').last().innerText()).includes('Báo hàng không xuất từ'), 'ô cấu hình');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click();
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500); await shot('viec-cho');
    const it = t('agent-items').locator('.agent-item', { hasText: 'NCC mot' }).filter({ hasText: 'cần đặt thêm' });
    await it.scrollIntoViewIfNeeded(); await shot('dat-hang');
    await it.locator('td input.num, td input').nth(1).fill('7'); await it.locator('td input').nth(1).blur(); await p.waitForTimeout(300);
    say(flat(await it.innerText()).includes('140.000 chưa thuế'), 'sửa số lượng: thành tiền đổi theo');
    await it.getByRole('button', { name: /Lập đơn mua nháp 1 mặt hàng/ }).click(); await p.waitForTimeout(2500);
    say(await it.count() === 0, 'lập đơn nháp: việc xong'); await shot('sau-khi-lap');
    await p.goto(E + '/#/purchase/reorder'); await p.waitForTimeout(2000);
    say(flat(await p.locator('body').innerText()).includes('chờ 7'), 'màn Gợi ý đặt hàng: hiện lượng đang chờ'); await shot('goi-y');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
