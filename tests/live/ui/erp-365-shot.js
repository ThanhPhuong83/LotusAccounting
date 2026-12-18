// Ghim cả chuỗi công đoạn trên bảng giờ, ca (300): ô Kéo cả công đoạn sau (nhớ trên máy), nhãn kéo, thông báo giờ từng công đoạn của chuỗi, hộp ghim có ô Cả các công đoạn sau
// và nút Bỏ ghim cả chuỗi. Chạy trong lúc `python tests/live/t355.py run ui` còn đợi Enter (đơn vị T355). Tham số: "<company_id>|<ngày mai yyyy-mm-dd>|<mã lệnh ghế>" <thư mục ảnh>.
// Lúc vào: bàn May 8–11, ghế Cắt 8–10, May 11–12 (ca 8–16), không ghim.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1, codeG] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/365-${n}.png`, fullPage: true });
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
    const bar = (seq) => id(`shb-bar-${codeG}-${seq}`).first();
    await open();

    say(!(await id('shb-chain').isChecked()), 'Kéo cả công đoạn sau: mặc định tắt');
    await id('shb-chain').check();
    await open();
    say(await id('shb-chain').isChecked(), 'nhớ Kéo cả công đoạn sau sau khi tải lại');

    // Kéo Cắt của ghế sang phải 5 giờ (khung 8–16 = 8 giờ): 13:00; May ghim nối tiếp 15–16
    const track = await id('shb-CAT').locator('.shb-track').boundingBox();
    const bb = await bar(10).boundingBox();
    await p.mouse.move(bb.x + 10, bb.y + bb.height / 2); await p.mouse.down();
    for (let k = 1; k <= 10; k++) await p.mouse.move(bb.x + 10 + (track.width * 5 / 8) * k / 10, bb.y + bb.height / 2);
    const ghost = await id('shb-ghost').innerText().catch(() => '');
    say(/→ CAT 13:00/.test(ghost) && /cả công đoạn sau/.test(ghost), `nhãn kéo ghi kéo cả công đoạn sau (${ghost})`);
    await p.mouse.up();
    let tx = await toast();
    say(new RegExp(`Đã ghim ${codeG} CĐ 10: 13:00`).test(tx) && /Cả chuỗi: CĐ 20 15:00–16:00/.test(tx) && /DONG chưa gán ca/.test(tx), `thông báo: giờ CĐ 20 của chuỗi, dừng ở Đóng gói (${tx})`);
    await p.waitForTimeout(1200);
    say(await bar(20).locator('.shb-pin-ico').count() === 1 && /15:00/.test(await bar(20).getAttribute('title')), 'May của ghế ghim 15:00');
    await shot('chuoi');

    // Hộp ghim của Cắt: ô Cả các công đoạn sau, Bỏ ghim cả chuỗi
    const b10 = await bar(10).boundingBox();
    await p.mouse.click(b10.x + 10, b10.y + b10.height / 2); await p.waitForTimeout(600);
    say(await id('pin-chain').isChecked() && (await id('pin-clear').innerText()) === 'Bỏ ghim cả chuỗi', 'hộp ghim: ô cả công đoạn sau, nút Bỏ ghim cả chuỗi');
    await shot('hop-ghim');
    await id('pin-clear').click();
    tx = await toast();
    say(new RegExp(`Đã bỏ ghim ${codeG} CĐ 10 và 1 công đoạn sau`).test(tx), `bỏ ghim cả chuỗi (${tx})`);
    await p.waitForTimeout(1200);
    say(await bar(20).locator('.shb-pin-ico').count() === 0 && await bar(10).locator('.shb-pin-ico').count() === 0, 'hết ghim cả hai công đoạn');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
