// Nhân công, chi phí chung cố định trên mức bình thường (273): thẻ ở màn Tính giá thành, lấy theo gợi ý, hộp công suất bình thường, ô ở Tuỳ chọn, cột ở lịch sử giá thành.
// Chạy trong lúc `python tests/live/t331.py run ui` còn đợi Enter (đơn vị T331, tháng này đã tính giá thành có phần vượt). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/341-${n}.png`, fullPage: true });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const text = async (t) => flat(await id(t).innerText());
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const d = new Date();
    const month = async () => {
      const tb = p.locator('.toolbar').first();
      for (let i = 0; i < await tb.locator('select').count(); i++) { const o = await tb.locator('select').nth(i).locator('option').allInnerTexts(); if (o.length === 12) await tb.locator('select').nth(i).selectOption({ index: d.getMonth() }); }
      await p.waitForTimeout(1800);
    };

    // Đã tính: thẻ chỉ xem
    await go('costing/run'); await month();
    say(/Tăng ca chưa quen máy/.test(await text('costing-abnormal')) && /6274/.test(await text('costing-abnormal')), 'đã tính: thẻ nêu phần vượt đã ghi, có lý do');
    say(/Nhân công, chi phí chung vượt mức đã ghi/.test(await body()) && /6[.,]500[.,]000/.test(await body()), 'bảng chi phí nêu 6.500.000 ngoài giá thành'); await shot('da-tinh');

    // Huỷ để tính lại: gợi ý
    await p.getByRole('button', { name: 'Huỷ để tính lại' }).click(); await p.waitForTimeout(500); await dlg().locator('.btn-danger, .btn-primary').last().click(); await p.waitForTimeout(2500);
    say(/vượt 3 giờ/.test(await text('costing-abnormal')) && /bình thường (tháng \d+\/\d+ )?20/.test(await text('costing-abnormal')), 'chưa tính: thẻ nêu căn cứ giờ công, công suất');
    await id('ab-suggest').click(); await p.waitForTimeout(2000);
    say(/Trừ: nhân công, chi phí chung vượt mức/.test(await body()) && /6[.,]500[.,]000/.test(await text('costing-abnormal-total')), 'lấy theo gợi ý: trừ 6.500.000 khỏi giá thành'); await shot('goi-y');
    const reason = id('ab-table').locator('tbody tr').first().locator('input').last(); await reason.fill(''); await p.waitForTimeout(1200);
    say(/nhập lý do/.test(await body()), 'xoá lý do: báo thiếu lý do'); await reason.fill('Tăng ca chưa quen máy'); await p.waitForTimeout(1200);

    // Hộp công suất bình thường
    await id('ab-settings').click(); await p.waitForTimeout(1200); say(await id('cap-accounts').locator('input:checked').count() === 1 && (await id('cap-rows').locator('tbody input').first().inputValue()).startsWith('20'), 'hộp công suất: 6274 cố định, 20 giờ máy'); await shot('cong-suat');
    await id('cap-add').click(); await p.waitForTimeout(300); await id('cap-save').click(); await p.waitForTimeout(800); say(/một công suất|lớn hơn 0/.test(await text('cap-err')), 'thêm dòng trùng phạm vi, chưa có giờ: báo lỗi');
    await id('cap-rows').locator('tbody tr').last().getByRole('button', { name: 'Bỏ dòng' }).click(); await id('cap-save').click(); await p.waitForTimeout(1500); say(await p.locator('.dlg').count() === 0, 'lưu lại công suất');

    // Tính lại
    await p.getByRole('button', { name: /Tính giá thành và nhập kho/ }).click(); await p.waitForTimeout(3500); say(/chi phí vượt mức/.test(await body()), 'tính giá thành: có chứng từ chi phí vượt mức');

    await go('sys/settings'); say(await id('labor-excess').count() === 1 && (await id('labor-excess').locator('input').inputValue()).startsWith('20'), 'tuỳ chọn đơn vị có ô giờ công vượt 20%'); await id('labor-excess').scrollIntoViewIfNeeded(); await shot('tuy-chon');
    await go('costing/history'); say(/Nhân công, chi phí chung vượt mức ghi 632/.test(await body()) && /6[.,]500[.,]000/.test(await body()), 'lịch sử giá thành có cột nhân công, chi phí chung vượt mức'); await shot('lich-su');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/run'); await shot('hep'); say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
