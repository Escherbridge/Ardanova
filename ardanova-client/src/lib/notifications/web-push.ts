const OWNER_KEY = "ardanova:push-owner";
const WORKER_PATH = "/sw.js";

const EXACT_PUSH_HOSTS = new Set([
  "fcm.googleapis.com",
  "android.googleapis.com",
  "push.services.mozilla.com",
  "push.apple.com",
  "notify.windows.com",
]);

const SUFFIX_PUSH_HOSTS = [
  ".push.services.mozilla.com",
  ".push.apple.com",
  ".notify.windows.com",
] as const;

function readOwner(): string | null {
  if (typeof window === "undefined") return null;
  try {
    return window.localStorage.getItem(OWNER_KEY);
  } catch {
    return null;
  }
}

function writeOwner(userId: string | null): void {
  if (typeof window === "undefined") return;
  try {
    if (userId) {
      window.localStorage.setItem(OWNER_KEY, userId);
    } else {
      window.localStorage.removeItem(OWNER_KEY);
    }
  } catch {
    // Storage may be blocked in private browsing modes.
  }
}

export function supportsWebPush(): boolean {
  return (
    typeof window !== "undefined" &&
    "serviceWorker" in navigator &&
    "PushManager" in window &&
    "Notification" in window &&
    window.isSecureContext
  );
}

/**
 * Decodes a base64url VAPID application server public key and verifies
 * that it represents an uncompressed 65-byte NIST P-256 point (prefix 0x04).
 */
export function decodePushKey(key: string): Uint8Array {
  const trimmed = key.trim();
  if (!/^[A-Za-z0-9_-]+={0,2}$/.test(trimmed)) {
    throw new Error("The browser push key is invalid. Contact support.");
  }
  const normalized =
    trimmed.replace(/-/g, "+").replace(/_/g, "/") +
    "=".repeat((4 - (trimmed.length % 4)) % 4);
  try {
    const raw =
      typeof atob === "function"
        ? atob(normalized)
        : Buffer.from(normalized, "base64").toString("binary");
    const bytes = Uint8Array.from(raw, (char) => char.charCodeAt(0));
    if (bytes.length !== 65 || bytes[0] !== 4) {
      throw new Error("The browser push key is invalid. Contact support.");
    }
    return bytes;
  } catch {
    throw new Error("The browser push key is invalid. Contact support.");
  }
}

/**
 * Validates that a browser push subscription endpoint points to a known
 * HTTPS push provider, blocking private networks, credentials, and lookalikes.
 */
export function isAllowedPushEndpoint(rawUrl: string): boolean {
  if (typeof rawUrl !== "string" || !rawUrl.trim()) return false;
  let parsed: URL;
  try {
    parsed = new URL(rawUrl);
  } catch {
    return false;
  }

  if (parsed.protocol !== "https:") return false;
  if (parsed.username !== "" || parsed.password !== "") return false;
  if (parsed.hash !== "") return false;
  if (parsed.port !== "" && parsed.port !== "443") return false;

  const host = parsed.hostname.toLowerCase();
  if (!host || host.includes("..") || host.endsWith(".")) return false;
  if (EXACT_PUSH_HOSTS.has(host)) return true;

  return SUFFIX_PUSH_HOSTS.some(
    (suffix) => host.endsWith(suffix) && host.length > suffix.length,
  );
}

async function existingPushRegistration(): Promise<
  ServiceWorkerRegistration | undefined
> {
  if (!supportsWebPush()) return undefined;
  const registration = await navigator.serviceWorker.getRegistration("/");
  const scriptUrl =
    registration?.active?.scriptURL ??
    registration?.waiting?.scriptURL ??
    registration?.installing?.scriptURL;
  return scriptUrl === new URL(WORKER_PATH, window.location.origin).href
    ? registration
    : undefined;
}

