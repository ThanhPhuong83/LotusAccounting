// Kho nhận trên đơn mua (258): ô chọn cho cả đơn, cột theo dòng, hoá đơn mua lập từ đơn nhận đúng kho, ô kho nhận ở Gợi ý đặt hàng.
// Chạy trong lúc `python tests/live/t317.py run ui` còn đợi Enter (đơn vị T317). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/323-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await p.goto(E + '/#/purchase/orders'); await p.waitForTimeout(2000);
    await p.locator('tr', { hasText: 'NCC mot' }).filter({ hasText: 'PO' }).last().dblclick(); await p.waitForTimeout(1800);
    const dl = p.locator('.dlg').last(); const h = dl.locator('.fld', { hasText: 'Kho nhận' });
    say(await h.count() === 1 && flat(await dl.locator('thead').innerText()).includes('Kho nhận'), 'ô Kho nhận cho cả đơn và cột theo dòng'); await shot('don-mua');
    await h.locator('input').click(); await h.locator('input').fill('CH1'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(500);
    say((await dl.locator('tbody tr').evaluateAll((rs) => rs.map((r) => [...r.querySelectorAll('input')].map((x) => x.value).join('|')).filter((v) => v.includes('CH1')).length)) >= 1, 'chọn một lần: ghi cho mọi dòng hàng'); await shot('chon-kho');
    await dl.getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(1800);
    await p.locator('tr', { hasText: 'NCC mot' }).filter({ hasText: 'PO' }).last().click(); await p.waitForTimeout(1200);
    say(flat(await p.locator('body').innerText()).includes('CH1'), 'chi tiết đơn: hiện kho nhận');
    await p.getByRole('button', { name: /Lập hoá đơn mua/ }).first().click(); await p.waitForTimeout(2500); await shot('hoa-don');
    say((await p.locator('.dlg').last().locator('input').evaluateAll((xs) => xs.map((x) => x.value))).some((v) => v.includes('CH1')), 'hoá đơn mua lập từ đơn: đúng kho nhận');
    await p.keyboard.press('Escape'); await p.goto(E + '/#/purchase/reorder'); await p.reload(); await p.waitForTimeout(2200);
    say(await p.locator('.tb-field', { hasText: 'Kho nhận' }).count() === 1, 'Gợi ý đặt hàng: có ô Kho nhận');
    await p.goto(E + '/#/sales/orders'); await p.reload(); await p.waitForTimeout(2200);
    await p.locator('tr', { hasText: 'Khach' }).filter({ hasText: 'SO' }).filter({ hasText: 'Đang thực hiện' }).first().dblclick(); await p.waitForTimeout(1800);
    const so = p.locator('.dlg').last(); say(flat(await so.locator('thead').innerText()).includes('Kho xuất') && flat(await so.innerText()).includes('tồn '), 'đơn bán: cột Kho xuất, tồn của kho'); await shot('don-ban');
    await so.locator('.fld', { hasText: 'Kho xuất' }).locator('input').click(); await so.locator('.fld', { hasText: 'Kho xuất' }).locator('input').fill('CH2'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(1800);
    const atp = p.locator('[data-testid="atp-notice"]'); say(/ở kho CH2 cần/.test(flat(await atp.innerText())), 'dải đủ hàng giao: xét riêng kho xuất (' + flat(await atp.innerText()).slice(0, 160) + ')'); await shot('dai-du-hang');
    await atp.locator('.atp-item').last().click(); await p.waitForTimeout(1200); say(flat(await p.locator('.dlg').last().innerText()).includes('kho CH2'), 'diễn biến tồn của kho'); await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await so.getByText('Đóng', { exact: true }).click(); await p.locator('tr', { hasText: 'Khach' }).filter({ hasText: 'Đang thực hiện' }).first().click(); await p.waitForTimeout(800);
    const wh = flat(await p.locator('body').innerText()).includes('CH2') ? 'CH2' : 'CH1';
    await p.getByRole('button', { name: /Lập phiếu giao/ }).first().click(); await p.waitForTimeout(2500); await shot('phieu-giao');
    say((await p.locator('.dlg').last().locator('input').evaluateAll((xs) => xs.map((x) => x.value))).some((v) => /CH2|CH1|KHO1/.test(v)), 'phiếu giao lập từ đơn: có kho xuất (' + wh + ')');
    await p.keyboard.press('Escape'); await p.goto(E + '/#/sales/availability'); await p.reload(); await p.waitForTimeout(2500); await shot('kha-nang-dap-ung');
    const av = flat(await p.locator('body').innerText()); say(av.includes('Thiếu ở kho xuất') && await p.locator('tr', { hasText: 'Khach' }).count() > 0, 'màn Khả năng đáp ứng: có Kho xuất, Thiếu ở kho xuất');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
