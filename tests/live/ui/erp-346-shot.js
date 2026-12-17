// Xử lý hàng không đạt theo chế độ kế toán (282): hạ cấp sang mã khác (lệnh lắp ráp), xuất huỷ có người bồi thường, bồi thường sản phẩm hỏng trên phiếu không phù hợp.
// Chạy trong lúc `python tests/live/t336.py run ui` còn đợi Enter (đơn vị T336). Tham số: "<company_id>|<số phiếu kiểm>|<số phiếu không phù hợp>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, inspNo, ncrNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/346-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Phiếu kiểm: các lần xử lý
    await p.goto(E + '/#/inventory/quality'); await p.reload(); await p.waitForTimeout(2500);
    await id('qc-status').getByRole('button', { name: 'Còn hàng không đạt' }).click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: inspNo }).first().dblclick(); await p.waitForTimeout(1800);
    const t = flat(await id('qc-dispositions').innerText());
    say(/Hạ cấp sang mã khác/.test(t) && /→ SON2/.test(t) && /lệnh lắp ráp LR\d+/.test(t), 'lần hạ cấp: mã hạ cấp SON2, số lệnh lắp ráp');
    say(/Xuất huỷ/.test(t) && /bồi thường PK \S+ 4\.000/.test(t), 'lần xuất huỷ: phiếu bồi thường 4.000');
    await shot('lan-xu-ly');

    // ---- Hộp xử lý: hạ cấp chọn mã, xuất huỷ khai người bồi thường
    await id('qc-dispose').click(); await p.waitForTimeout(800);
    await id('qc-kind').selectOption('downgrade'); await p.waitForTimeout(300);
    say(await p.locator('#qc-to-item').count() === 1 && await p.locator('#qc-account').count() === 0, 'hạ cấp: chọn mặt hàng hạ cấp, không chọn TK');
    await p.locator('#qc-to-item').click(); await p.waitForTimeout(400);
    const opts = flat(await p.locator('.combo-opt').allInnerTexts().then((a) => a.join(' | ')));
    say(/SON2/.test(opts) && !/SONL/.test(opts) && !/SON1/.test(opts) && !/DV/.test(opts), 'danh sách mã hạ cấp: chỉ hàng cùng đơn vị tính, khác mã (' + opts.slice(0, 120) + ')');
    await p.locator('.combo-opt', { hasText: 'SON2' }).first().click(); await p.waitForTimeout(300);
    await shot('ha-cap');
    await id('qc-kind').selectOption('scrap'); await p.waitForTimeout(300);
    await id('comp-add').click(); await p.waitForTimeout(300);
    await p.locator('#comp-acc-0').click(); await p.waitForTimeout(400);
    const acc = flat(await p.locator('.combo-opt').allInnerTexts().then((a) => a.join(' | ')));
    say(/1388/.test(acc) && /3341/.test(acc) && !/811/.test(acc), 'TK bồi thường: chỉ 1388 / 334 chi tiết');
    await p.keyboard.press('Escape'); await p.waitForTimeout(200);
    await shot('boi-thuong');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // ---- Phiếu không phù hợp: bồi thường sản phẩm hỏng
    await p.goto(E + '/#/inventory/ncr'); await p.waitForTimeout(2500);
    await p.locator('.dg-row, tbody tr', { hasText: ncrNo }).first().click(); await p.waitForTimeout(1500);
    const info = flat(await id('nc-comp-info').innerText());
    say(/PK \S+/.test(info) && /7\.000/.test(info) && /Có 154/.test(info), 'phiếu không phù hợp: bút toán bồi thường 7.000, Có 154');
    say(await id('nc-comp').isDisabled(), 'đã ghi bồi thường: nút Ghi bồi thường tắt');
    await shot('ncr');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
