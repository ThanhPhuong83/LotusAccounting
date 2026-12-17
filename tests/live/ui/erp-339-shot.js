// Nhận gia công cho khách (271): đơn, phiếu hàng của khách, hoá đơn tiền công, tính giá thành ghi giá vốn, quyết toán, hàng đang giữ, bật / tắt.
// Chạy trong lúc `python tests/live/t329.py run ui` còn đợi Enter (đơn vị T329, đã giao 400 / 500 áo). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const ctx = await browser.newContext({ viewport: { width: 1600, height: 950 } });
    const p = await ctx.newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/339-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const text = async (t) => flat(await id(t).innerText());
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    const tab = async (t) => { await id('tl-tabs').getByRole('button', { name: t }).click(); await p.waitForTimeout(300); };
    const combo = async (scope, n, code) => { const i = scope.locator('.combo input').nth(n); await i.click(); await i.fill(code); await p.waitForTimeout(350); await i.press('Enter'); await p.waitForTimeout(350); };
    const money = async (i, v) => { await i.click(); await i.fill(String(v)); await i.press('Tab'); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // Đơn, vật tư, phiếu
    await go('costing/toll-orders'); say(/NGC\d{4}-001/.test(await body()) && /AO × 500/.test(await body()), 'danh sách đơn'); await p.getByText(/^NGC\d{4}-001$/).first().click(); await p.waitForTimeout(800);
    say(/khách giao/.test(await text('tl-lines')) && /40\.000|40,000/.test(await text('tl-lines')), 'thẻ sản phẩm có định mức khách giao, đơn giá công'); await shot('san-pham');
    await tab('Vật tư của khách'); say(/1[.,]050/.test(await text('tl-materials')) && /1[.,]030/.test(await text('tl-materials')), 'thẻ vật tư: nhận 1.050, cần 1.030'); await shot('vat-tu');
    await tab(/^Phiếu/); say(/Khách giao vật tư.*Đưa vào sản xuất.*Nhập lại từ xưởng.*Giao thành phẩm/.test(await text('tl-docs')), 'thẻ phiếu đủ bốn loại'); await shot('phieu');
    await id('tl-receive').click(); await p.waitForTimeout(500); say(/cần 1[.,]030, đã nhận 1[.,]050/.test(await text('tld-lines')), 'hộp nhận vật tư nêu số cần, số đã nhận'); await shot('nhan-vat-tu'); await dlg().getByRole('button', { name: 'Huỷ' }).click();
    await id('tl-other').selectOption('loss'); await p.waitForTimeout(500); await money(id('tld-lines').locator('input').last(), 2); await id('tld-save').click(); await p.waitForTimeout(700); say(/lý do/.test(await text('tld-err')), 'hỏng mất phải có lý do');
    await dlg().getByRole('button', { name: 'Huỷ' }).click();

    // Hoá đơn tiền công
    await id('tl-invoice').click(); await p.waitForTimeout(500); say(/16[.,]000[.,]000/.test(await dlg().innerText()), 'hoá đơn 400 × 40.000'); await shot('hoa-don'); await id('tlq-save').click(); await p.waitForTimeout(1800);
    say(/HD\d+.*Chưa ghi sổ/.test(await text('tl-invoices')), 'hoá đơn chưa ghi sổ');

    // Tính giá thành
    const d = new Date(); await go('costing/run'); const sel = p.locator('.toolbar select'); if (await sel.first().isVisible()) { await p.evaluate(() => undefined); }
    await p.evaluate(() => undefined); const mo = p.locator('.toolbar').first(); say(/Đối tượng/.test(await mo.innerText()), 'mở màn tính giá thành');
    const picks = await mo.locator('select').count(); for (let i = 0; i < picks; i++) { const o = await mo.locator('select').nth(i).locator('option').allInnerTexts(); if (o.length === 12) await mo.locator('select').nth(i).selectOption({ index: d.getMonth() }); }
    const yr = mo.locator('input[type=number]'); if (await yr.count()) { await yr.first().fill(String(d.getFullYear())); await yr.first().press('Tab'); } await p.waitForTimeout(1500);
    await mo.locator('select', { hasText: 'Theo vụ việc' }).selectOption('job'); await p.waitForTimeout(1800);
    say(/Đơn nhận gia công NGC\d{4}-001: trong tháng đã giao 400, làm xong chưa giao 100/.test(await text('costing-toll')), 'nhóm của đơn gia công: không có bảng thành phẩm'); await shot('gia-thanh');
    await id('costing-toll-wip').click(); await p.waitForTimeout(1500); say(await id('costing-toll-wip').count() === 0 && /8[.,]000[.,]000/.test(await body()) && /2[.,]000[.,]000/.test(await body()), 'dùng số gợi ý: dở dang 2.000.000, giá vốn 8.000.000'); await shot('gia-thanh-do-dang');

    // Giao nốt, trả vật tư, quyết toán
    await go('costing/toll-orders'); await p.getByText(/^NGC\d{4}-001$/).first().click(); await p.waitForTimeout(800);
    await id('tl-settle').click(); await p.waitForTimeout(400); say(/chưa xong.*chưa giao.*chưa trả khách/.test(await text('tls-todo')) && await id('tls-save').isDisabled(), 'quyết toán sớm: nêu việc còn thiếu'); await dlg().getByRole('button', { name: 'Huỷ' }).click();
    await id('tl-deliver').click(); await p.waitForTimeout(500); await id('tld-save').click(); await p.waitForTimeout(1500); await id('tl-other').selectOption('return'); await p.waitForTimeout(500); await id('tld-save').click(); await p.waitForTimeout(1500);
    say(/Trả vật tư cho khách/.test(await text('tl-docs')), 'giao nốt 100 áo, trả 10 m vải');
    await tab('Lệnh sản xuất'); await id('tl-orders').locator('.link-btn').click(); await p.waitForTimeout(2500); say(/production-orders/.test(p.url()) && /Đơn gia công/.test(await body()), 'mở lệnh sản xuất, có cột đơn gia công'); await shot('lenh-san-xuat');
    await p.getByRole('button', { name: 'Kết thúc lệnh' }).click(); await p.waitForTimeout(600); if (await dlg().count()) await dlg().locator('.btn-primary, .btn-danger').last().click(); await p.waitForTimeout(1200);
    await go('costing/toll-orders'); await p.getByText(/^NGC\d{4}-001$/).first().click(); await p.waitForTimeout(800); await id('tl-settle').click(); await p.waitForTimeout(500); say(await id('tls-todo').count() === 0 && /VAI 10 m/.test(await text('tls-over')), 'vượt mức 10 m vải');
    await id('tls-save').click(); await p.waitForTimeout(300); say(/chọn cách xử lý/.test(await text('tls-err')), 'phần vượt phải chọn cách xử lý');
    await id('tls-over').locator('select').selectOption('pay'); await money(id('tls-over').locator('input').first(), 300000); await id('tls-over').locator('input').last().fill('Cắt lỗi, khách đồng ý trừ tiền'); await combo(dlg(), 0, '632'); await combo(dlg(), 1, '3388'); await shot('quyet-toan');
    await id('tls-save').click(); await p.waitForTimeout(2000); say(/bồi thường 300[.,]000 đ/.test(await text('tl-settled')), 'đã quyết toán, có phiếu bồi thường'); await shot('da-quyet-toan');

    // Đơn mới từ màn hình
    await id('tl-new').click(); await p.waitForTimeout(800); await combo(dlg(), 0, 'KH'); await combo(dlg(), 2, 'CONG'); await combo(id('tl-line-0'), 0, 'AO'); await p.waitForTimeout(800);
    const l0 = id('tl-line-0').locator('table').first().locator('td'); await money(l0.nth(1).locator('input'), 20); await money(l0.nth(2).locator('input'), 45000); await shot('them-don');
    say(/41,2|41\.2/.test(await text('tl-line-0')), 'chọn sản phẩm tự điền định mức, cần 41,2 m vải'); await id('tl-save').click(); await p.waitForTimeout(2000); say(await p.locator('.dlg').count() === 0 && /NGC\d{4}-002/.test(await body()), 'lưu đơn mới');
    await id('tl-produce').click(); await p.waitForTimeout(500); await id('tlq-save').click(); await p.waitForTimeout(1500); say(/LSX/.test(await text('tl-orders')), 'lập lệnh sản xuất từ đơn');

    await id('tl-view').getByRole('button', { name: 'Hàng của khách đang giữ' }).click(); await p.waitForTimeout(800); say(/Không giữ hàng của khách/.test(await body()), 'đã trả hết: không còn giữ hàng của khách'); await shot('dang-giu');
    await go('sys/modules'); say(await id('mod-toll').isChecked(), 'màn phân hệ: nhận gia công đang bật'); await id('mod-toll').scrollIntoViewIfNeeded(); await shot('phan-he');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/toll-orders'); await shot('hep'); say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
