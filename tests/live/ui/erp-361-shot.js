// Tổ trưởng duyệt sản lượng tại trạm (296): cột Người xác nhận ở Sản lượng công nhân, cột / ô Tổ trưởng ở thẻ Công nhân, nút Tổ trưởng duyệt ở trạm,
// sai PIN, sổ duyệt (chưa xác nhận / tất cả, dòng của chính mình), sửa số có lý do, xác nhận tất cả.
// Chạy trong lúc `python tests/live/t351.py run ui` còn đợi Enter (đơn vị T351). Tham số: "<company_id>|<mã trạm>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, tok] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    // ---------------- Trạm
    const t = await (await browser.newContext({ viewport: { width: 1280, height: 860 } })).newPage(); watch(t);
    const tid = (x) => t.locator(`[data-testid="${x}"]`);
    const tshot = (n) => dir && t.screenshot({ path: `${dir}/361-tram-${n}.png` });
    const pin = async (v) => { for (const c of v) await t.locator('.xg-box').getByRole('button', { name: c, exact: true }).click(); };
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2500);
    say(await tid('xg-leader').count() === 1, 'trạm: có nút Tổ trưởng duyệt');
    await tid('xg-leader').click(); await t.waitForTimeout(400);
    await tid('xg-ld-code').fill('TT1'); await pin('0000'); await tid('xg-ld-open').click(); await t.waitForTimeout(1200);
    say(/không đúng/.test(await tid('xg-ld-err').innerText()), 'sai PIN: báo lỗi, chưa mở sổ'); await tshot('sai-pin');
    await pin('1111'); await tid('xg-ld-open').click(); await t.waitForTimeout(1500);
    say(/Trưởng Một/.test(await tid('xg-ld-who').innerText()) && /tổ Tổ A/.test(flat(await t.locator('.xg-box').innerText())), 'mở sổ duyệt: tên tổ trưởng, tổ');
    let lines = flat(await tid('xg-ld-lines').innerText());
    say(/Công nhân A1/.test(lines) && !/Trưởng Một/.test(lines) && !/B1/.test(lines), 'mặc định chưa xác nhận: chỉ A1 (không có người tổ khác)'); await tshot('so-duyet');
    await tid('xg-ld-all').click(); await t.waitForTimeout(300);
    lines = flat(await tid('xg-ld-lines').innerText());
    const self = t.locator('.xg-line-self');
    say(/Trưởng Một \(bạn\)/.test(lines) && /Trưởng Hai \(tổ trưởng, trạm TCAT\)/.test(lines) && await self.count() === 1 && await self.locator('input').isDisabled(), 'tất cả: dòng của mình chỉ xem, ghi tổ trưởng khác đã xác nhận');
    await tshot('tat-ca');
    await t.locator('.xg-line', { hasText: 'Công nhân A1' }).locator('input').check();
    await tid('xg-ld-edit').click(); await t.waitForTimeout(300);
    await tid('xg-ld-qty').fill('22'); say(await tid('xg-ld-save').isDisabled(), 'chưa ghi lý do: chưa ghi được số sửa');
    await tid('xg-ld-reason').fill('Đếm lại thùng hàng'); await tshot('sua-so'); await tid('xg-ld-save').click(); await t.waitForTimeout(1500);
    say(/Đã sửa/.test(await tid('xg-ld-note').innerText()) && /22 Cái.*Chưa xác nhận · đã sửa/.test(flat(await t.locator('.xg-line', { hasText: 'Công nhân A1' }).innerText())), 'sửa số: 22, về chưa xác nhận, đã sửa');
    await tid('xg-ld-draft').click(); await tid('xg-ld-confirm-all').click(); await t.waitForTimeout(1500);
    say(/Đã xác nhận 1 dòng/.test(await tid('xg-ld-note').innerText()) && /Đã xác nhận hết/.test(await tid('xg-ld-lines').innerText()), 'xác nhận tất cả: hết dòng chưa xác nhận'); await tshot('xac-nhan');

    // ---------------- Văn phòng
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/361-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await go('costing/worker-output');
    const yd = new Date(Date.now() + 7 * 3600e3 - 86400e3);
    const pickMonth = async (loc, v) => { const [y, m] = v.split('-'); await loc.locator('select').nth(1).selectOption(String(+y)); await loc.locator('select').nth(0).selectOption(String(+m)); };
    await pickMonth(id('wo-month'), `${yd.getUTCFullYear()}-${String(yd.getUTCMonth() + 1).padStart(2, '0')}`); await p.waitForTimeout(2000);
    let b = await body();
    say(/Người xác nhận/.test(b) && /Trưởng Một \(tổ trưởng, trạm TCAT\)/.test(b) && /Trưởng Hai \(tổ trưởng, trạm TCAT\)/.test(b), 'sản lượng: cột Người xác nhận ghi tổ trưởng, trạm'); await shot('san-luong');
    await p.locator('.dg-row, tbody tr', { hasText: 'Công nhân A1' }).first().click();
    await p.getByRole('button', { name: 'Lịch sử' }).click(); await p.waitForTimeout(1200);
    const hist = flat(await id('wo-history').innerText());
    say(/Đếm lại thùng hàng/.test(hist) && /Trưởng Một \(tổ trưởng, trạm TCAT\)/.test(hist), 'lịch sử: sửa, xác nhận của tổ trưởng tại trạm'); await shot('lich-su');
    await p.locator('.dlg').last().getByRole('button', { name: 'Đóng', exact: true }).last().click();
    await go('costing/shopfloor'); await id('sf-grp-cat').click(); await id('sf-tab-workers').click(); await p.waitForTimeout(1500);
    say(/Tổ trưởng/.test(await body()), 'thẻ công nhân: cột Tổ trưởng');
    await p.locator('.dg-row, tbody tr', { hasText: 'Trưởng Một' }).first().dblclick(); await p.waitForTimeout(800);
    say(await id('sf-wk-leader').isChecked(), 'hộp công nhân: ô Tổ trưởng đã đánh dấu'); await shot('cong-nhan');
    say(errs.filter((e) => !/400|401|409/.test(e)).length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
