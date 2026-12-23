import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
// The dev server proxies API and SignalR traffic so the browser needs no CORS setup.
const target = process.env.MES_API ?? 'https://localhost:5001'
export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { '/api': { target, secure: false }, '/hubs': { target, secure: false, ws: true } } }
})
