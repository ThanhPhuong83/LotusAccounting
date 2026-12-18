// Đơn bán lấy hàng từ kho khác: hộp Nguồn khác ở Khả năng đáp ứng đơn bán — gợi ý chia phần thiếu, Xuất từ kho này (chia dòng), Chia theo gợi ý; đơn bán sau khi chia.
// Chạy trong lúc `python tests/live/t346.py run ui` còn đợi Enter (đơn vị T346). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/356-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/sales/availability'); await p.reload(); await p.waitForTimeout(2500);
    const row = () => p.locator('.dg-row, tbody tr', { hasText: 'DB05' }).first();
    say(/Cần chuyển kho/.test(flat(await row().innerText())), 'DB05 (8 ghế ở K2, K2 dư 2): Cần chuyển kho');
    await row().locator('[data-testid^="atp-src-"]').click(); await p.waitForTimeout(1500);
    say(/thiếu ở kho xuất 6/.test(flat(await id('src-head').innerText())), 'hộp nguồn khác: thiếu 6 ở K2');
    const sg = flat(await id('src-suggest').innerText());
    say(/K4 6/.test(sg) && !/K5/.test(sg), 'gợi ý xuất thẳng phần thiếu: K4 6 (K4 đủ đúng hạn xếp trước)');
    await shot('nguon');

    // Xuất 3 từ K5 (chia dòng)
    const k5 = p.locator('[data-testid="src-table"] tr', { hasText: 'K5' });
    await k5.locator('input').fill('3');
    await id('src-ship-K5').click(); await p.waitForTimeout(600);
    const cf = flat(await id('split-confirm').innerText());
    say(/Chia dòng GHE/.test(cf) && /3 Cái xuất ở K5/.test(cf) && /giữ kho K2/.test(cf), 'xác nhận chia: 3 xuất ở K5, phần còn lại giữ K2');
    await shot('xac-nhan');
    await p.locator('.dlg').last().getByRole('button', { name: 'Chia dòng' }).click(); await p.waitForTimeout(2000);
    const t1 = flat(await p.locator('.toast').last().innerText().catch(() => ''));
    say(/Đã chia dòng/.test(t1) && /K5 3/.test(t1), 'thông báo: đã chia dòng, K5 3');
    say(await id('src-table').count() === 0, 'hộp nguồn khác đóng, lưới tải lại');

    // Mở lại: còn thiếu 3 → Chia theo gợi ý (K4 3)
    await row().locator('[data-testid^="atp-src-"]').click(); await p.waitForTimeout(1500);
    say(/thiếu ở kho xuất 3/.test(flat(await id('src-head').innerText())) && /K4 3/.test(flat(await id('src-suggest').innerText())), 'còn thiếu 3, gợi ý K4 3');
    await id('src-split-suggest').click(); await p.waitForTimeout(600);
    await p.locator('.dlg').last().getByRole('button', { name: 'Chia dòng' }).click(); await p.waitForTimeout(2500);
    say(await p.locator('.dg-row, tbody tr', { hasText: 'DB05' }).count() === 0, 'DB05 hết thiếu hàng (lưới chỉ dòng không đủ)');
    await shot('sau-chia');

    // Đơn bán: 3 dòng ghế ở K2, K4, K5
    await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: 'DB05' }).first().dblclick(); await p.waitForTimeout(2500);
    const ed = flat(await p.locator('.dlg, .editor, main').last().innerText());
    const vals = await p.locator('.dlg input, main input').evaluateAll((xs) => xs.map((x) => x.value).join(' '));
    say(/K2/.test(ed + vals) && /K4/.test(ed + vals) && /K5/.test(ed + vals), 'đơn DB05 có dòng ở K2, K4, K5');
    await shot('don');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
