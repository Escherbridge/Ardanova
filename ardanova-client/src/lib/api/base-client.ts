import "server-only";
import {
  getActorAssertion,
  isActorAssertionActive,
} from "~/server/actor-assertion";
import { recordApiFailure } from "./failure-trail";

/**
 * Generic Base API Client
 * Reusable foundation for any REST API integration
 */

export interface ApiResponse<T> {
  data?: T;
  error?: string;
  status: number;
  /** The machine `code` field of a non-2xx body, verbatim; absent when the body had none. */
  code?: string;
  /** The `intentId` a money refusal names (a payment held for review), verbatim; absent otherwise. */
  intentId?: string;
  /** The `Retry-After` header of a refusal (a 429), in whole seconds; absent when the API sent none. */
  retryAfterSeconds?: number;
  /** The `conflictId` a 409 body names (e.g. the existing HELP_WANTED post a duplicate ask collided with), verbatim; absent otherwise. */
  conflictId?: string;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasNextPage: boolean;
  hasPreviousPage: boolean;
}

export interface BaseApiClientConfig {
  baseUrl: string;
  headers?: Record<string, string>;
  timeout?: number;
}

export class BaseApiClient {
  protected readonly baseUrl: string;
  protected readonly defaultHeaders: Record<string, string>;
  protected readonly timeout: number;

  constructor(config: BaseApiClientConfig) {
    this.baseUrl = config.baseUrl;
    this.defaultHeaders = {
      "Content-Type": "application/json",
      ...config.headers,
    };
    this.timeout = config.timeout ?? 30000;
  }

  protected async request<T>(
    endpoint: string,
    options: RequestInit = {},
  ): Promise<ApiResponse<T>> {
    const url = `${this.baseUrl}${endpoint}`;

    const headers = new Headers(this.defaultHeaders);
    new Headers(options.headers).forEach((value, name) =>
      headers.set(name, value),
    );
    headers.delete("X-Ardanova-Actor");
    // One id per call, echoed by the API in logs and the X-Correlation-Id response header.
    const correlationId = crypto.randomUUID();
    headers.set(CORRELATION_HEADER, correlationId);
    const hasActorAssertion = isActorAssertionActive();
    const actorBody = hasActorAssertion
      ? materializeActorRequestBody(options.body)
      : undefined;
    const bodyBytes =
      actorBody === undefined ? undefined : new TextEncoder().encode(actorBody);
    const actorAssertion = getActorAssertion({
      method: options.method ?? "GET",
      url,
      body: bodyBytes,
      contentType: headers.get("Content-Type"),
      idempotencyKey: headers.get("X-Idempotency-Key"),
    });
    if (actorAssertion) headers.set("X-Ardanova-Actor", actorAssertion);

    try {
      const controller = new AbortController();
      const timeoutId = setTimeout(() => controller.abort(), this.timeout);

      const response = await fetch(url, {
        ...options,
        ...(actorBody ? { body: actorBody } : {}),
        headers,
        signal: controller.signal,
      });

      clearTimeout(timeoutId);

      if (!response.ok) {
        logApiFailure(options.method ?? "GET", response.status, correlationId);
        const refusal = failed<T>(response.status, await response.text());
        const retryAfter = Math.ceil(
          Number(response.headers.get("Retry-After")),
        );
        return Number.isFinite(retryAfter) && retryAfter > 0
          ? { ...refusal, retryAfterSeconds: retryAfter }
          : refusal;
      }

      // Handle empty responses
      const text = await response.text();
      if (!text) {
        return { status: response.status };
      }

      const data = JSON.parse(text) as T;
      return { data, status: response.status };
    } catch (error) {
      logApiFailure(
        options.method ?? "GET",
        error instanceof Error && error.name === "AbortError" ? 408 : 500,
        correlationId,
        error instanceof Error ? error.name : "UnknownError",
      );
      if (error instanceof Error && error.name === "AbortError") {
        return {
          error: "Request timeout",
          status: 408,
        };
      }
      return {
        error: error instanceof Error ? error.message : "Unknown error",
        status: 500,
      };
    }
  }

