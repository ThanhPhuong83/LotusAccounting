// Quản lý định mức: màn định mức (các bộ, các bản, so sánh trước khi lưu, đưa vào lệnh đang mở, duyệt, cây cấu trúc, nơi dùng), chọn bộ trên lệnh sản xuất.
// Chạy trong lúc `python tests/live/t320.py run ui` còn đợi Enter (đơn vị T320, BAN có bản chờ duyệt do t320u lập). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/330-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/boms'); await p.reload(); await p.waitForTimeout(2500);
    await p.locator('.dg-table tbody tr', { hasText: 'Bàn tròn' }).click(); await p.waitForTimeout(1200);
    let t = flat(await id('bom-versions').innerText());
    say(/Chờ duyệt/.test(t) && /Đang dùng/.test(t) && /Đã thay/.test(t) && /Thêm vít/.test(t) && /Kỹ thuật Năm/.test(t), 'các bản: ' + t.slice(0, 180)); await shot('man');

    // Duyệt: thấy thay đổi so với bản đang dùng, duyệt xong hỏi đưa vào lệnh đang mở
    await p.getByRole('button', { name: 'Xem, duyệt' }).click(); await p.waitForTimeout(1200);
    t = flat(await dlg().innerText()); say(/So với bản đang dùng/.test(t) && /VIT/.test(t) && /Tiền vật tư cho 1 sản phẩm/.test(t) && /%/.test(t), 'hộp duyệt có so sánh'); await shot('duyet');
    await id('bom-approve').click(); await p.waitForTimeout(1500);
    t = flat(await dlg().innerText()); say(/Lệnh sản xuất đang mở/.test(t) && /LSX/.test(t) && /đã báo hoàn thành/.test(t), 'duyệt xong hỏi đưa vào lệnh đang mở'); await shot('lenh');
    await dlg().locator('input[type=checkbox]:not([disabled])').first().check(); await id('bom-apply-ok').click(); await p.waitForTimeout(1200);

    // Tắt duyệt, sửa, so sánh trước khi lưu
    await id('bom-approval').click(); await p.waitForTimeout(800);
    await p.locator('.plain-table').first().locator('tbody tr').nth(1).locator('input').nth(1).fill('7'); await p.keyboard.press('Tab');
    await id('bom-save').click(); await p.waitForTimeout(1200);
    t = flat(await dlg().innerText()); say(/VIT/.test(t) && !/MAT —/.test(t) && /\+1/.test(t), 'trước khi lưu chỉ nêu dòng đổi'); await shot('luu');
    await id('bom-save-ok').click(); await p.waitForTimeout(300); say(/Nhập lý do/.test(flat(await dlg().innerText())), 'bắt buộc lý do');
    await id('bom-mode-fix').check(); await id('bom-reason').fill('Đếm lại số vít'); await id('bom-save-ok').click(); await p.waitForTimeout(1800);
    if (await p.locator('.dlg').count()) { await dlg().getByRole('button', { name: 'Để sau' }).click(); await p.waitForTimeout(400); }
    t = flat(await id('bom-versions').innerText()); say(/Đếm lại số vít/.test(t), 'bản mới có lý do');

    await id('bom-tree').click(); await p.waitForTimeout(1000); t = flat(await id('bom-tree-table').innerText()); say(/MAT — Mặt bàn/.test(t) && /GO — Gỗ/.test(t) && /Tiền vật tư cho 1 Cái/.test(t), 'cây cấu trúc'); await shot('cay'); await p.keyboard.press('Escape');
    await p.waitForTimeout(300); await id('bom-where').click(); await p.waitForTimeout(500); await dlg().locator('input').first().click(); await p.keyboard.type('GO'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(1200);
    t = flat(await dlg().innerText()); say(/Mặt bàn/.test(t) && /Bàn tròn/.test(t), 'vật tư dùng ở đâu'); await shot('noi-dung'); await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await id('bom-new').click(); await p.waitForTimeout(400); await id('bom-new-name').fill('Gỗ cao su'); await shot('them-bo'); await id('bom-new-ok').click(); await p.waitForTimeout(1500);
    say(/Gỗ cao su/.test(await id('bom-set').evaluate((s) => s.selectedOptions[0].textContent)), 'thêm bộ xong chuyển sang bộ mới'); await id('bom-default').click(); await p.waitForTimeout(400); await id('bom-default-ok').click(); await p.waitForTimeout(1500);
    say(/Gỗ cao su.*mặc định/.test(await id('bom-set').evaluate((s) => s.selectedOptions[0].textContent)), 'đặt mặc định');

    await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(2000); await p.getByRole('button', { name: /Thêm lệnh/ }).first().click(); await p.waitForTimeout(1000);
    const cell = dlg().locator('.mini-table tbody tr').first().locator('input').first(); await cell.click(); await p.keyboard.type('BAN'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(600);
    t = await id('po-bom-0').innerText(); say(/Mặc định/.test(t) && /Gỗ cao su \(mặc định\)/.test(t) && /làm thử/.test(t), 'lệnh sản xuất chọn bộ: ' + flat(t)); await shot('lenh-chon-bo');
  } catch (e) { say(false, e.message); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
