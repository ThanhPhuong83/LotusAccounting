// Ảnh + kiểm tra danh sách chứng từ lấy từng trang (Hoá đơn bán hàng, Phiếu thu) trên đơn vị 1 (chỉ đọc): cỡ trang 2, sang trang sau, chọn dòng hiện
// chi tiết, mở thẳng tới chứng từ ở trang sau (drill select → máy chủ trả đúng trang). Tham số: <tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'voucher-lists';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => {
    const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s));
    for (const k of ['erp.grid.trade.HD', 'erp.grid.voucher.PT']) localStorage.setItem(k, JSON.stringify({ widths: {}, frozen: 0, pageSize: 2 }));
  });
  await p.reload(); await p.waitForTimeout(1200);
  const pager = async () => (await p.locator('.dg-pager span').first().innerText()).replace(/\s+/g, ' ');
  const selNo = async () => (await p.locator('.dg-table tbody tr.is-sel').first().innerText().catch(() => '')).replace(/\s+/g, ' ').slice(0, 40);

  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(2000);
  const a1 = await pager();
  const s1 = await selNo();
  await p.locator('[aria-label="Trang sau"]').first().click(); await p.waitForTimeout(1500);
  const a2 = await pager();
  await p.locator('.dg-table tbody tr').first().click(); await p.waitForTimeout(1200);
  const detail = await p.locator('.panel-title, .tabs').first().innerText().catch(() => '');
  console.log('HĐ bán:', a1, '| chọn', s1, '→', a2, '| chi tiết:', detail.replace(/\s+/g, ' ').slice(0, 60), a1.includes('1–2') && a2.includes('3–') ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}-1-hd.png` });

  // Mở thẳng tới chứng từ cuối (cũ nhất) qua drill select: lưới tự sang trang có nó và chọn nó.
  const ids = await p.evaluate(async () => {
    const s = JSON.parse(localStorage.getItem('erp.session'));
    const r = await fetch('/api/trade-vouchers?type=HD&from=2021-01-01&to=2026-12-31', { headers: { Authorization: 'Bearer ' + s.token, 'X-Company-Id': '1' } });
    return (await r.json()).map((x) => [x.id, x.voucher_no]);
  });
  const [lastId, lastNo] = ids[ids.length - 1];
  // drillTo('sales/invoices', { select }) như màn Hoá đơn điện tử: sessionStorage erp.drill.<màn> rồi chuyển màn.
  await p.goto(E + '/#/'); await p.waitForTimeout(500);
  await p.evaluate(([id]) => { sessionStorage.setItem('erp.drill.sales/invoices', JSON.stringify({ select: id })); window.location.hash = '#/sales/invoices'; }, [lastId]);
  await p.waitForTimeout(2500);
  const d1 = await pager();
  const d2 = await selNo();
  console.log('mở thẳng HĐ', lastNo, ':', d1, '| đang chọn', d2, d2.includes(lastNo) && !d1.includes('1–2') ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}-1b-drill.png` });

  await p.goto(E + '/#/cash/receipts'); await p.waitForTimeout(2000);
  const b1 = await pager();
  await p.locator('[aria-label="Trang sau"]').first().click(); await p.waitForTimeout(1200);
  console.log('Phiếu thu:', b1, '→', await pager());
  await p.screenshot({ path: `erp/${name}-2-pt.png` });
  console.log('errors:', errs.length ? errs.join(' | ') : 'none');
  await browser.close();
})();
