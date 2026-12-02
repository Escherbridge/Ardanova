import { TRPCError } from "@trpc/server";

/** A refused delete keeps the server's plain sentence, with a code the form can phrase. */
export function deleteRefusal(status: number, message: string): TRPCError {
  const code =
    status === 403
      ? "FORBIDDEN"
      : status === 404
        ? "NOT_FOUND"
        : status === 409
          ? "CONFLICT"
          : status === 400
            ? "BAD_REQUEST"
            : "INTERNAL_SERVER_ERROR";
  return new TRPCError({ code, message });
}
