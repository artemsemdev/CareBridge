import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig({
  // The AppHost serves this SPA through the v2 BFF under /legacy/ (CAREBRIDGE_LEGACY_UI_BASE); on its own it stays at /.
  base: process.env.CAREBRIDGE_LEGACY_UI_BASE ?? '/',
  plugins: [react()],
  server: {
    port: 3000,
  },
})
