// Số máy làm thêm giờ (298): cột Số máy, Giờ máy ở thẻ Làm thêm giờ; hộp sửa có Số máy làm thêm (trống = mọi máy); bảng giờ, ca ghi "(1 máy)" và sọc làm thêm chỉ phủ hàng Máy 1;
// Việc cần làm nhắc làm thêm vượt giới hạn. Chạy trong lúc `python tests/live/t353.py run ui` còn đợi Enter (đơn vị T353). Tham số: "<company_id>|<ngày mai yyyy-mm-dd>" <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/363-${n}.png`, fullPage: true });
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
    const rows = () => p.locator('.dg-row, tbody tr').filter({ hasText: 'MAY' });
    say(await rows().count() === 2, `danh sách: 2 lần làm thêm (${await rows().count()})`);
    const one = rows().filter({ hasText: '19:00' });
    say(/1 \/ 2/.test(flat(await one.innerText())), 'cột Số máy: 1 / 2');
    const all = rows().filter({ hasText: '21:00' });
    say(/2 \(mọi máy\)/.test(flat(await all.innerText())), 'lần không ghi số máy: 2 (mọi máy)');
    say(/quá 50%/.test(flat(await id('ot-warn').innerText())), 'cảnh báo quá 50% của lần 5 giờ');
    await shot('danh-sach');

    // Sửa: trống = mọi máy, rồi đặt lại 1
    await one.locator('[data-testid^="ot-edit-"]').click(); await p.waitForTimeout(600);
    say(await id('ot-units').inputValue() === '1', 'hộp sửa: Số máy làm thêm = 1');
    await shot('sua');
    await id('ot-units').fill(''); await id('ot-save').click(); await p.waitForTimeout(1500);
    say(/2 \(mọi máy\)/.test(flat(await one.innerText())), 'để trống: mọi máy');
    await one.locator('[data-testid^="ot-edit-"]').click(); await p.waitForTimeout(600);
    await id('ot-units').fill('3'); await id('ot-save').click(); await p.waitForTimeout(1000);
    say(/từ 1 đến 2/.test(await id('ot-err').innerText()), 'số máy 3 > 2: báo lỗi trong hộp');
    await id('ot-units').fill('1'); await id('ot-save').click(); await p.waitForTimeout(1500);
    say(/1 \/ 2/.test(flat(await one.innerText())), 'đặt lại 1 máy');

    // Bảng giờ, ca ngày +1
    await p.getByRole('button', { name: 'Bảng lịch' }).first().click(); await p.waitForTimeout(2000);
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1500);
    const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
    await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    const ot = id('shb-ot-MAY').first();
    say(/\(1 máy\)/.test(await ot.innerText()), 'khung làm thêm ghi (1 máy)');
    const track = await id('shb-MAY').locator('.shb-track').boundingBox(); const ob = await ot.boundingBox();
    say(ob.height < track.height * 0.7, `sọc làm thêm chỉ phủ hàng Máy 1 (${Math.round(ob.height)} / ${Math.round(track.height)} px)`);
    const titles = await id('shb-MAY').locator('.shb-bar').evaluateAll((xs) => xs.map((x) => x.getAttribute('title') || ''));
    say(titles.filter((t) => /Làm thêm giờ: 16:00/.test(t)).length === 1, 'chỉ một đoạn việc trong khung làm thêm');
    await shot('bang-gio-ca');

    // Việc cần làm
    await p.goto(E + '/#/overview/todo'); await p.waitForTimeout(2500);
    const body = flat(await p.locator('main, .content, body').first().innerText());
    say(/cảnh báo làm thêm giờ vượt giới hạn/.test(body), 'Việc cần làm: nhắc làm thêm vượt giới hạn');
    await shot('viec-can-lam');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