  get<T>(
    endpoint: string,
    extraHeaders?: Record<string, string>,
  ): Promise<ApiResponse<T>> {
    return this.request<T>(endpoint, { method: "GET", headers: extraHeaders });
  }

  post<T>(
    endpoint: string,
    body?: unknown,
    extraHeaders?: Record<string, string>,
  ): Promise<ApiResponse<T>> {
    return this.request<T>(endpoint, {
      method: "POST",
      body: body ? JSON.stringify(body) : undefined,
      headers: extraHeaders,
    });
  }

  put<T>(endpoint: string, body?: unknown): Promise<ApiResponse<T>> {
    return this.request<T>(endpoint, {
      method: "PUT",
      body: body ? JSON.stringify(body) : undefined,
    });
  }

  patch<T>(endpoint: string, body?: unknown): Promise<ApiResponse<T>> {
    return this.request<T>(endpoint, {
      method: "PATCH",
      body: body ? JSON.stringify(body) : undefined,
    });
  }

  delete<T>(endpoint: string): Promise<ApiResponse<T>> {
    return this.request<T>(endpoint, { method: "DELETE" });
  }
}

const CORRELATION_HEADER = "X-Correlation-Id";

/** Method, status and correlation id only: never the URL (ids), headers or bodies. */
function logApiFailure(
  method: string,
  status: number,
  correlationId: string,
  errorName?: string,
) {
  console.warn(
    `[api] ${method} failed status=${status}${errorName ? ` error=${errorName}` : ""} correlation=${correlationId}`,
  );
}

function materializeActorRequestBody(
  body: BodyInit | null | undefined,
): string {
  if (body === undefined || body === null) return "";
  if (typeof body !== "string") {
    throw new Error(
      "Actor-signed requests require a materialized JSON string body.",
    );
  }
  return body;
}

/** A non-2xx response, also noted on the procedure's failure trail so tRPC can keep its status. */
function failed<T>(status: number, errorText: string): ApiResponse<T> {
  const error = readApiError(errorText, status);
  recordApiFailure({ status, message: error });
  const code = readApiErrorField(errorText, "code");
  const intentId = readApiErrorField(errorText, "intentId");
  const conflictId = readApiErrorField(errorText, "conflictId");
  return {
    error,
    status,
    ...(code === undefined ? {} : { code }),
    ...(intentId === undefined ? {} : { intentId }),
    ...(conflictId === undefined ? {} : { conflictId }),
  };
}

/** A string field a JSON error body carries (money routes' `MoneyRefusal`: `code`, `intentId`; a 409's `conflictId`), if any. */
function readApiErrorField(
  errorText: string,
  field: "code" | "intentId" | "conflictId",
): string | undefined {
  try {
    const parsed: unknown = JSON.parse(errorText);
    if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
      const value = (parsed as Record<string, unknown>)[field];
      if (typeof value === "string" && value.trim()) return value.trim();
    }
  } catch {
    // A plain-text body has no machine fields.
  }
  return undefined;
}

/** Extracts safe server action messages from JSON error envelopes and problem details. */
function readApiError(errorText: string, status: number): string {
  if (!errorText) return `HTTP ${status}`;

  try {
    const parsed: unknown = JSON.parse(errorText);
    if (typeof parsed === "string" && parsed.trim()) return parsed;
    if (parsed && typeof parsed === "object") {
      const payload = parsed as Record<string, unknown>;
      for (const key of ["error", "detail", "title"]) {
        const value = payload[key];
        if (typeof value === "string" && value.trim()) return value;
      }
    }
  } catch {
    // Plain-text API responses remain useful as-is.
  }

  return errorText;
}

/**
 * Create a client with API Key authentication
 */
export function createApiKeyClient(
  baseUrl: string,
  apiKey: string,
  headerName = "X-Api-Key",
) {
  return new BaseApiClient({
    baseUrl,
    headers: { [headerName]: apiKey },
  });
}

/**
 * Create a client with Bearer token authentication
 */
export function createBearerClient(baseUrl: string, token: string) {
  return new BaseApiClient({
    baseUrl,
    headers: { Authorization: `Bearer ${token}` },
  });
}
