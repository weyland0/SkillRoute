import { readFileSync } from 'node:fs';
import { Agent } from 'node:https';
import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

const local = fileURLToPath(new URL('../../.local/certs/', import.meta.url));

export default defineConfig(({ command, mode, isPreview }) => {
  if (command === 'build' || isPreview) {
    return { plugins: [react()] };
  }

  const env = loadEnv(mode, process.cwd(), 'SKILLROUTE_');
  const cert = readFileSync(env.SKILLROUTE_TLS_CERT ?? local + 'localhost.pem');
  const key = readFileSync(env.SKILLROUTE_TLS_KEY ?? local + 'localhost.key');
  const ca = env.SKILLROUTE_API_CA ? readFileSync(env.SKILLROUTE_API_CA) : cert;
  const api = new URL(env.SKILLROUTE_API_URL ?? 'https://localhost:7043');
  if (api.protocol !== 'https:' &&
    (api.protocol !== 'http:' || !['127.0.0.1', 'localhost', '[::1]'].includes(api.hostname))) {
    throw new Error('The local API proxy requires HTTPS or a loopback HTTP address.');
  }

  return {
    plugins: [react()],
    server: {
      host: 'localhost',
      port: 5173,
      strictPort: true,
      https: { cert, key },
      proxy: {
        '/api': {
          target: api.href,
          agent: api.protocol === 'https:' ? new Agent({ ca }) : undefined,
          changeOrigin: true,
          xfwd: true,
        },
      },
    },
  };
});
