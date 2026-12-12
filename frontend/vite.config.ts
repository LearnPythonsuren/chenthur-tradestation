/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// The browser always calls the API on its own origin (/api, /hubs). In development Vite proxies
// those paths to the API; in containers nginx does. This keeps the refresh cookie same-site and
// removes any need for CORS in the default deployments.
const apiTarget = process.env.VITE_API_PROXY_TARGET ?? 'http://localhost:5080';
const realtimeTarget = process.env.VITE_REALTIME_PROXY_TARGET ?? 'http://localhost:5090';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': { target: apiTarget, changeOrigin: false },
      '/health': { target: apiTarget, changeOrigin: false },
      '/hubs': { target: realtimeTarget, ws: true, changeOrigin: false },
    },
  },
  build: {
    // Maps are generated for error tracking but not referenced from the bundle; nginx refuses
    // to serve *.map so source is not published to every visitor.
    sourcemap: 'hidden',
    target: 'es2022',
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    restoreMocks: true,
  },
});
