import { defineConfig, type Plugin } from 'vite';
import react from '@vitejs/plugin-react';

// npm đặt npm_package_version khi chạy `npm run dev` / `npm run build` — số phiên bản hiện ở thanh trạng thái (footer).
const env = (globalThis as unknown as { process?: { env: Record<string, string | undefined> } }).process?.env ?? {};

// Dev: /api chuyển sang API .NET (cổng 5190, đổi bằng biến ERP_API). Bản build: API phục vụ cùng tên miền qua reverse proxy.
/**
 * Chính sách nội dung (CSP) ghi vào index.html của bản build: chỉ chạy mã của chính ứng dụng, chỉ gọi về chính máy chủ.
 * Nằm trong trang nên có hiệu lực theo từng bản phát hành, không phụ thuộc cấu hình nginx. Chống nhúng khung phải đặt ở header (deploy/nginx-security-headers.conf).
 * Kiểu viết thẳng (style=…) được phép vì React dùng; ảnh / PDF xem tại chỗ dùng blob:. Không áp khi chạy dev (Vite chèn mã nạp nóng).
 */
const CSP = ["default-src 'self'", "script-src 'self'", "style-src 'self' 'unsafe-inline'", "img-src 'self' data: blob:", "font-src 'self' data:",
  "connect-src 'self'", "frame-src 'self' blob:", "object-src 'self' blob:", "worker-src 'self' blob:", "base-uri 'self'", "form-action 'self'"].join('; ');
const csp: Plugin = {
  name: 'erp-csp',
  apply: 'build',
  transformIndexHtml: () => [{ tag: 'meta', attrs: { 'http-equiv': 'Content-Security-Policy', content: CSP }, injectTo: 'head-prepend' }],
};

export default defineConfig({
  plugins: [react(), csp],
  define: {
    __APP_VERSION__: JSON.stringify(env.npm_package_version ?? '0.0.0'),
    __BUILD_TIME__: JSON.stringify(new Date().toISOString()),
  },
  server: {
    port: 5180,
    // Giữ Host của trình duyệt như nginx (proxy_set_header Host) — API dựng Redirect URI SSO / địa chỉ quay về theo Host.
    proxy: { '/api': { target: env.ERP_API ?? 'http://localhost:5190', changeOrigin: false } },
  },
});
