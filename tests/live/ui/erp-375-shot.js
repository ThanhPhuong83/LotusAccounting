// Hai màn riêng (305): Xoá nợ phải thu khó đòi (lập xoá nợ: chọn đối tượng, tích hoá đơn, số xoá / bù dự phòng gợi ý; sổ theo dõi nợ đã xoá) và
// Dự phòng giảm giá hàng tồn kho (bảng tính, nhập giá trị thuần, mức dự phòng; các lần đã lập). Chạy sau `python tests/live/t375.py run`, trước clean.
// Tham số: <cid T375> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/375-${n}.png`, fullPage: true });
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Xoá nợ: ngày 31/12/2026, chọn KH2 → còn 0000002, 0000003
    await p.goto(E + '/#/ar/write-offs'); await p.reload(); await p.waitForTimeout(2000);
    const dateInp = p.locator('.toolbar .tb-field', { hasText: 'Ngày xoá nợ' }).locator('input').first();
    await dateInp.fill('31/12/2026'); await dateInp.press('Enter');
    await p.locator('button', { hasText: 'Tính' }).first().click(); await p.waitForTimeout(1500);
    const combo = p.locator('.toolbar .tb-field', { hasText: 'Đối tượng' }).locator('input').first();
    await combo.click(); await combo.fill('KH2'); await p.waitForTimeout(500); await combo.press('Enter'); await p.waitForTimeout(800);
    let body = flat(await p.locator('.split-fill').first().innerText());
    say(/0000002/.test(body) && /0000003/.test(body) && !/0000001/.test(body), 'lập xoá nợ: KH2 còn hoá đơn 0000002, 0000003 (0000001 đã xoá)');
    await p.locator('input[aria-label="Chọn 0000002"]').check(); await p.waitForTimeout(500);
    body = flat(await p.locator('.check-strip').first().innerText());
    say(/Đã chọn 1 khoản, xoá 40\.000\.000/.test(body) && /Bù bằng dự phòng 20\.000\.000/.test(body) && /Vào chi phí \(Nợ 6426\) 20\.000\.000/.test(body),
      'tích 0000002: xoá 40tr, gợi ý bù dự phòng 20tr (50%), vào chi phí 20tr — ' + body);
    await shot('lap-xoa-no');
    await p.locator('.seg button', { hasText: 'Sổ theo dõi nợ đã xoá' }).click(); await p.waitForTimeout(1500);
    body = flat(await p.locator('.split-fill').first().innerText());
    say(/0000001/.test(body) && /6\.000\.000/.test(body) && /10\/12\/2036/.test(body), 'sổ theo dõi: 0000001 6tr, theo dõi đến 10/12/2036');
    await p.locator('.dg-row, tbody tr', { hasText: '0000001' }).first().click(); await p.waitForTimeout(400);
    await p.locator('button', { hasText: 'Thu hồi nợ' }).click(); await p.waitForTimeout(800);
    say(await p.locator('.dialog, [role=dialog]').filter({ hasText: 'Thu hồi nợ đã xoá' }).count() > 0, 'hộp thu hồi nợ mở');
    await shot('thu-hoi');
    await p.keyboard.press('Escape'); await p.waitForTimeout(300);

    // ---- Dự phòng giảm giá hàng tồn kho: ngày 31/12/2026
    await p.goto(E + '/#/inventory/provision'); await p.waitForTimeout(2000);
    const d2 = p.locator('.toolbar .tb-field', { hasText: 'Ngày lập' }).locator('input').first();
    await d2.fill('31/12/2026'); await d2.press('Enter');
    await p.locator('button', { hasText: 'Tính' }).first().click(); await p.waitForTimeout(1500);
    body = flat(await p.locator('.split-fill').first().innerText());
    say(/HH1/.test(body) && /950\.000/.test(body) && /Dự phòng cần có 13\.500\.000/.test(body) && /Không chênh lệch/.test(body),
      'bảng tính 31/12: HH1 giá bán gần nhất 950.000, cần có 13,5tr = số dư, không chênh lệch');
    await shot('bang-tinh');
    await p.locator('.seg button', { hasText: 'Các lần đã lập' }).click(); await p.waitForTimeout(1500);
    body = flat(await p.locator('.split-fill').first().innerText());
    say(/31\/12\/2026/.test(body) && /13\.500\.000/.test(body), 'các lần đã lập: lần 31/12/2026 13,5tr');
    await p.locator('.dg-row, tbody tr', { hasText: '31/12/2026' }).first().click(); await p.waitForTimeout(300);
    await p.locator('button', { hasText: 'Xem bảng tổng hợp' }).click(); await p.waitForTimeout(1200);
    say(/850\.000/.test(flat(await p.locator('.dialog, [role=dialog]').last().innerText())), 'bảng tổng hợp: HH1 giá trị thuần 850.000');
    await shot('tong-hop');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
