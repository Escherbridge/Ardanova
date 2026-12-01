import { readErrorCode } from "~/components/ui/query-error-copy";

/** A server sentence is shown only when it reads like prose: no machine code, no path, short. */
function plainSentenceOf(error: unknown): string | null {
  const message = (error as { message?: unknown } | null)?.message;
  if (typeof message !== "string") return null;
  const text = message.trim();
  if (text.length < 8 || text.length > 160 || !text.includes(" ")) return null;
  if (/[_/\\{}[\]]|exception|status code/i.test(text)) return null;
  return /[.!?]$/.test(text) ? text : `${text}.`;
}

/** Seconds a refused member should wait, when the failure carries it (`data.retryAfterSeconds`). */
export function retryAfterSecondsOf(error: unknown): number | null {
  const data = (error as { data?: { retryAfterSeconds?: unknown } } | null)
    ?.data;
  const seconds = data?.retryAfterSeconds;
  return typeof seconds === "number" && seconds > 0 ? seconds : null;
}

/** One plain sentence for a failed publish; never a status code or the raw error. */
export function describePublishError(error: unknown): string {
  switch (readErrorCode(error)) {
    case "FORBIDDEN":
      return "You can share this once you are on its team.";
    case "NOT_FOUND":
      return "That item is no longer available.";
    case "UNPROCESSABLE_CONTENT": {
      const detail = plainSentenceOf(error);
      return detail
        ? `This can't be posted yet. ${detail}`
        : "This can't be posted yet.";
    }
    case "TOO_MANY_REQUESTS": {
      const seconds = retryAfterSecondsOf(error);
      if (seconds === null) {
        return "You've posted a lot this hour. Try again in a few minutes.";
      }
      const minutes = Math.max(1, Math.ceil(seconds / 60));
      return `You've posted a lot this hour. Try again in ${minutes} ${minutes === 1 ? "minute" : "minutes"}.`;
    }
    case "UNAUTHORIZED":
      return "Your session has ended. Sign in again, then post.";
    case "BAD_REQUEST":
      return "That couldn't be posted. Check what you wrote and try again.";
    default:
      return "We couldn't reach the feed. Nothing was posted. Try again.";
  }
}
