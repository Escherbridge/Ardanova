import { apiClient } from "~/lib/api";
import { segment } from "~/lib/api/path";
import type { MembershipCredential } from "~/lib/api/ardanova/endpoints/membership-credentials";

/**
 * Issues the voting credential to a freshly accepted applicant; same endpoint the manual "Grant" button uses.
 * Idempotent (skips when any credential exists) and best-effort: a failure leaves the manual grant as the fallback.
 */
export async function grantCredentialOnAccept(
  projectId: string,
  userId: string,
): Promise<boolean> {
  const existing = await apiClient.membershipCredentials.getByProjectAndUser(
    projectId,
    userId,
  );
  if (!existing.error && existing.data) return true;

  const granted = await apiClient.post<MembershipCredential>(
    `/api/membershipcredentials/project/${segment(projectId)}/user/${segment(userId)}`,
    {},
  );
  if (granted.error) {
    console.error(
      `Credential grant on accept failed (${granted.status}): ${granted.error}`,
    );
    return false;
  }
  return true;
}
