import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Em desenvolvimento, /api e /health vão para a API (docker compose: http://localhost:8080).
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: process.env.API_URL ?? 'http://localhost:8080', changeOrigin: true },
      '/health': { target: process.env.API_URL ?? 'http://localhost:8080', changeOrigin: true },
    },
  },
})
