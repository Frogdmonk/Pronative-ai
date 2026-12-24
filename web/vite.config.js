import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // The browser talks to the Vite dev server (port 5173). Vite forwards /chat to the
    // C# API, so the browser never needs to know the API's address (and no CORS setup).
    proxy: {
      '/chat': 'http://localhost:5080',
      '/documents': 'http://localhost:5080',
    },
  },
})
