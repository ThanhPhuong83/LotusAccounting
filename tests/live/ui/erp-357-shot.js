// Làm thêm giờ ngoài ca (292): thẻ Làm thêm giờ ở Công đoạn sản xuất (danh sách, cảnh báo giới hạn, thêm / sửa / bỏ), bảng lịch ghi "+… làm thêm", bảng giờ, ca có khung làm thêm,
// Tuỳ chọn giới hạn năm. Chạy trong lúc `python tests/live/t347.py run ui` còn đợi Enter (đơn vị T347). Tham số: "<company_id>|<ngày mai yyyy-mm-dd>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const add = (iso, n) => { const d = new Date(`${iso}T00:00:00`); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/357-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await id('op-tab-overtime').click(); await p.waitForTimeout(1200);
    const dates = p.locator('.toolbar', { has: id('ot-add') }).locator('input:not(.date-native)');
    await dates.nth(0).fill(vn(day1)); await dates.nth(0).press('Enter');
    await dates.nth(1).fill(vn(add(day1, 3))); await dates.nth(1).press('Enter'); await p.waitForTimeout(1500);
    const rows = () => p.locator('.dg-row, tbody tr').filter({ hasText: /CAT|MAY/ });
    say(await rows().count() === 4, `danh sách: 4 lần làm thêm (${await rows().count()})`);
    const warn = flat(await id('ot-warn').innerText());
    say(/quá 50% giờ làm việc bình thường/.test(warn) && /\(ngày nghỉ\)/.test(warn), 'cảnh báo: quá 50% giờ bình thường, ngày nghỉ quá 12 giờ');
    say(/CAT 20,5 giờ/.test(flat(await id('ot-totals').innerText())), 'tổng theo trung tâm: CAT 4 + 13 + 3,5 = 20,5 giờ');
    await shot('danh-sach');

    // Thêm MAY ngày +4 17:00–19:00
    await id('ot-add').click(); await p.waitForTimeout(600);
    await id('ot-centers').locator('label', { hasText: 'MAY' }).locator('input').check();
    const dlg = p.locator('.dlg').last();
    const di = dlg.locator('.form-grid input:not(.date-native)').first();
    await di.fill(vn(add(day1, 3))); await di.press('Enter');
    await id('ot-start').fill('17:00'); await id('ot-end').fill('19:00'); await id('ot-note').fill('Thử giao diện');
    await shot('them');
    await id('ot-save').click(); await p.waitForTimeout(1800);
    say(await rows().count() === 5, 'thêm: 5 dòng');
    const may = rows().filter({ hasText: 'Thử giao diện' });
    // Sửa thành 17:00–20:00
    await may.locator('[data-testid^="ot-edit-"]').click(); await p.waitForTimeout(600);
    await id('ot-end').fill('20:00'); await id('ot-save').click(); await p.waitForTimeout(1500);
    say(/20:00/.test(flat(await may.innerText())) && /\b3\b/.test(flat(await may.innerText())), 'sửa: đến 20:00, 3 giờ');
    // Trùng ca: lỗi trong hộp
    await may.locator('[data-testid^="ot-edit-"]').click(); await p.waitForTimeout(600);
    await id('ot-start').fill('15:00'); await id('ot-save').click(); await p.waitForTimeout(1000);
    say(/trùng ca C1/.test(await id('ot-err').innerText()), 'sửa trùng ca: báo lỗi trong hộp');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ' }).click(); await p.waitForTimeout(400);
    await may.locator('[data-testid^="ot-del-"]').click(); await p.waitForTimeout(500);
    await p.locator('.dlg').last().getByRole('button', { name: 'Bỏ' }).click(); await p.waitForTimeout(1500);
    say(await rows().count() === 4, 'bỏ: còn 4 dòng');

    // Bảng lịch theo ngày: ô ngày +1 ghi "+4 làm thêm"
    await p.getByRole('button', { name: 'Bảng lịch' }).first().click(); await p.waitForTimeout(2000);
    say(/\+4 làm thêm/.test(await id(`sb-ot-CAT-${day1}`).innerText().catch(() => '')), 'bảng lịch: ô CAT ngày +1 ghi +4 làm thêm');
    await shot('bang-lich');
    // Bảng giờ, ca ngày +1: khung làm thêm, đoạn việc trong khung làm thêm
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1500);
    const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
    await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    say(await id('shb-ot-CAT').count() >= 1, 'bảng giờ, ca: có khung làm thêm của CAT');
    const titles = await p.locator('.shb-bar').evaluateAll((xs) => xs.map((x) => x.getAttribute('title') || ''));
    say(titles.some((t) => /Làm thêm giờ: 16:00/.test(t)), 'đoạn việc 16:00 nằm trong khung làm thêm giờ');
    await shot('bang-gio-ca');

    await id('op-settings').click(); await p.waitForTimeout(800);
    say(/300 giờ/.test(await id('ops-ot-limit').locator('input').inputValue()), 'Tuỳ chọn: giới hạn làm thêm 300 giờ / năm');
    await shot('tuy-chon');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ' }).click();
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
