// Cách thả trên bảng giờ, ca (299): ô Khi thả (Chèn / Chỉ giờ trống / Cho chồng, nhớ trên máy), thanh ghim cho chồng viền đứt, hàng thêm dòng; hộp ghim có Cách đặt;
// chỉ giờ trống tìm khoảng trống; kéo thả cho chồng. Chạy trong lúc `python tests/live/t354.py run ui` còn đợi Enter (đơn vị T354).
// Tham số: "<company_id>|<ngày mai yyyy-mm-dd>|<mã A>|<mã B>|<mã C>" <thư mục ảnh>. Lúc vào: A ghim chèn 13–16, C ghim cho chồng 13–14, B tự xếp 8–10 (ca 8–16).
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1, codeA, codeB, codeC] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/364-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const open = async () => {
      await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
      await p.getByRole('button', { name: 'Bảng lịch' }).first().click(); await p.waitForTimeout(1500);
      await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1200);
      const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
      await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    };
    const toast = async () => { await p.waitForTimeout(1800); return (await p.locator('.toast').allInnerTexts()).join(' | '); };
    const bar = (code) => id(`shb-bar-${code}-10`).first();
    await open();

    say(await id('shb-mode-insert').evaluate((x) => x.classList.contains('on')), 'Khi thả: mặc định Chèn');
    say(await bar(codeC).evaluate((x) => x.classList.contains('shb-overlap')) && /\(cho chồng\)/.test(await bar(codeC).getAttribute('title')), 'C ghim cho chồng: viền đứt, rê chuột ghi (cho chồng)');
    const tr = await id('shb-CAT').locator('.shb-track').boundingBox();
    say(tr.height > 60, `hàng CAT thêm dòng cho việc chạy chồng (${Math.round(tr.height)} px)`);
    await shot('cho-chong');

    // Hộp ghim của B: Cách đặt = Chèn (theo ô Khi thả); chọn Chỉ giờ trống 12:30 → 13–16 đã kín → sáng hôm sau
    let bb = await bar(codeB).boundingBox();
    await p.mouse.click(bb.x + 10, bb.y + bb.height / 2); await p.waitForTimeout(600);
    say(await id('pin-mode').inputValue() === 'insert', 'hộp ghim: Cách đặt mặc định Chèn');
    await id('pin-time').fill('12:30'); await id('pin-mode').selectOption('gap');
    say(/Chỉ giờ trống: Vào khoảng trống đầu tiên/.test(await p.locator('.dlg').last().innerText()), 'hộp ghim: giải thích cách đặt đã chọn');
    await shot('hop-ghim');
    await id('pin-save').click();
    let tx = await toast();
    say(new RegExp(`Đã ghim vào giờ trống ${codeB} CĐ 10: 08:00`).test(tx) && /Chỉ giờ trống/.test(tx), `B chỉ giờ trống từ 12:30: sang 8:00 hôm sau (${tx})`);
    await p.waitForTimeout(1200);

    // Chọn Cho chồng — nhớ sau khi tải lại
    await id('shb-mode-overlap').click();
    await open();
    say(await id('shb-mode-overlap').evaluate((x) => x.classList.contains('on')), 'Khi thả: nhớ Cho chồng sau khi tải lại');
    // Kéo C sang phải 1 giờ (khung 8–16 = 8 giờ): 14:00, chạy chồng A
    const track = await id('shb-CAT').locator('.shb-track').boundingBox();
    bb = await bar(codeC).boundingBox();
    await p.mouse.move(bb.x + 10, bb.y + bb.height / 2); await p.mouse.down();
    for (let k = 1; k <= 8; k++) await p.mouse.move(bb.x + 10 + (track.width / 8) * k / 8, bb.y + bb.height / 2);
    const ghost = await id('shb-ghost').innerText().catch(() => '');
    say(/→ CAT 14:00/.test(ghost) && /Cho chồng/.test(ghost), `nhãn cạnh con trỏ ghi giờ và cách thả (${ghost})`);
    await p.mouse.up();
    tx = await toast();
    say(new RegExp(`Đã ghim cho chồng ${codeC} CĐ 10: 14:00`).test(tx) && new RegExp(`chạy chồng với ${codeA}`).test(tx), `thả cho chồng 14:00: báo chạy chồng với A (${tx})`);
    await p.waitForTimeout(1200);
    say(await bar(codeC).evaluate((x) => x.classList.contains('shb-overlap')), 'C vẫn là ghim cho chồng');
    await shot('sau-keo');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
