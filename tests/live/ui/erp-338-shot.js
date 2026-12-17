// Nhiều nhà máy (270): hoạch định từng nhà máy, lập lệnh điều chuyển, xuất – nhận – hao hụt, danh mục nhà máy, nơi làm, quy trình riêng, ô nhà máy trên lệnh sản xuất, bật / tắt.
// Chạy trong lúc `python tests/live/t328.py run ui` còn đợi Enter (đơn vị T328). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/338-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // Nhà máy, nơi làm
    await go('costing/plants'); say(/NM1.*NM2/.test(await body()) && /K2, T2/.test(await body()), 'danh mục hai nhà máy, kho của từng nhà máy'); await shot('nha-may');
    await p.getByText('NM2', { exact: true }).first().dblclick(); await p.waitForTimeout(900); say(/đang ở NM1/.test(await dlg().innerText()), 'hộp nhà máy ghi kho nào đang ở nhà máy khác'); await shot('hop-nha-may'); await dlg().getByRole('button', { name: 'Huỷ' }).click();
    await id('pl-tabs').getByRole('button', { name: 'Nơi làm của mặt hàng' }).click(); await p.waitForTimeout(900); say(/Điều chuyển từ NM2/.test(await body()), 'khung bàn: NM1 điều chuyển từ NM2');
    await p.getByText('KHUNG', { exact: true }).first().dblclick(); await p.waitForTimeout(800); await shot('noi-lam'); await id('pli-save').click(); await p.waitForTimeout(800); say(await p.locator('.dlg').count() === 0, 'lưu nơi làm');

    // Hoạch định, lập lệnh điều chuyển
    await go('costing/mrp'); say(await id('plant-filter').count() === 1, 'hoạch định có ô nhà máy'); await p.getByRole('button', { name: 'Chạy MRP' }).click(); await p.waitForTimeout(3000);
    say(/NM2 → NM1/.test(await body()) && /Điều chuyển/.test(await body()), 'dòng điều chuyển NM2 sang NM1'); await shot('hoach-dinh');
    await p.getByRole('button', { name: 'Điều chuyển', exact: true }).click(); await p.waitForTimeout(300); await p.getByLabel('Chọn KHUNG').check(); await id('mrp-transfer').click(); await p.waitForTimeout(400); await dlg().getByRole('button', { name: 'Lập', exact: true }).click(); await p.waitForTimeout(2000);
    await p.getByRole('button', { name: 'Tất cả', exact: true }).first().click(); await p.waitForTimeout(400); say(/DC\d{4}-001/.test(await body()), 'đã lập lệnh điều chuyển');
    await p.locator('.link', { hasText: /^DC/ }).first().click(); await p.waitForTimeout(2500); say(/plant-transfers/.test(p.url()) && /Chưa xuất/.test(await body()), 'bấm số lệnh mở đúng lệnh điều chuyển');

    // Xuất 10 (tồn có 10), nhận 8, hao hụt 2
    const qty = async (v) => { const i = dlg().locator('tbody input').last(); await i.click(); await i.fill(String(v)); await i.press('Tab'); };
    await id('pt-ship').click(); await p.waitForTimeout(600); await qty(10); await id('ptm-save').click(); await p.waitForTimeout(2000); say(/Đang đi đường/.test(await body()) && await p.locator('.dlg').count() === 0, 'xuất 10: đang đi đường'); await shot('di-duong');
    await id('pt-receive').click(); await p.waitForTimeout(600); await qty(8); await id('ptm-save').click(); await p.waitForTimeout(2000);
    await id('pt-loss').click(); await p.waitForTimeout(900); await qty(2); await id('ptm-save').click(); await p.waitForTimeout(700); say(/lý do/.test(await id('ptm-err').innerText()), 'hao hụt phải có lý do'); await id('ptm-reason').fill('Móp khi bốc xếp'); await shot('hao-hut'); await id('ptm-save').click(); await p.waitForTimeout(2000);
    say(/Xuất đi.*Nhận.*Hao hụt/.test(flat(await id('pt-moves').innerText())), 'ba lần: xuất, nhận, hao hụt'); await shot('sau-nhan');

    // Lệnh sản xuất, quy trình, bảng lịch, kế hoạch
    await go('costing/production-orders'); await p.getByRole('button', { name: 'Thêm lệnh' }).click(); await p.waitForTimeout(1200); await id('po-plant').selectOption({ label: 'NM2 – Nhà máy 2' }); await p.waitForTimeout(500); { const v = await dlg().locator('input').evaluateAll((x) => x.map((i) => i.value || i.placeholder).join(' | ')); say(/Vật tư NM2/.test(v + await dlg().innerText()) && /Thành phẩm NM2/.test(v + await dlg().innerText()), 'lệnh sản xuất: chọn NM2 thì kho đổi theo'); } await shot('lenh-san-xuat'); await dlg().getByRole('button', { name: 'Huỷ' }).click();
    await go('costing/operations'); await id('op-tabs').getByRole('button', { name: 'Quy trình công nghệ' }).click(); await p.waitForTimeout(900); say(/Chung/.test(await body()) && /NM2/.test(await body()), 'quy trình chung và quy trình riêng NM2'); await shot('quy-trinh');
    await go('costing/production-plan'); await p.getByRole('button', { name: /Lập kế hoạch|Thêm kế hoạch|Kế hoạch mới/ }).first().click(); await p.waitForTimeout(1200); say(await id('plan-plant').count() === 1, 'lập kế hoạch có ô nhà máy'); await shot('ke-hoach');
    await go('sys/modules'); say(await id('mod-multi-plant').isChecked(), 'màn phân hệ: nhiều nhà máy đang bật'); await id('mod-multi-plant').scrollIntoViewIfNeeded(); await shot('phan-he');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('inventory/plant-transfers'); await shot('hep'); say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
