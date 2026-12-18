// Kéo thả trên bảng giờ, ca (293): kéo thanh công đoạn sang giờ khác (ghim), kéo sang hàng trung tâm làm thay, nhãn cạnh con trỏ, biểu tượng ghim, bấm mở hộp ghim / bỏ ghim,
// chọn thanh bằng bàn phím. Chạy trong lúc `python tests/live/t348.py run ui` còn đợi Enter (đơn vị T348).
// Tham số: "<company_id>|<ngày mai yyyy-mm-dd>|<lệnh A>|<lệnh B>" <thư mục ảnh>. Lúc này: Cắt của B ghim CAT 8:00–11:00, Cắt của A ghim CAT2 8:00–11:00, May của B ghim 13:00.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1, codeA, codeB] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/358-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await p.getByRole('button', { name: 'Bảng lịch' }).first().click(); await p.waitForTimeout(1500);
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1200);
    const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
    await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    const toast = async () => { await p.waitForTimeout(1800); return (await p.locator('.toast').allInnerTexts()).join(' | '); };
    const bar = (code, seq) => id(`shb-bar-${code}-${seq}`).first();

    say(await bar(codeB, 10).locator('.shb-pin-ico').count() === 1, 'thanh ghim có biểu tượng ghim');
    say(/Đã ghim giờ bắt đầu/.test(await bar(codeB, 10).getAttribute('title')), 'rê chuột: ghi giờ đã ghim, cách kéo');
    await shot('truoc');

    // Kéo Cắt của B sang phải 1 giờ (khung 8:00–16:00 = 8 giờ trên chiều rộng hàng)
    const track = await id('shb-CAT').locator('.shb-track').boundingBox();
    let bb = await bar(codeB, 10).boundingBox();
    await p.mouse.move(bb.x + 10, bb.y + bb.height / 2); await p.mouse.down();
    for (let k = 1; k <= 8; k++) await p.mouse.move(bb.x + 10 + (track.width / 8) * k / 8, bb.y + bb.height / 2);
    const ghost = await id('shb-ghost').innerText().catch(() => '');
    say(/→ CAT 09:00/.test(ghost), `nhãn cạnh con trỏ: → CAT 09:00 (${ghost})`);
    await shot('dang-keo');
    await p.mouse.up();
    let tx = await toast();
    say(new RegExp(`Đã ghim ${codeB} CĐ 10: 09:00`).test(tx), `thả: ghim Cắt của B 09:00 (${tx})`);
    await p.waitForTimeout(1500);

    // Kéo Cắt của A từ hàng CAT2 xuống hàng CAT (cùng giờ 8:00): CAT đang ghim B 9–12 → A lấy giờ trống kế tiếp, có lưu ý
    bb = await bar(codeA, 10).boundingBox();
    const rowCat = await id('shb-CAT').boundingBox();
    await p.mouse.move(bb.x + 10, bb.y + bb.height / 2); await p.mouse.down();
    for (let k = 1; k <= 8; k++) await p.mouse.move(bb.x + 10, bb.y + bb.height / 2 + (rowCat.y + 15 - bb.y - bb.height / 2) * k / 8);
    say(/→ CAT 08:00/.test(await id('shb-ghost').innerText().catch(() => '')), 'kéo sang hàng CAT: nhãn → CAT 08:00');
    say(await p.locator('[data-testid="shb-CAT"].shb-drop').count() === 1, 'hàng trung tâm dưới con trỏ được tô');
    await p.mouse.up();
    tx = await toast();
    say(new RegExp(`Đã ghim ${codeA} CĐ 10 sang CAT`).test(tx) && /bắt đầu 12:00|bắt đầu 13:00/.test(tx), `thả sang CAT: chuyển trung tâm, giờ trống kế tiếp (${tx})`);
    await p.waitForTimeout(1200);
    say(await id('shb-CAT').locator(`[data-testid="shb-bar-${codeA}-10"]`).count() >= 1, 'thanh Cắt của A nằm ở hàng CAT');
    await shot('sau-keo');

    // Bấm (không kéo) mở hộp, bỏ ghim
    bb = await bar(codeB, 10).boundingBox();
    await p.mouse.click(bb.x + 10, bb.y + bb.height / 2); await p.waitForTimeout(600);
    say(await id('pin-clear').count() === 1, 'bấm thanh: mở hộp ghim, có nút Bỏ ghim');
    await shot('hop-ghim');
    await id('pin-clear').click();
    tx = await toast();
    say(new RegExp(`Đã bỏ ghim ${codeB} CĐ 10`).test(tx), 'bỏ ghim');
    await p.waitForTimeout(1200);
    say(await bar(codeB, 10).locator('.shb-pin-ico').count() === 0, 'thanh hết biểu tượng ghim');

    // Bàn phím: Tab tới thanh May của A, Enter, đặt 14:00, Ghim giờ
    await bar(codeA, 20).focus(); await p.keyboard.press('Enter'); await p.waitForTimeout(600);
    await id('pin-time').fill('14:00'); await id('pin-save').click();
    tx = await toast();
    say(new RegExp(`Đã ghim ${codeA} CĐ 20`).test(tx), `bàn phím: ghim May của A (${tx})`);
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
