/* Áp giao diện sáng / tối trước khi tải ứng dụng để không nháy trắng. Tệp riêng (không viết thẳng trong index.html) để chính sách nội dung chặn được mọi đoạn mã chèn vào trang. */
try {
  var p = localStorage.getItem('erp-theme');
  if (p === 'dark' || (p === 'system' && matchMedia('(prefers-color-scheme: dark)').matches)) document.documentElement.dataset.theme = 'dark';
} catch (e) {}
