// Kiểm tra lương chi tiết nhân viên (sau `python tests/live/t172.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-172';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const pick = async (label, value) => p.locator('.toolbar label.tb-field', { hasText: label }).first().locator('select').selectOption(value);

  await p.goto(E + '/#/payroll/batches'); await p.waitForTimeout(1200);
  await pick('Năm', '2026'); await p.waitForTimeout(900);
  const g = await p.locator('.dg-table').first().innerText();
  say(/03\/2026[\s\S]*Chi tiết NV|Chi tiết NV[\s\S]*03\/2026/.test(g) && /\b3\b/.test(g), 'danh sách bảng lương có cột Chi tiết NV');
  await p.setInputFiles('input[type=file]', 'C:/temp/uicheck/luong172.xlsx'); await p.waitForTimeout(1200);
  let d = await p.locator('.dlg').innerText();
  say(d.includes('Kèm chi tiết 3 nhân viên') && !d.includes('Thêm bộ phận') && d.includes('30.000.000') && d.includes('Đoàn phí NLĐ'), `nhập tệp nhân viên: khoá bảng bộ phận (${d.replace(/\s+/g, ' ').slice(0, 160)})`);
  await p.screenshot({ path: `erp/${name}-import.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  await p.goto(E + '/#/payroll/payslips'); await p.waitForTimeout(1000);
  await pick('Năm', '2026'); await pick('Tháng', '3'); await p.waitForTimeout(1200);
  const s1 = await p.locator('.dg-table').first().innerText();
  say(s1.includes('Tran Thi Binh') && s1.includes('22.699.000') && s1.includes('6.610.000'), 'bảng thanh toán tiền lương T3');
  await p.screenshot({ path: `erp/${name}-payslips.png` });

  await p.goto(E + '/#/payroll/employee-summary'); await p.waitForTimeout(1000);
  await pick('Năm', '2026'); await p.waitForTimeout(1200);
  const s2 = await p.locator('.dg-table').first().innerText();
  say(s2.includes('John Smith') && s2.includes('50.000.000'), 'tổng hợp lương nhân viên 2026');

  await p.goto(E + '/#/payroll/pit'); await p.waitForTimeout(1000);
  await pick('Năm', '2026'); await pick('Kỳ', 'q2'); await p.waitForTimeout(1200);
  const body = await p.locator('.split').first().innerText();
  say(/Tổng số người lao động\s+3/.test(body) && /Tổng số thuế TNCN đã khấu trừ\s+6\.411\.000/.test(body), 'khấu trừ thuế quý 2: 3 người, 6.411.000');
  await p.locator('.dg-table tbody tr', { hasText: 'NV002' }).first().click();
  await p.screenshot({ path: `erp/${name}-pit.png` });
  const popup = ctx.waitForEvent('page', { timeout: 5000 }).catch(() => null);
  const dl = p.waitForEvent('download', { timeout: 5000 }).catch(() => null);
  await p.locator('.toolbar button', { hasText: 'In chứng từ khấu trừ' }).click(); await p.waitForTimeout(2000);
  const got = (await popup) || (await dl);
  say(!!got, 'in chứng từ khấu trừ mở PDF');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
