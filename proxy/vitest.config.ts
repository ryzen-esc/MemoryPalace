import { cloudflareTest } from "@cloudflare/vitest-plugin";
import { defineConfig } from "vitest/config";

// Tests run inside the Workers runtime (workerd via Miniflare) with the real Durable Object.
// Claude is never called: tests pass a fake fetch to createWorker().
export default defineConfig({
  plugins: [
    cloudflareTest({
      wrangler: { configPath: "./wrangler.jsonc" },
      miniflare: {
        // A placeholder so the "key configured" paths run. Not a real key.
        bindings: { ANTHROPIC_API_KEY: "test-key-not-real" },
      },
    }),
  ],
});
