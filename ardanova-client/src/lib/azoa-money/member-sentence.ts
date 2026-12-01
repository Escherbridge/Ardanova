/** A server sentence fit for a member: no CODE: prefix and no raw path (older servers sent both); else null. */
export function memberSentence(text: string | null): string | null {
  const stripped = text?.replace(/^[A-Z][A-Z0-9_]{2,63}:\s*/u, "").trim();
  return stripped && !/(^|\s)\/[\w-]+/u.test(stripped) ? stripped : null;
}
