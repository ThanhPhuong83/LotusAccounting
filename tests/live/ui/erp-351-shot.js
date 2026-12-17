// Nhiều nhà máy (288): cột Nguồn khác ở Khả năng đáp ứng đơn bán, hộp gợi ý kho / nhà máy khác, cột phiếu xuất kho 03/XKNB ở lệnh điều chuyển, mở thẳng hộp lập phiếu.
// Chạy trong lúc `python tests/live/t341.py run ui` còn đợi Enter (đơn vị T341). Tham số: "<company_id>|<số lệnh điều chuyển>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, trNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/351-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/sales/availability'); await p.reload(); await p.waitForTimeout(2500);
    const row = p.locator('.dg-row, tbody tr', { hasText: 'DB03' }).first();
    say(/Cần chuyển kho/.test(flat(await row.innerText())), 'DB03 (K2 thiếu 5): Cần chuyển kho');
    await row.locator('[data-testid^="atp-src-"]').click(); await p.waitForTimeout(1500);
    const head = flat(await id('src-head').innerText());
    say(/Kho xuất K2/.test(head) && /thiếu ở kho xuất 5/.test(head), 'hộp nguồn khác: kho xuất K2, thiếu 5');
    const tb = flat(await id('src-table').innerText());
    say(/K1B/.test(tb) && !/\bK1 Kho NM1\b/.test(tb) && /chưa khai/.test(tb) && /Đủ một phần/.test(tb), 'chỉ K1B dư 3 (K1 đã hứa hết cho DB01); chưa khai số ngày vận chuyển NM1 → NM2');
    await shot('nguon-khac');
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    await p.goto(E + '/#/inventory/plant-transfers'); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: trNo }).first().click(); await p.waitForTimeout(1500);
    const mv = flat(await id('pt-moves').innerText());
    say(/Phiếu xuất kho 03\/XKNB/.test(mv) && /Sửa phiếu nháp/.test(mv), 'lệnh điều chuyển: cột phiếu xuất kho, lần xuất có phiếu nháp');
    await shot('lenh');
    await id('pt-moves').getByRole('button', { name: 'Sửa phiếu nháp' }).click(); await p.waitForTimeout(3000);
    say(/invoice\/stock-transfers/.test(p.url()), 'mở màn phiếu xuất kho điện tử');
    const dlg = flat(await p.locator('.dlg').last().innerText().catch(() => ''));
    say(new RegExp('Lệnh điều chuyển ' + trNo).test(dlg) || (await p.locator('.dlg input').evaluateAll((xs, no) => xs.some((x) => (x.value || '').includes('Lệnh điều chuyển ' + no)), trNo)), 'hộp lập phiếu mở sẵn, lệnh điều động nội bộ = lệnh điều chuyển');
    await shot('pxk');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
