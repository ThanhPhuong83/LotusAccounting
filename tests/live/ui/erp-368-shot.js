// Chuẩn bị theo thứ tự (301): thẻ Chuẩn bị theo thứ tự (nhóm, ma trận dạng bảng chéo theo trung tâm / danh sách, sửa ô, lưu), cột Nhóm chuẩn bị ở quy trình công nghệ và
// hộp Sửa công đoạn của lệnh, bảng giờ, ca ghi nhóm trên thanh và giờ chuẩn bị đã dùng trong hộp ghim.
// Chạy trong lúc `python tests/live/t357.py run ui` còn đợi Enter (đơn vị T357). Tham số: "<cid>|<ngày mai>|<lệnh ghế trắng>|<lệnh bàn>|<lệnh ghế đen>" <thư mục ảnh>.
// Lúc vào: TRANG, DEN; ma trận mọi trung tâm TRANG → DEN 0,5, tổ sơn Bất kỳ → TRANG 1,5; ghế đen ghim 8:00, ghế trắng sau (1,5 giờ chuẩn bị), bàn nhóm DEN ở lệnh.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1, ca, cb, cc] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/368-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const toast = async () => { await p.waitForTimeout(1800); return (await p.locator('.toast').allInnerTexts()).join(' | '); };

    // ---- Thẻ Chuẩn bị theo thứ tự
    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await id('op-tab-setup').click(); await p.waitForTimeout(1500);
    const groups = flat(await id('su-groups').innerText());
    say(/TRANG/.test(groups) && /DEN/.test(groups), 'nhóm chuẩn bị: TRANG, DEN');
    const cell = async (f, t) => id(`su-cell-${f}-${t}`).locator('input').inputValue();
    say(await cell('TRANG', 'DEN') === '0,5' && await cell('any', 'TRANG') === '' && await cell('DEN', 'DEN') === '', 'bảng chéo mọi trung tâm: TRANG → DEN 0,5; dòng tổ sơn không hiện ở mọi trung tâm');
    say(await id('su-cell-DEN-DEN').locator('input').getAttribute('placeholder') === '0' && await id('su-cell-TRANG-DEN').locator('input').getAttribute('placeholder') === 'quy trình', 'ô trống: cùng nhóm ghi 0, khác nhóm ghi quy trình');
    await id('su-scope').selectOption({ label: 'SON Tổ sơn' }); await p.waitForTimeout(400);
    say(await cell('any', 'TRANG') === '1,5', 'bảng chéo tổ sơn: Bất kỳ → TRANG 1,5');
    // Ô DEN → TRANG ở tổ sơn: đúng cặp của trung tâm, đứng trước dòng Bất kỳ → TRANG 1,5.
    const inp = id('su-cell-DEN-TRANG').locator('input');
    await inp.click(); await inp.fill('0,75'); await inp.press('Tab'); await p.waitForTimeout(300);
    say(await id('su-dirty').count() === 1, 'sửa ô DEN → TRANG của tổ sơn: báo chưa lưu');
    await shot('ma-tran');
    await id('su-save').click();
    const t1 = await toast();
    say(/Đã lưu 3 dòng ma trận/.test(t1) && await id('su-dirty').count() === 0, 'lưu ma trận: 3 dòng, xếp lại giờ, ca (' + t1 + ')');
    await id('su-view-list').click(); await p.waitForTimeout(500);
    const list = flat(await id('su-rules').innerText());
    say((await id('su-rules').locator('tbody tr').count()) === 3 && await id('su-r-wc-0').inputValue() === '', 'dạng danh sách: 3 dòng, dòng đầu mọi trung tâm');

    // ---- Quy trình: cột Nhóm chuẩn bị
    await id('op-tab-routings').click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'GTRANG' }).first().dblclick(); await p.waitForTimeout(1500);
    say(/TRANG/.test(await id('rt-sg-10').locator('option:checked').innerText()), 'quy trình ghế trắng: Nhóm chuẩn bị TRANG');
    await shot('quy-trinh');
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    // ---- Bảng giờ, ca
    await id('op-tab-board').click(); await p.waitForTimeout(1500);
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1200);
    const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
    await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    say(flat(await id(`shb-sg-${cc}-10`).first().innerText()).includes('DEN') && flat(await id(`shb-sg-${ca}-10`).first().innerText()).includes('TRANG'), 'thanh ghi nhóm chuẩn bị: ghế đen DEN, ghế trắng TRANG');
    const title = await id(`shb-bar-${ca}-10`).first().getAttribute('title');
    say(/Chuẩn bị 0,75 giờ \(đổi DEN → TRANG; quy trình 1 giờ\)/.test(title), 'chú thích thanh: chuẩn bị 0,75 giờ đổi DEN → TRANG (dòng tổ sơn vừa nhập) — ' + title.split('\n').find((x) => x.startsWith('Chuẩn bị')));
    await shot('bang-gio');
    await id(`shb-bar-${cb}-10`).first().click(); await p.waitForTimeout(800);
    const ps = flat(await id('pin-setup').innerText());
    say(/Chuẩn bị 0,5 giờ \(đổi TRANG → DEN; quy trình 1 giờ\)/.test(ps), 'hộp ghim bàn (nhóm DEN ở lệnh): chuẩn bị 0,5 giờ đổi TRANG → DEN (' + ps + ')');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);

    // ---- Lệnh sản xuất: Sửa công đoạn có cột Nhóm chuẩn bị
    await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: cb }).first().click(); await p.waitForTimeout(1200);
    await p.locator('button.tab', { hasText: 'Công đoạn' }).first().click(); await p.waitForTimeout(800);
    await id('po-op-edit').click(); await p.waitForTimeout(1200);
    say(/DEN/.test(await id('op-ed-sg-10').locator('option:checked').innerText()), 'Sửa công đoạn của lệnh bàn: Nhóm chuẩn bị DEN');
    await shot('lenh');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
