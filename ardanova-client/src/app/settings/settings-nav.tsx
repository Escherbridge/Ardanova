"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

import { cn } from "~/lib/utils";

const sections = [
  { href: "/settings/profile", label: "Profile" },
  { href: "/settings/verification", label: "Verification" },
  { href: "/settings/payouts", label: "Payouts" },
  { href: "/settings/notifications", label: "Notifications" },
  { href: "/settings/agent-access", label: "Agent Access" },
] as const;

/** Tabs across the settings sections. */
export function SettingsNav() {
  const pathname = usePathname();
  return (
    <nav
      aria-label="Settings sections"
      className="container mx-auto max-w-3xl pt-6"
    >
      <ul className="border-border flex flex-wrap gap-2 border-b-2">
        {sections.map((section) => {
          const current =
            pathname === section.href ||
            pathname.startsWith(`${section.href}/`);
          return (
            <li key={section.href}>
              <Link
                href={section.href}
                aria-current={current ? "page" : undefined}
                className={cn(
                  "-mb-[2px] inline-flex min-h-11 items-center border-b-2 px-3 font-mono text-sm uppercase",
                  current
                    ? "border-primary text-foreground"
                    : "text-muted-foreground hover:text-foreground border-transparent",
                )}
              >
                {section.label}
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
