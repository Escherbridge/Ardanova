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
  // `@microsoft/signalr` dynamically requires its Node transport/cookie dependencies via
  // `__non_webpack_require__` at runtime, which Next's static NFT tracer omits from standalone output.
  outputFileTracingIncludes: {
    "/api/realtime": [
      "./node_modules/abort-controller/**/*",
      "./node_modules/event-target-shim/**/*",
      "./node_modules/eventsource/**/*",
      "./node_modules/fetch-cookie/**/*",
      "./node_modules/node-fetch/**/*",
      "./node_modules/psl/**/*",
      "./node_modules/punycode/**/*",
      "./node_modules/querystringify/**/*",
      "./node_modules/requires-port/**/*",
      "./node_modules/set-cookie-parser/**/*",
      "./node_modules/tough-cookie/**/*",
      "./node_modules/tr46/**/*",
      "./node_modules/universalify/**/*",
      "./node_modules/url-parse/**/*",
      "./node_modules/webidl-conversions/**/*",
      "./node_modules/whatwg-url/**/*",
      "./node_modules/ws/**/*",
    ],
  },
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
      // Checkout return URLs and bookmarks say /wallet; the wallet lives under /portfolio. Query (e.g. ?intent=) is kept.
      { source: "/wallet", destination: "/portfolio", permanent: false },
      {
        source: "/wallet/add-funds",
        destination: "/portfolio/add-funds",
        permanent: false,
      },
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
