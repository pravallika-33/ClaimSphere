import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import process from 'node:process'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // Without this, Vite binds only to IPv6 loopback (::1) — unreachable from the NGINX
    // container via host.docker.internal (which resolves to an IPv4 host-gateway address).
    // Binding all interfaces makes it reachable from both the host and the proxy container.
    host: true,
    // Lets the frontend use a relative API_BASE_URL ('/api') when hit directly at :5173,
    // matching what the NGINX reverse proxy (nginx/nginx.conf) does in front of both dev
    // servers — same relative path works through either entry point.
    // CLAIMSPHERE_API points a second dev server at another backend (the e2e tests use 5029).
    proxy: {
      '/api': process.env.CLAIMSPHERE_API ?? 'http://localhost:5019',
    },
  },
})
