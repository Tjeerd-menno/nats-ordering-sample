import react from '@vitejs/plugin-react'
import { defineConfig, type ProxyOptions } from 'vite'

const ordering = process.env.services__ordering__http__0 || 'http://localhost:7421'
const fulfillment = process.env.services__fulfillment__http__0 || 'http://localhost:7422'

function api(target: string): ProxyOptions {
  return {
    target,
    changeOrigin: true,
    configure(proxy) {
      proxy.on('proxyRes', (upstream, _request, response) => {
        if (!upstream.headers['content-type']?.startsWith('text/event-stream')) return
        // The proxy copies the headers after this event and holds them until the first body byte.
        // Send them right away so the browser sees the stream open before the first order arrives.
        setImmediate(() => {
          if (!response.writableEnded) response.flushHeaders()
        })
        // Piping does not pass on an upstream connection that breaks off, for example on a service restart.
        upstream.on('close', () => {
          if (!upstream.complete) response.destroy()
        })
      })
    },
  }
}

export default defineConfig({
  plugins: [react()],
  server: {
    port: Number.parseInt(process.env.PORT || '7420', 10),
    strictPort: true,
    proxy: {
      '/api/ordering': api(ordering),
      '/api/fulfillment': api(fulfillment),
    },
  },
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: 'react', test: /node_modules\/(react|react-dom|react-router|react-router-dom|scheduler)\// },
            { name: 'mantine', test: /node_modules\/(@mantine|@floating-ui)\// },
          ],
        },
      },
    },
  },
})
