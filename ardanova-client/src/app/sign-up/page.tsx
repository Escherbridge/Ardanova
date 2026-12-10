import type { Metadata } from "next";
import { redirect } from "next/navigation";
import {
  buildSignInHref,
  normalizeInternalCallbackUrl,
} from "~/lib/auth-navigation";

export const metadata: Metadata = { title: "Create account" };

export default async function HyphenatedSignUpAliasPage({
  searchParams,
}: {
  searchParams: Promise<{ callbackUrl?: string | string[] }>;
}) {
  const { callbackUrl } = await searchParams;
  redirect(
    buildSignInHref(normalizeInternalCallbackUrl(callbackUrl), {
      mode: "signup",
    }),
  );
}
