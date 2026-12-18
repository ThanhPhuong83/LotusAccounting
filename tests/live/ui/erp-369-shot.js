// Tự gom việc cùng nhóm chuẩn bị (302): thẻ Chuẩn bị theo thứ tự có danh sách trung tâm gom (bật / tắt, báo chưa lưu, lưu xếp lại giờ, ca),
// bảng giờ, ca ghi "gom nhóm" ở trung tâm bật và thứ tự đã gom (bàn trắng chạy liền ghế trắng, 0 giờ chuẩn bị).
// Chạy trong lúc `python tests/live/t358.py run ui` còn đợi Enter (đơn vị T358). Tham số: "<cid>|<ngày mai>|<lệnh ghế trắng>|<lệnh ghế đen>|<lệnh bàn trắng>" <thư mục ảnh>.
// Lúc vào: tổ sơn (SON) bật gom, máy in (IN) không; ma trận TRANG → DEN 0,5, DEN → TRANG 1,5.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day1, ca, cb, cc] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const vn = (iso) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/369-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const toast = async () => { await p.waitForTimeout(1800); return (await p.locator('.toast').allInnerTexts()).join(' | '); };

    // ---- Thẻ Chuẩn bị theo thứ tự: trung tâm gom
    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await id('op-tab-setup').click(); await p.waitForTimeout(1500);
    say(await id('su-seq-SON').isChecked() && !(await id('su-seq-IN').isChecked()) && await id('su-seq-CU').count() === 0, 'trung tâm gom: tổ sơn bật, máy in tắt, máy cũ ngừng dùng không hiện');
    say(await id('su-seq-save').isDisabled() && await id('su-seq-dirty').count() === 0, 'chưa đổi: nút Lưu tắt');
    await shot('gom');
    await id('su-seq-SON').uncheck(); await p.waitForTimeout(300);
    say(await id('su-seq-dirty').count() === 1 && !(await id('su-seq-save').isDisabled()), 'bỏ chọn tổ sơn: báo chưa lưu, nút Lưu bật');
    await id('su-seq-save').click();
    const t1 = await toast();
    say(/Đã lưu gom theo nhóm\. Giờ, ca đã xếp lại \(7 công đoạn\)/.test(t1) && await id('su-seq-dirty').count() === 0 && !(await id('su-seq-SON').isChecked()), 'lưu tắt gom: xếp lại 7 công đoạn (' + t1 + ')');
    await id('su-seq-SON').check(); await p.waitForTimeout(300);
    await id('su-seq-save').click();
    const t2 = await toast();
    say(/Đã lưu gom theo nhóm/.test(t2) && await id('su-seq-SON').isChecked(), 'bật lại gom tổ sơn (' + t2 + ')');

    // ---- Bảng giờ, ca
    await id('op-tab-board').click(); await p.waitForTimeout(1500);
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1200);
    const sd = p.locator('[data-testid="shift-board"] .toolbar input:not(.date-native)').first();
    await sd.fill(vn(day1)); await sd.press('Enter'); await p.waitForTimeout(1800);
    say(await id('shb-seq-SON').count() === 1 && await id('shb-seq-IN').count() === 0, 'bảng giờ, ca: tổ sơn ghi "gom nhóm", máy in không');
    const tc = await id(`shb-bar-${cc}-10`).first().getAttribute('title');
    say(/10:00–11:00/.test(tc) && /Chuẩn bị 0 giờ \(cùng nhóm TRANG với việc trước; quy trình 1 giờ\)/.test(tc), 'bàn trắng chạy liền ghế trắng 10:00–11:00, 0 giờ chuẩn bị — ' + tc.split('\n').slice(1, 4).join(' / '));
    const tb = await id(`shb-bar-${cb}-10`).first().getAttribute('title');
    say(/Chuẩn bị 0,5 giờ \(đổi TRANG → DEN/.test(tb), 'ghế đen sau hai lệnh trắng: đổi TRANG → DEN 0,5 giờ');
    await shot('bang-gio');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
