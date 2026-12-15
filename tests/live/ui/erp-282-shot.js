// Số dư đầu kỳ ngoại tệ: thêm 1122 USD 100 = 2.500.000, sửa số tiền VND → nguyên tệ giữ nguyên; tự xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const sql = (q) => execFileSync('C:/Program Files/PostgreSQL/17/bin/psql.exe', ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
(async () => {
  const b = await chromium.launch(); const p = await b.newPage({ viewport: { width: 1450, height: 950 } });
  let ok = true; const say = (c, m) => { console.log((c ? 'OK  ' : 'BAD ') + m); if (!c) ok = false; };
  try {
    await p.goto('http://localhost:5180');
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.goto('http://localhost:5180/#/gl/opening'); await p.reload(); await p.waitForTimeout(1500);
    await p.getByRole('button', { name: 'Thêm số dư' }).click(); await p.waitForTimeout(500);
    const dlg = p.locator('[role=dialog]').last();
    const combos = dlg.locator('input.inp, .combo input');
    await dlg.locator('label', { hasText: 'Tài khoản' }).locator('input').first().fill('1122'); await p.waitForTimeout(300); await p.keyboard.press('Enter');
    await dlg.locator('label', { hasText: 'Số tiền (VND)' }).locator('input').fill('2500000');
    await dlg.locator('label', { hasText: 'Loại tiền' }).locator('input').first().fill('USD'); await p.waitForTimeout(300); await p.keyboard.press('Enter');
    await p.waitForTimeout(300);
    await dlg.getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(600);
    say((await dlg.innerText()).includes('Nhập số nguyên tệ (USD)'), 'thiếu nguyên tệ → báo lỗi');
    await dlg.locator('label', { hasText: 'Nguyên tệ (USD)' }).locator('input').fill('100');
    await dlg.getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(1000);
    say(sql("select debit || '/' || debit_fc || '/' || currency from opening_balances where company_id = 1 and account = '1122'") === '2500000.00/100.00/USD', 'lưu 1122: 2.500.000 VND, 100 USD');
    await p.locator('.dg-row, tr', { hasText: '1122' }).first().dblclick(); await p.waitForTimeout(600);
    const d2 = p.locator('[role=dialog]').last();
    say(await d2.locator('label', { hasText: 'Nguyên tệ (USD)' }).locator('input').inputValue() === '100', 'mở sửa: hiện nguyên tệ đã lưu');
    await d2.locator('label', { hasText: 'Số tiền (VND)' }).locator('input').fill('2600000');
    await d2.getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(1000);
    say(sql("select debit || '/' || debit_fc || '/' || currency from opening_balances where company_id = 1 and account = '1122'") === '2600000.00/100.00/USD', 'sửa số tiền VND → nguyên tệ, loại tiền giữ nguyên');
    await p.screenshot({ path: 'erp/opening-fc.png' });
  } catch (e) { console.log('ERR', e.message); ok = false; } finally {
    sql("delete from opening_balances where company_id = 1 and account = '1122'");
    sql("delete from audit_log where entity = 'opening_balance' and entity_id = '1122'");
    await b.close();
  }
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
