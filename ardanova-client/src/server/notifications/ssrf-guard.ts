import "server-only";

import dns from "node:dns/promises";
import net from "node:net";

import { isAllowedPushEndpoint } from "~/lib/notifications/web-push";

export const MAX_DESTINATION_URL_LENGTH = 2048;

export type DnsLookupImpl = (
  hostname: string,
) => Promise<Array<{ address: string; family: number }>>;

const defaultLookup: DnsLookupImpl = (hostname) =>
  dns.lookup(hostname, { all: true });

function parseIpv4Tuple(ip: string): [number, number, number, number] | null {
  const parts = ip.split(".");
  if (parts.length !== 4) return null;
  const nums: number[] = [];
  for (const part of parts) {
    if (!/^\d{1,3}$/.test(part)) return null;
    const val = Number(part);
    if (val < 0 || val > 255) return null;
    nums.push(val);
  }
  const [a, b, c, d] = nums;
  if (
    a === undefined ||
    b === undefined ||
    c === undefined ||
    d === undefined
  ) {
    return null;
  }
  return [a, b, c, d];
}

export function isPublicIpv4(ip: string): boolean {
  const octets = parseIpv4Tuple(ip);
  if (!octets) return false;
  const [a, b, c] = octets;

  if (a === 0 || a === 10 || a === 127) return false;
  if (a === 100 && b >= 64 && b <= 127) return false; // CGNAT 100.64.0.0/10
  if (a === 169 && b === 254) return false; // Link-local
  if (a === 172 && b >= 16 && b <= 31) return false;
  if (a === 192 && b === 0 && c === 0) return false; // IETF protocol assignments
  if (a === 192 && b === 0 && c === 2) return false; // TEST-NET-1
  if (a === 192 && b === 88 && c === 99) return false; // 6to4 relay anycast
  if (a === 192 && b === 168) return false;
  if (a === 198 && (b === 18 || b === 19)) return false; // Benchmarking
  if (a === 198 && b === 51 && c === 100) return false; // TEST-NET-2
  if (a === 203 && b === 0 && c === 113) return false; // TEST-NET-3
  if (a >= 224) return false; // Multicast + reserved
  return true;
}

function expandIpv6Words(rawIp: string): number[] | null {
  if (rawIp.includes("%")) return null;
  let ip = rawIp.toLowerCase();

  // Handle IPv4-embedded suffix (e.g. ::ffff:127.0.0.1 or 64:ff9b::10.0.0.1)
  const lastColon = ip.lastIndexOf(":");
  if (lastColon !== -1 && ip.slice(lastColon + 1).includes(".")) {
    const v4 = parseIpv4Tuple(ip.slice(lastColon + 1));
    if (!v4) return null;
    const hi = ((v4[0] << 8) | v4[1]).toString(16);
    const lo = ((v4[2] << 8) | v4[3]).toString(16);
    ip = `${ip.slice(0, lastColon)}:${hi}:${lo}`;
  }

  const dbl = ip.split("::");
  if (dbl.length > 2) return null;

  const parseSide = (part: string) => {
    if (!part) return [];
    const groups = part.split(":");
    const out: number[] = [];
    for (const g of groups) {
      if (!/^[0-9a-f]{1,4}$/.test(g)) return null;
      out.push(Number.parseInt(g, 16));
    }
    return out;
  };

  if (dbl.length === 1) {
    const words = parseSide(dbl[0] ?? "");
    return words && words.length === 8 ? words : null;
  }

  const head = parseSide(dbl[0] ?? "");
  const tail = parseSide(dbl[1] ?? "");
  if (!head || !tail || head.length + tail.length > 8) return null;
  const fillCount = 8 - head.length - tail.length;
  return [...head, ...Array<number>(fillCount).fill(0), ...tail];
}

