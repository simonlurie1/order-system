import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

export default defineConfig({
  plugins: [react()],
  server: {
    // Only for "npm run dev". In Docker, nginx does the same (see nginx.conf).
    proxy: {
      "/auth": "http://localhost:5001",
      "/orders": "http://localhost:5002",
      "/products": "http://localhost:5003",
    },
  },
  test: { environment: "jsdom" },
});
