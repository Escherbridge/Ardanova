import { NextResponse } from "next/server";

import { env } from "~/env";

export const dynamic = "force-dynamic";

/** Browsers may reuse the redirect briefly; the signed link behind it lives longer. */
const REDIRECT_CACHE_CONTROL = "private, max-age=300";

/**
 * Public media read path for the private bucket: asks the backend for a short-lived
 * presigned GET and relays it as a 302. See ardanova-backend-api-mcp Storage/AGENTS.md.
 */
export async function GET(
  _request: Request,
  { params }: { params: Promise<{ key: string[] }> },
) {
  const { key: segments } = await params;

  // A dot segment would be collapsed by URL normalisation and could reach another backend route.
  if (segments.some((segment) => segment === "" || /^\.{1,2}$/.test(segment))) {
    return NextResponse.json({ error: "Invalid media key" }, { status: 400 });
  }

  const upstream = await fetch(
    `${env.API_URL}/api/media/${segments.map(encodeURIComponent).join("/")}`,
    {
      headers: { "X-Api-Key": env.API_KEY },
      redirect: "manual",
      cache: "no-store",
    },
  );

  const location = upstream.headers.get("location");
  if (upstream.status === 302 && location) {
    return new NextResponse(null, {
      status: 302,
      headers: { Location: location, "Cache-Control": REDIRECT_CACHE_CONTROL },
    });
  }

  const status = upstream.status === 400 ? 400 : 404;
  return NextResponse.json({ error: "Media not available" }, { status });
}
