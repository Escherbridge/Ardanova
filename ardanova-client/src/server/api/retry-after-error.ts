import { TRPCError, type TRPC_ERROR_CODE_KEY } from "@trpc/server";

/**
 * Rides on a `TRPCError`'s `cause` so `errorFormatter` (`./trpc.ts`) can expose the API's `Retry-After` as
 * `error.data.retryAfterSeconds` (the composer reads it to say when to try again). Mirrors `TaskClaimRefusalCause`.
 */
export class RetryAfterCause extends Error {
  constructor(readonly seconds: number) {
    super(`Retry after ${seconds}s`);
    this.name = "RetryAfterCause";
  }
}

/** A refused call as a TRPCError, carrying the API's `Retry-After` (whole seconds) when it sent one. */
export function errorWithRetryAfter(
  code: TRPC_ERROR_CODE_KEY,
  message: string,
  retryAfterSeconds: number | undefined,
): TRPCError {
  return new TRPCError({
    code,
    message,
    ...(retryAfterSeconds && retryAfterSeconds > 0
      ? { cause: new RetryAfterCause(retryAfterSeconds) }
      : {}),
  });
}

/** The retry delay a procedure attached to its error, or null. */
export function readRetryAfterSeconds(error: TRPCError): number | null {
  return error.cause instanceof RetryAfterCause ? error.cause.seconds : null;
}
