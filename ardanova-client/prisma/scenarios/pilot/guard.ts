// Refuses to touch a database unless the operator named it and, for a remote one, the deployment proved itself.

const LOOPBACK_HOSTS = new Set(["localhost", "127.0.0.1", "::1", "[::1]"]);

export interface PilotGuardEnvironment {
  DATABASE_URL?: string;
  /** Must equal the value `confirmationFor` returns for this DATABASE_URL. */
  PILOT_SEED_CONFIRM?: string;
  /** The `deploymentKey` the demo deployment reports at /api/health; required for a non-loopback database. */
  PILOT_SEED_DEPLOYMENT_KEY?: string;
  /** Base URL of that deployment, e.g. https://example.up.railway.app. */
  PILOT_SEED_HEALTH_URL?: string;
}

export interface PilotTarget {
  host: string;
  port: string;
  database: string;
  loopback: boolean;
  /** Safe to print: no user, no password. */
  label: string;
}

export const confirmationFor = (target: Pick<PilotTarget, "label">): string =>
  `seed-pilot:${target.label}`;

export function parseTarget(databaseUrl: string | undefined): PilotTarget {
  if (!databaseUrl) throw new Error("DATABASE_URL is required.");
  let url: URL;
  try {
    url = new URL(databaseUrl);
  } catch {
    throw new Error("DATABASE_URL must be a valid PostgreSQL URL.");
  }
  if (url.protocol !== "postgres:" && url.protocol !== "postgresql:") {
    throw new Error("The pilot seed needs a PostgreSQL DATABASE_URL.");
  }
  const database = decodeURIComponent(url.pathname.replace(/^\//, ""));
  if (!database) throw new Error("DATABASE_URL must name a database.");
  const host = url.hostname.toLowerCase();
  const port = url.port || "5432";
  return {
    host,
    port,
    database,
    loopback: LOOPBACK_HOSTS.has(host),
    label: `${host}:${port}/${database}`,
  };
}

export type Fetcher = (
  url: string,
) => Promise<{ ok: boolean; json(): Promise<unknown> }>;

/** Throws unless the environment authorises writing to (or removing from) the target. */
export async function assertPilotAllowed(
  environment: PilotGuardEnvironment,
  fetcher: Fetcher = (url) =>
    fetch(url, { signal: AbortSignal.timeout(20_000) }),
): Promise<PilotTarget> {
  const target = parseTarget(environment.DATABASE_URL);
  const expected = confirmationFor(target);
  if (environment.PILOT_SEED_CONFIRM !== expected) {
    throw new Error(
      `Set PILOT_SEED_CONFIRM=${expected} to confirm this target. Nothing was changed.`,
    );
  }
  if (target.loopback) return target;

  const key = environment.PILOT_SEED_DEPLOYMENT_KEY?.trim();
  const base = environment.PILOT_SEED_HEALTH_URL?.trim();
  if (!key || !base) {
    throw new Error(
      "A non-local database also needs PILOT_SEED_DEPLOYMENT_KEY and PILOT_SEED_HEALTH_URL (the deployment's own /api/health must report that key). Nothing was changed.",
    );
  }
  let reported: unknown;
  try {
    const response = await fetcher(`${base.replace(/\/+$/, "")}/api/health`);
    if (!response.ok) throw new Error("health check failed");
    reported = ((await response.json()) as { deploymentKey?: unknown })
      ?.deploymentKey;
  } catch {
    throw new Error(
      "The deployment's /api/health could not be read, so the target is unproven. Nothing was changed.",
    );
  }
  if (reported !== key) {
    throw new Error(
      "The deployment's reported deploymentKey does not match PILOT_SEED_DEPLOYMENT_KEY. Nothing was changed.",
    );
  }
  return target;
}
