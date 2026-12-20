// Đo tại trạm theo số sản phẩm, sau thay dao (300): dải đo kiểm (đến hạn theo số máy đếm, trạng thái sau thay dao), nút Thay dao mở luôn hộp đo Sau thay dao,
// Kết thúc khi chưa đo sau thay dao bị chặn; quy trình công nghệ (ô Đo mỗi … sản phẩm, Đo sau thay dao); thẻ Đo tại trạm ở Điều hành xưởng (cột Số đếm, Sau thay dao, xem Thay dao).
// Chạy trong lúc `python tests/live/t356.py run ui` còn đợi Enter (đơn vị T356). Tham số: "<company_id>|<mã trạm>|<số phiếu đo sau thay dao>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, tok, toolNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    // ---------------- Trạm
    const t = await (await browser.newContext({ viewport: { width: 1280, height: 800 } })).newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const tshot = (n) => dir && t.screenshot({ path: `${dir}/366-tram-${n}.png` });
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2500);
    let due = flat(await tid('xg-due-qty').innerText());
    say(/Đến hạn đo theo số sản phẩm \(đếm 60 \/ 50\)/.test(due) && await t.locator('[data-testid="xg-due-qty"].xg-warn').count() === 1, 'dải đo kiểm: máy đếm 60, đến hạn đo ở 50 (' + due + ')');
    await tshot('den-han');
    await tid('xg-sample').click(); await t.waitForTimeout(600);
    say(/Theo số sản phẩm/.test(await tid('xg-sample-kind').locator('.xg-primary').innerText()), 'hộp đo chọn sẵn Theo số sản phẩm');
    await tid('xg-val-1-0').fill('20,00'); await tid('xg-ok-2').click();
    await tid('xg-sample-ok').click(); await t.waitForTimeout(2000);
    due = flat(await tid('xg-due-qty').innerText());
    say(/Đo khi đếm đến 110 \(đang 60\)/.test(due), 'đã đo: hạn tiếp khi đếm đến 110 (' + due + ')');

    await tid('xg-toolchange').click(); await t.waitForTimeout(500);
    say(await tid('xg-tc-ok').isDisabled(), 'hộp thay dao: chưa chọn lý do thì chưa ghi được');
    await tid('xg-tc-tool').fill('Dao tiện T2'); await tid('xg-tc-break').click();
    await tshot('thay-dao');
    await tid('xg-tc-ok').click(); await t.waitForTimeout(1500);
    say(await tid('xg-sample-kind').count() === 1 && /Sau thay dao/.test(await tid('xg-sample-kind').locator('.xg-primary').innerText()), 'ghi thay dao: mở luôn hộp đo, chọn sẵn Sau thay dao');
    await t.locator('.xg-box .xg-btn', { hasText: 'Đóng' }).first().click(); await t.waitForTimeout(1500);
    say(/Thay dao .*\(Dao tiện T2\): chưa đo đạt/.test(flat(await tid('xg-tool-state').innerText())), 'dải đo kiểm: thay dao chưa đo đạt');
    await tid('xg-finish').click(); await t.waitForTimeout(800);
    say(/thay dao/i.test(flat(await tid('xg-msg').innerText())) && /Sau thay dao/.test(await tid('xg-sample-kind').locator('.xg-primary').innerText()), 'bấm Kết thúc khi chưa đo sau thay dao: báo và mở hộp đo');
    await tid('xg-val-1-0').fill('20,01'); await tid('xg-ok-2').click();
    await tid('xg-sample-ok').click(); await t.waitForTimeout(2000);
    say(/đã đo đạt/.test(flat(await tid('xg-tool-state').innerText())), 'đo sau thay dao đạt');
    await tshot('da-do');

    // ---------------- Văn phòng
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/366-${n}.png`, fullPage: true });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await p.getByRole('button', { name: 'Quy trình công nghệ' }).first().click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'TRUC' }).first().dblclick(); await p.waitForTimeout(1500);
    const cell = flat(await id('rt-smp-10').innerText());
    say(/KCD · 50 cái · thay dao/.test(cell), 'quy trình: cột Đo tại trạm "' + cell + '"');
    await id('rt-smp-10').click(); await p.waitForTimeout(600);
    say(await id('rt-smp-qty').inputValue() === '50' && await id('rt-smp-tool').isChecked(), 'hộp đo tại trạm: mỗi 50 sản phẩm, đo sau thay dao');
    await shot('quy-trinh');
    await p.keyboard.press('Escape'); await p.waitForTimeout(300); await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    await p.goto(E + '/#/costing/shopfloor'); await p.waitForTimeout(2000);
    await id('sf-grp-mon').click(); await id('sf-tab-samples').click(); await p.waitForTimeout(1500);
    const rows = p.locator('[data-testid="ss-list"] .dg-row, [data-testid="ss-list"] tbody tr');
    const all = flat(await id('ss-list').innerText());
    say(await rows.count() === 5 && /Số đếm/.test(all) && /Sau thay dao/.test(all) && /Dao tiện T2 \(Gãy, mẻ/.test(all), 'thẻ Đo tại trạm: 5 phiếu, cột Số đếm, Sau thay dao (' + await rows.count() + ')');
    await p.locator('[data-testid="ss-list"] .dg-row, [data-testid="ss-list"] tbody tr', { hasText: toolNo }).first().dblclick(); await p.waitForTimeout(1200);
    const dt = flat(await id('ss-detail').innerText());
    say(/Sau thay dao/.test(dt) && /số đếm 100/.test(dt) && /sau thay dao Dao tiện T1/.test(dt), 'chi tiết phiếu đo: số đếm, dao đã thay (' + dt.slice(0, 200) + ')');
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);
    await shot('phieu-do');
    await id('ss-view-tools').click(); await p.waitForTimeout(1500);
    const tr = p.locator('[data-testid="ss-tools"] .dg-row, [data-testid="ss-tools"] tbody tr');
    const tt = flat(await id('ss-tools').innerText());
    say(await tr.count() === 3 && tt.includes(toolNo) && /Chưa đo/.test(tt) && /Gãy, mẻ/.test(tt) && /Định kỳ/.test(tt), 'xem Thay dao: 3 lần thay, phiếu đo kiểm lần thay, lần chưa đo (' + await tr.count() + ')');
    await shot('thay-dao');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
