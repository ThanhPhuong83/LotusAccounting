// Phụ phẩm, phế liệu thu hồi và vật tư vượt mức: khai trên định mức, nhập thu hồi từ lệnh, tính giá thành có vật tư vượt mức, thẻ giá thành, lịch sử, tuỳ chọn.
// Chạy trong lúc `python tests/live/t323.py run ui` còn đợi Enter (đơn vị T323). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/333-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    p.on('pageerror', (e) => errs.push(e.message));
    // 400 của xem trước giá thành khi chưa nhập lý do là kết quả mong đợi.
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/costing/preview')) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // Định mức
    await go('costing/boms');
    await p.locator('.dg-table tbody tr', { hasText: 'Ghế sắt' }).click(); await p.waitForTimeout(1200);
    const by = id('bom-by').locator('tbody tr');
    let t = flat(await id('bom-by').innerText()); say(await by.count() === 2 && /Thép vụn/.test(t) && /Mạt sắt/.test(t) && /0,1/.test(t), 'định mức hiện hai phụ phẩm, thu hồi cho 1 SP'); await shot('dinh-muc');
    await by.first().locator('input').nth(1).fill('24'); await p.keyboard.press('Tab');
    await id('bom-save').click(); await p.waitForTimeout(1200);
    t = flat(await dlg().innerText()); say(/VUN: thu hồi cho 1 SP 0,1 × 300 → 0,12 × 300/.test(t), 'so sánh nêu đổi phụ phẩm'); await shot('so-sanh');
    await id('bom-reason').fill('Cân lại phế liệu'); await id('bom-save-ok').click(); await p.waitForTimeout(1800);
    if (await p.locator('.dlg').count()) { await dlg().getByRole('button', { name: 'Để sau' }).click(); await p.waitForTimeout(400); }
    await id('bom-view-1').click(); await p.waitForTimeout(800); say(/Phụ phẩm, phế liệu thu hồi/.test(await dlg().innerText()), 'xem bản cũ có phụ phẩm'); await p.keyboard.press('Escape');

    // Lệnh B: nhập thu hồi (ghi sổ hôm nay, ngoài tháng 10)
    await go('costing/production-orders');
    await p.locator('.dg-table tbody tr', { hasText: 'B - Đơn B' }).first().click(); await p.waitForTimeout(1200); await id('po-tab-by').click(); await p.waitForTimeout(500); await shot('lenh');
    await id('po-recover').click(); await p.waitForTimeout(2500);
    let v = await dlg().locator('input').evaluateAll((a) => a.map((x) => x.value));
    say(await id('trade-recovery').isChecked() && v.includes('10') && v.includes('2') && v.includes('300'), 'phiếu nhập điền sẵn 10 kg vụn giá 300, 2 kg mạt, đã đánh dấu thu hồi'); await shot('phieu');
    await dlg().getByRole('button', { name: 'Lưu và ghi sổ' }).click(); await p.waitForTimeout(2500); say(await p.locator('.dlg').count() === 0, 'ghi sổ phiếu thu hồi');
    await go('costing/production-orders');
    await p.locator('.dg-table tbody tr', { hasText: 'B - Đơn B' }).first().click(); await p.waitForTimeout(1200); await id('po-tab-by').click(); await p.waitForTimeout(500);
    t = flat(await p.locator('.split-bottom').innerText()); say(/3\.000/.test(t), 'lệnh hiện giá trị đã thu hồi 3.000'); await p.getByRole('button', { name: /^Phiếu kho/ }).click(); await p.waitForTimeout(400);
    say(/Thu hồi phụ phẩm, phế liệu/.test(await p.locator('.split-bottom').innerText()), 'thẻ Phiếu kho ghi loại thu hồi');

    // Tính giá thành tháng 10 theo vụ việc
    await go('costing/run');
    const bar = p.locator('.toolbar').first(); await bar.locator('select').first().selectOption('10'); await p.waitForTimeout(1200);
    await bar.locator('select:has(option[value="step"])').selectOption('job'); await p.waitForTimeout(800);
    await p.getByRole('button', { name: /Lấy SL hoàn thành/ }).click(); await p.waitForTimeout(1500);
    t = flat(await id('costing-excess').innerText()); say(/quá 5%/.test(t) && (await id('costing-excess').locator('tbody tr').count()) >= 2, 'bảng vượt mức nêu vật tư của hai lệnh'); await shot('gia-thanh-goi-y');
    say(/4\.900|4\.600/.test(await id('costing-recovered').innerText()), 'dòng thu hồi ở bảng chi phí');
    await id('excess-suggest').click(); await p.waitForTimeout(1200); say(/nhập lý do/.test(await p.locator('.costing-actions').innerText()), 'chưa có lý do thì chưa tính được');
    const reasons = id('costing-excess').locator('tbody tr input.inp[placeholder="Bắt buộc"]'); const n = await reasons.count();
    for (let i = 0; i < n; i++) await reasons.nth(i).fill('Cắt hỏng do chỉnh máy');
    await p.waitForTimeout(1500); await shot('gia-thanh-nhap');
    // Lệnh B còn dở dang: 230.000 thép + 20.000 nhân công − 20.000 vượt mức nằm lại 154.
    const cardB = p.locator('.costing-grid > div').nth(1).locator('> .card').nth(1);
    await cardB.locator('label', { hasText: 'Dở dang cuối kỳ' }).locator('input').fill('230000'); await p.keyboard.press('Tab'); await p.waitForTimeout(1500); await shot('gia-thanh-du');
    await p.getByRole('button', { name: 'Tính giá thành và nhập kho' }).click(); await p.waitForTimeout(3000);
    t = flat(await p.locator('.costing-grid').innerText()); say(/vật tư vượt mức PK/.test(t) && /đã ghi 632/.test(t) && /Cắt hỏng/.test(t), 'đã tính, có chứng từ vật tư vượt mức, lý do'); await shot('gia-thanh-xong');
    await p.getByRole('button', { name: 'Huỷ để tính lại' }).click(); await p.waitForTimeout(500); await dlg().getByRole('button', { name: 'Huỷ kết quả' }).click(); await p.waitForTimeout(2500);
    say(await id('costing-excess').locator('input[value="Cắt hỏng do chỉnh máy"]').count() === n, 'huỷ để tính lại vẫn giữ số và lý do đã nhập');
    await p.getByRole('button', { name: 'Tính giá thành và nhập kho' }).click(); await p.waitForTimeout(3000); say(/Đã tính/.test(await p.locator('.costing-actions').innerText()), 'tính lại được ngay');

    // Thẻ giá thành, lịch sử, tuỳ chọn
    await go('costing/cost-card'); await p.locator('.toolbar select').first().selectOption('10'); await p.getByRole('button', { name: 'Xem' }).click(); await p.waitForTimeout(1500);
    say(/4\.600/.test(await id('card-recovered').first().innerText()), 'thẻ giá thành có dòng trừ thu hồi'); await shot('the');
    await go('costing/history'); t = flat(await p.locator('.split-top').innerText()); say(/Vật tư vượt mức ghi 632/.test(t) && /Thu hồi phế liệu/.test(t) && /4\.600/.test(t), 'lịch sử có hai cột mới'); await shot('lich-su');
    await go('sys/settings'); const r = id('material-excess').locator('input'); await r.scrollIntoViewIfNeeded(); say(/^5/.test(await r.inputValue()), 'tuỳ chọn hiện 5%'); await shot('tuy-chon');
    await r.fill(''); await p.keyboard.press('Tab'); await p.getByRole('button', { name: /^Lưu/ }).first().click(); await p.waitForTimeout(1500); await go('sys/settings');
    say((await id('material-excess').locator('input').inputValue()) === '', 'xoá trắng là bỏ khai');
  } catch (e) { say(false, e.message); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
