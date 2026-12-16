// TODO đợt 10: gia công ngoài chọn lô NVL bằng tay (nhận lại, nhận thành phẩm, sửa lần nhận, quyết toán); màn không dùng tiền mặt có chi phí mua chịu.
// Chạy sau `python tests/live/t296.py run` (đơn vị T296), trước clean — có lập phiếu nhận lại thật, chụp lại thì clean + run. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/303-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/inventory/subcontract'); await p.reload(); await p.waitForTimeout(2000);
    await p.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(1500);
    const pick = async (rows) => { // rows: { số lô: SL }
      for (const [lot, q] of Object.entries(rows)) {
        const i = p.locator('[data-testid=lot-pick] tbody tr', { hasText: lot }).locator('input');
        await i.fill(String(q)); await i.blur();
      }
      await p.waitForTimeout(200);
    };
    const btn = (t) => p.locator(`[data-testid="${t}"]`);

    // Nhận lại NVL: 9 còn ở bên gia công (L1 3, L2 4, L3 2) → chọn L2 1
    await p.getByRole('button', { name: /Nhận lại NVL/ }).click(); await p.waitForTimeout(800);
    say(flat(await btn('sc-tr-lot-0').innerText()) === 'Lô: tự chọn', 'nhận lại: mặc định tự chọn lô');
    const q = p.locator('[data-testid=sc-tr-lines] tbody tr').first().locator('td').nth(2).locator('input');
    await q.fill('1'); await q.blur();
    await btn('sc-tr-lot-0').click(); await p.waitForTimeout(800);
    const all = flat(await btn('lot-pick').innerText());
    say(['L1', 'L2', 'L3'].every((x) => all.includes(x)), `hộp chọn lô đủ 3 lô (${all})`);
    const fit = await btn('lot-pick').evaluate((t) => t.parentElement.scrollWidth <= t.parentElement.clientWidth);
    say(fit, 'bảng lô vừa hộp thoại, không cuộn ngang');
    await pick({ L2: 5 });
    say(await btn('lot-pick-ok').isDisabled(), 'lấy quá số còn: không chọn được');
    await pick({ L2: 1 }); await shot('chon-lo'); await btn('lot-pick-ok').click(); await p.waitForTimeout(300);
    say(flat(await btn('sc-tr-lot-0').innerText()) === '1 lô: 1/1', 'nút hiện 1 lô: 1/1');
    await q.fill('2'); await q.blur(); await btn('sc-tr-save').click(); await p.waitForTimeout(500);
    say((await btn('sc-tr-err').innerText()).includes('khác số lượng dòng'), 'đổi số lượng, chưa chọn lại lô: báo lỗi');
    await shot('lech-lo');
    await q.fill('1'); await q.blur(); await btn('sc-tr-save').click(); await p.waitForTimeout(1500);

    // Sửa lần nhận: hiện đúng hai lô đã xuất
    await p.locator('[data-testid="sc-dtabs"] button', { hasText: 'Lần nhận thành phẩm' }).click(); await p.waitForTimeout(400);
    await p.locator('[data-testid="sc-receipts"] tbody tr').first().locator('.link').first().click(); await p.waitForTimeout(1200);
    say(flat(await btn('sc-rc-lot-0-0').innerText()) === '2 lô: 10/10', `sửa lần nhận: 2 lô 10/10 (${flat(await btn('sc-rc-lot-0-0').innerText())})`);
    await btn('sc-rc-lot-0-0').click(); await p.waitForTimeout(800); await shot('sua-lan-nhan');
    const val = await p.locator('[data-testid=lot-pick] tbody tr', { hasText: 'L3' }).locator('input').inputValue();
    say(val.startsWith('7'), `lô L3 đang lấy 7 (${val})`);
    await pick({ L3: 6, L2: 4 }); await btn('lot-pick-ok').click(); await btn('sc-rc-save').click(); await p.waitForTimeout(2000);
    say(await btn('sc-rc-save').count() === 0, 'lưu lần nhận đổi lô');

    // Quyết toán: nút lô từng cách xử lý
    await p.locator('.dlg').last().getByRole('button', { name: /Quyết toán/ }).last().click(); await p.waitForTimeout(800);
    const st = p.locator('[data-testid^="sc-st-lot-"]');
    say(await st.count() === 1, 'quyết toán: có nút lô ở ô Nhận lại kho');
    await st.first().click(); await p.waitForTimeout(800); await shot('quyet-toan');
    await pick({ L1: 3, L2: 2, L3: 3 });
    say(!(await btn('lot-pick-ok').isDisabled()), `quyết toán: chọn đủ 8 (${flat(await btn('lot-pick-sum').innerText())})`);

    await p.goto(E + '/#/tax/noncash'); await p.reload(); await p.waitForTimeout(1500);
    const dates = p.locator('input[type=date]');
    if (await dates.count() >= 2) { await dates.nth(0).fill('2026-03-01'); await dates.nth(1).fill('2026-03-31'); }
    else { const t = p.locator('.date-input input, input[placeholder*="/"]'); await t.nth(0).fill('01/03/2026'); await t.nth(0).blur(); await t.nth(1).fill('31/03/2026'); await t.nth(1).blur(); }
    await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500); await shot('khong-tien-mat');
    const body = await p.locator('.dg-table').first().innerText();
    say(['PK26030001', 'PK26030002', 'NH26030001'].every((x) => body.includes(x)), 'màn không dùng tiền mặt có PK, NH');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
