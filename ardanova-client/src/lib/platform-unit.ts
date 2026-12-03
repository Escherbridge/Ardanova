/** What the ARDA balance read answers before the platform unit exists on the network: a known state, never a fault. */
export type PlatformUnitMissing = { platformUnitMissing: true };

export function isPlatformUnitMissing(
  value: unknown,
): value is PlatformUnitMissing {
  return (
    typeof value === "object" &&
    value !== null &&
    (value as { platformUnitMissing?: unknown }).platformUnitMissing === true
  );
}
