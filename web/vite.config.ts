import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// npm đặt npm_package_version khi chạy `npm run dev` / `npm run build` — số phiên bản hiện ở thanh trạng thái (footer).
const env = (globalThis as unknown as { process?: { env: Record<string, string | undefined> } }).process?.env ?? {};

// Dev: /api chuyển sang API .NET (cổng 5190, đổi bằng biến ERP_API). Bản build: API phục vụ cùng tên miền qua reverse proxy.
export default defineConfig({
  plugins: [react()],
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
