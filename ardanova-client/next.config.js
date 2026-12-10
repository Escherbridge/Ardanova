/**
 * Run `build` or `dev` with `SKIP_ENV_VALIDATION` to skip env validation. This is especially useful
 * for Docker builds.
 */
import "./src/env.js";

/** @type {import("next").NextConfig} */
const config = {
  // Turbopack: use cwd as workspace root when running dev (avoids multiple-lockfile warning)
  turbopack: { root: process.cwd() },
  // Enable standalone output for Docker deployment
  output: "standalone",
  serverExternalPackages: ["@microsoft/signalr"],
  typescript: {
    ignoreBuildErrors: false,
  },
  // Lint is run via `npm run lint` / CI; type-checked ESLint rules are noisy with `strict: false`.
  eslint: {
    ignoreDuringBuilds: true,
  },
  // Security / cache control headers for the push-only service worker.
  async headers() {
    return [
      {
        source: "/sw.js",
        headers: [
          {
            key: "Cache-Control",
            value: "no-cache, no-store, must-revalidate",
          },
          {
            key: "Service-Worker-Allowed",
            value: "/",
          },
        ],
      },
    ];
  },
  // Legacy share-image path used by external cards; serves the existing brand image.
  async rewrites() {
    return [
      { source: "/og-image.png", destination: "/og/ardanova-og-1200x630.png" },
    ];
  },
  async redirects() {
    return [
      {
        source: "/signin",
        destination: "/auth/signin",
        permanent: true,
      },
      {
        source: "/sign-in",
        destination: "/auth/signin",
        permanent: true,
      },
      {
        source: "/register",
        destination: "/auth/signin?mode=signup",
        permanent: true,
      },
    ];
  },
};

export default config;
