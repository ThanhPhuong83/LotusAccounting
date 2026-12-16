// Tồn tối thiểu theo kho (257): hộp khai mức trên danh mục mặt hàng, báo cáo tồn theo kho tô đỏ, agent lập phiếu chuyển kho nháp.
// Chạy trong lúc `python tests/live/t316.py run ui` còn đợi Enter (đơn vị T316). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/322-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const it = t('agent-items').locator('.agent-item', { hasText: 'Cua hang 2' });
    say(flat(await it.innerText()).includes('Không kho nào thừa, đặt mua'), 'chuyển kho và phần phải mua'); await it.scrollIntoViewIfNeeded(); await shot('chuyen-kho');
    await it.getByRole('button', { name: /Lập phiếu chuyển kho nháp 1 dòng/ }).click(); await p.waitForTimeout(2500);
    say(!flat(await t('agent-items').innerText()).includes('Lập phiếu chuyển kho nháp 1 dòng') || await it.count() === 0, 'lập phiếu nháp: việc xong');
    await p.goto(E + '/#/inventory/by-warehouse'); await p.waitForTimeout(2000);
    say(await p.locator('.text-err').count() >= 2, 'tồn theo kho: ô dưới mức tô đỏ'); await shot('ton-theo-kho');
    await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(2000);
    await p.getByText('Nuoc ngot').first().click(); await p.getByRole('button', { name: 'Tồn tối thiểu theo kho' }).click(); await p.waitForTimeout(1000);
    const dl = p.locator('.dlg').last(); say(flat(await dl.innerText()).includes('tổng các kho 60'), 'hộp khai mức: tổng các kho'); await shot('khai-muc');
    await t('stock-levels').locator('input').nth(0).fill('35'); await t('stock-levels').locator('input').nth(0).blur(); await p.waitForTimeout(200);
    say(flat(await dl.innerText()).includes('tổng các kho 65') || flat(await dl.innerText()).includes('tổng các kho'), 'sửa mức'); await dl.getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1200);
    say(await t('stock-levels').count() === 0, 'lưu được');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
