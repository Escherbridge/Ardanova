import type { Metadata } from "next";

import { HomeAreaCard } from "~/components/geo/home-area-card";
import { ProfileDataCard } from "~/components/profile/profile-data-card";
import { ProfileEditor } from "~/components/profile/profile-editor";

export const metadata: Metadata = { title: "Profile settings" };

export default function ProfileSettingsPage() {
  return (
    <div className="container mx-auto max-w-3xl space-y-8 py-8">
      <div className="border-border space-y-2 border-b-2 pb-6">
        <h1 className="font-mono text-2xl font-bold tracking-tight uppercase">
          Profile
        </h1>
        <p className="text-muted-foreground text-sm">
          How other members see you. Identity verification is a separate step
          under Verification.
        </p>
      </div>
      <ProfileEditor />
      <HomeAreaCard />
      <ProfileDataCard />
    </div>
  );
}
