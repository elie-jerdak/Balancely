
import type { NextConfig } from "next";

const backendUrl =
  process.env.BALANCELY_API_URL ?? "http://localhost:8081";

const nextConfig: NextConfig = {
  cacheComponents: true,
  partialPrefetching: true,

  async rewrites() {
    return [
      {
        source: "/api/dashboard",
        destination: `${backendUrl}/api/dashboard`,
      },
      {
        source: "/api/analytics/:path*",
        destination: `${backendUrl}/api/analytics/:path*`,
      },
      {
        source: "/api/experiments/:path*",
        destination: `${backendUrl}/api/experiments/:path*`,
      },
      {
        source: "/api/test",
        destination: `${backendUrl}/api/test`,
      },
      {
        source: "/api/test/:path*",
        destination: `${backendUrl}/api/test/:path*`,
      },
    ];
  },
};

export default nextConfig;