function waitForActiveWorker(
  registration: ServiceWorkerRegistration,
): Promise<void> {
  if (registration.active) return Promise.resolve();
  return new Promise((resolve, reject) => {
    const worker = registration.installing ?? registration.waiting;
    if (!worker) {
      reject(new Error("Browser push could not start. Please try again."));
      return;
    }
    const timeout = window.setTimeout(() => {
      worker.removeEventListener("statechange", onStateChange);
      reject(new Error("Browser push setup timed out. Please try again."));
    }, 10000);
    const onStateChange = () => {
      if (worker.state === "activated") {
        window.clearTimeout(timeout);
        worker.removeEventListener("statechange", onStateChange);
        resolve();
      } else if (worker.state === "redundant") {
        window.clearTimeout(timeout);
        worker.removeEventListener("statechange", onStateChange);
        reject(new Error("Browser push could not start. Please try again."));
      }
    };
    worker.addEventListener("statechange", onStateChange);
    onStateChange();
  });
}

export async function registerPushServiceWorker(): Promise<ServiceWorkerRegistration> {
  if (!supportsWebPush()) {
    throw new Error(
      "Browser push needs a supported browser and a secure connection.",
    );
  }
  const registration = await navigator.serviceWorker.register(WORKER_PATH, {
    scope: "/",
  });
  await waitForActiveWorker(registration);
  return registration;
}

export async function getDevicePushSubscription(): Promise<PushSubscription | null> {
  const registration = await existingPushRegistration();
  return (await registration?.pushManager.getSubscription()) ?? null;
}

export async function getCurrentPushSubscription(
  userId: string,
): Promise<PushSubscription | null> {
  if (readOwner() !== userId) return null;
  return getDevicePushSubscription();
}

export async function clearBrowserPush(): Promise<void> {
  const registration = await existingPushRegistration();
  const subscription = await registration?.pushManager.getSubscription();
  if (subscription) {
    await subscription.unsubscribe();
  }
  writeOwner(null);
}

export async function reconcilePushOwner(userId: string | null): Promise<void> {
  const prior = readOwner();
  if (prior && prior !== userId) {
    await clearBrowserPush();
  }
}

export async function enrollBrowserPush(
  userId: string,
  publicKey: string,
): Promise<PushSubscription> {
  if (!supportsWebPush()) {
    throw new Error(
      "Browser push needs a supported browser and a secure connection.",
    );
  }
  const applicationServerKey = decodePushKey(publicKey);
  const permission = await Notification.requestPermission();
  if (permission !== "granted") {
    throw new Error(
      "Browser permission was not granted. You can change this in your browser settings.",
    );
  }
  await reconcilePushOwner(userId);
  const registration = await registerPushServiceWorker();
  let subscription = await registration.pushManager.getSubscription();
  if (subscription && readOwner() !== userId) {
    await subscription.unsubscribe();
    subscription = null;
  }
  if (!subscription) {
    subscription = await registration.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey: Uint8Array.from(applicationServerKey),
    });
  }
  if (!isAllowedPushEndpoint(subscription.endpoint)) {
    await subscription.unsubscribe();
    writeOwner(null);
    throw new Error("The browser push endpoint is not supported.");
  }
  writeOwner(userId);
  return subscription;
}

export interface SerializedPushSubscription {
  endpoint: string;
  p256dh: string;
  auth: string;
}

/**
 * Extracts validated endpoint + base64url ECDH keys from a browser PushSubscription.
 */
export function serializePushSubscription(
  subscription: PushSubscription,
): SerializedPushSubscription {
  const json =
    typeof subscription.toJSON === "function" ? subscription.toJSON() : null;
  const endpoint = json?.endpoint ?? subscription.endpoint;
  const p256dh = json?.keys?.p256dh ?? "";
  const auth = json?.keys?.auth ?? "";

  if (!isAllowedPushEndpoint(endpoint) || !p256dh || !auth) {
    throw new Error("The browser push subscription payload is incomplete.");
  }
  return { endpoint, p256dh, auth };
}