export function isPublicIpv6(rawIp: string): boolean {
  const words = expandIpv6Words(rawIp);
  if (!words || words.length !== 8) return false;
  const [w0 = 0, w1 = 0, w2 = 0, w3 = 0, w4 = 0, w5 = 0, w6 = 0, w7 = 0] =
    words;

  // Embedded IPv4-mapped (::ffff:0:0/96) and well-known NAT64 (64:ff9b::/96)
  const isMappedV4 =
    w0 === 0 && w1 === 0 && w2 === 0 && w3 === 0 && w4 === 0 && w5 === 0xffff;
  const isWellKnownNat64 =
    w0 === 0x0064 &&
    w1 === 0xff9b &&
    w2 === 0 &&
    w3 === 0 &&
    w4 === 0 &&
    w5 === 0;

  if (isMappedV4 || isWellKnownNat64) {
    const ip = `${(w6 >> 8) & 0xff}.${w6 & 0xff}.${(w7 >> 8) & 0xff}.${w7 & 0xff}`;
    return isPublicIpv4(ip);
  }

  // Only global unicast 2000::/3 is permitted
  if ((w0 & 0xe000) !== 0x2000) return false;
  // Exclude IETF protocol assignments 2001::/23 (0x2001 / 0x0000..0x01ff)
  if (w0 === 0x2001 && (w1 & 0xfe00) === 0) return false;
  // Exclude documentation 2001:db8::/32 and 3fff::/20
  if (w0 === 0x2001 && w1 === 0x0db8) return false;
  if (w0 === 0x3fff && (w1 & 0xf000) === 0) return false;
  // Exclude deprecated 6to4 2002::/16
  if (w0 === 0x2002) return false;

  return true;
}

export function isPublicIpAddress(rawIp: string): boolean {
  const cleaned =
    rawIp.startsWith("[") && rawIp.endsWith("]") ? rawIp.slice(1, -1) : rawIp;
  const family = net.isIP(cleaned);
  if (family === 4) return isPublicIpv4(cleaned);
  if (family === 6) return isPublicIpv6(cleaned);
  return false;
}

export interface DestinationGuardOptions {
  enforcePushAllowlist?: boolean;
  lookupImpl?: DnsLookupImpl;
}

/**
 * Validates that a remote notification/webhook URL is strictly HTTPS without
 * embedded credentials or fragments and resolves exclusively to public IPs.
 */
export async function assertPublicHttpsDestination(
  rawUrl: string,
  options: DestinationGuardOptions = {},
): Promise<URL> {
  if (
    typeof rawUrl !== "string" ||
    !rawUrl.trim() ||
    rawUrl.length > MAX_DESTINATION_URL_LENGTH
  ) {
    throw new Error("Destination URL is invalid or exceeds 2048 characters.");
  }

  let parsed: URL;
  try {
    parsed = new URL(rawUrl.trim());
  } catch {
    throw new Error("Destination URL is invalid.");
  }

  if (parsed.protocol !== "https:") {
    throw new Error("Destination URL must use HTTPS.");
  }
  if (parsed.username !== "" || parsed.password !== "") {
    throw new Error("Destination URL must not embed credentials.");
  }
  if (parsed.hash !== "") {
    throw new Error("Destination URL must not include a fragment.");
  }

  const host = parsed.hostname.toLowerCase();
  if (
    !host ||
    host === "localhost" ||
    host.endsWith(".localhost") ||
    host.endsWith(".local")
  ) {
    throw new Error("Destination host is not permitted.");
  }

  if (
    options.enforcePushAllowlist &&
    !isAllowedPushEndpoint(parsed.toString())
  ) {
    throw new Error("Push subscription endpoint host is not supported.");
  }

  const bareHost =
    host.startsWith("[") && host.endsWith("]") ? host.slice(1, -1) : host;
  if (net.isIP(bareHost)) {
    if (!isPublicIpAddress(bareHost)) {
      throw new Error("Destination IP address is not publicly routable.");
    }
    return parsed;
  }

  const lookup = options.lookupImpl ?? defaultLookup;
  const records = await lookup(bareHost).catch(() => []);
  if (!records || records.length === 0) {
    throw new Error("Destination hostname could not be resolved.");
  }
  for (const record of records) {
    if (!isPublicIpAddress(record.address)) {
      throw new Error("Destination resolved to a non-public IP address.");
    }
  }

  return parsed;
}
