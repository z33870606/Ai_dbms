import { fileURLToPath, URL } from 'node:url';
import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';

// 本機 npm run dev 時，把 API 轉到正在跑的後端。Compose 預設是 8080。
const apiTarget = process.env.TABLEMINT_API ?? 'http://localhost:8080';
const hmrClientPort = Number(process.env.VITE_HMR_CLIENT_PORT);

// 建置結果直接輸出到 ASP.NET Core 的 wwwroot，由 UseDefaultFiles/UseStaticFiles 提供。
export default defineConfig({
  plugins: [vue()],
  build: {
    outDir: fileURLToPath(new URL('../TableMint.WebApi/wwwroot', import.meta.url)),
    emptyOutDir: true,
  },
  server: {
    strictPort: true,
    // API 轉發時的 Host 是 Compose 服務名稱 web，不是 localhost。
    allowedHosts: ['web'],
    // 經由 API 轉發時，瀏覽器的 HMR 要連回 8080，而不是容器內的 5173。
    hmr: hmrClientPort > 0 ? { clientPort: hmrClientPort } : undefined,
    // Windows 的 Docker 掛載不會送檔案變更事件，輪詢才能在存檔後更新。
    watch: {
      usePolling: process.env.CHOKIDAR_USEPOLLING === '1',
      interval: 300,
    },
    proxy: {
      '/api': apiTarget,
      '/health': apiTarget,
      '/swagger': apiTarget,
      '/openapi': apiTarget,
    },
  },
});
