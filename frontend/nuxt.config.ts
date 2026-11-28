// The dashboard is a client-rendered SPA: `nuxt generate` emits static files that the
// ASP.NET Core host serves on the same origin as the API (spec §4, docs/adr/0001).
const api = process.env.TESSRA_API_URL ?? 'http://localhost:5080'

export default defineNuxtConfig({
  compatibilityDate: '2026-11-01',
  ssr: false,
  modules: ['@nuxt/ui'],
  css: ['~/assets/css/main.css'],
  devtools: { enabled: false },
  // Dev server is unauthenticated and exposes source; keep it off the network.
  devServer: { host: 'localhost' },
  typescript: { strict: true },

  // Local-first: no font downloads and no runtime icon API calls. Icons are bundled.
  ui: { fonts: false },
  icon: { provider: 'none', clientBundle: { scan: true } },

  app: {
    head: {
      title: 'Tessra',
      meta: [{ name: 'robots', content: 'noindex' }],
    },
  },

  // Dev only: proxy server routes so cookies, CSRF origin checks and share links behave
  // exactly as in production (one origin: http://localhost:3000).
  nitro: {
    // '/' and '/index.html' both prerender to index.html in parallel and can interleave.
    prerender: { ignore: ['/index.html'] },
    devProxy: {
      '/api': { target: `${api}/api`, changeOrigin: false },
      '/s/': { target: `${api}/s/`, changeOrigin: false },
      '/d/': { target: `${api}/d/`, changeOrigin: false },
      '/health': { target: `${api}/health`, changeOrigin: false },
    },
  },
})
