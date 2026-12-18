import { cloudflareTest } from "@cloudflare/vitest-plugin";
import { defineConfig } from "vitest/config";

// Tests run inside the Workers runtime (workerd via Miniflare) with the real Durable Object.
// Claude and Workers AI are never called: tests pass a fake fetch / AI to createWorker().
export default defineConfig({
  plugins: [
    cloudflareTest({
      wrangler: { configPath: "./wrangler.jsonc" },
      // The Workers AI binding only exists remotely (it needs a Cloudflare login and costs
      // neurons); tests pass a fake AI to createWorker() instead.
      remoteBindings: false,
      miniflare: {
        // A placeholder so the "key configured" paths run. Not a real key.
        bindings: { ANTHROPIC_API_KEY: "test-key-not-real" },
      },
    }),
  ],
});
