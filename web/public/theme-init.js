/* Áp giao diện sáng / tối trước khi tải ứng dụng để không nháy trắng. Tệp riêng (không viết thẳng trong index.html) để chính sách nội dung chặn được mọi đoạn mã chèn vào trang. */
try {
  var p = localStorage.getItem('erp-theme');
  if (p === 'dark' || (p === 'system' && matchMedia('(prefers-color-scheme: dark)').matches)) document.documentElement.dataset.theme = 'dark';
  // Cỡ hiển thị (lib/theme.ts applyZoom): áp trước để không nháy; ứng dụng xưởng / kho / bán hàng không áp.
  var z = Number(localStorage.getItem('erp-zoom'));
  if (z >= 80 && z <= 150 && z !== 100 && !/^#\/(xuong|kho|ban)(\b|$)/.test(location.hash)) {
    document.documentElement.style.setProperty('zoom', String(z / 100));
    document.documentElement.style.setProperty('--z', String(z / 100));
  }
} catch (e) {}
