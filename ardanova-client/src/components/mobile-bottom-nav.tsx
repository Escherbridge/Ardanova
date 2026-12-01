"use client";

import { Menu, PenSquare } from "lucide-react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState } from "react";

import {
  NavigationIcon,
  WorkspaceNavigation,
  isCurrentPath,
  primaryNavigationItems,
  type NavigationItem,
  type WorkspaceUser,
} from "~/components/app-sidebar";
import { ArdaNovaWordmark } from "~/components/brand/wordmark";
import { requestCompose } from "~/components/feed/composer/compose-request";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from "~/components/ui/sheet";
import { cn } from "~/lib/utils";

const [homeItem, tasksItem, chatsItem] = primaryNavigationItems as [
  NavigationItem,
  NavigationItem,
  NavigationItem,
];

const targetClassName =
  "flex min-h-12 flex-col items-center justify-center gap-0.5 px-1 text-xs font-semibold transition-colors";

/** Radix skips links when auto-focusing, which lands on Sign out; start on the first primary nav link instead. */
function focusFirstNavigationLink(event: Event) {
  const container = event.currentTarget;
  if (!(container instanceof HTMLElement)) return;
  const target =
    container.querySelector<HTMLElement>(
      'nav[aria-label="Primary workspace navigation"] a[href]',
    ) ?? container.querySelector<HTMLElement>("nav a[href]");
  if (!target) return;
  event.preventDefault();
  target.focus({ preventScroll: true });
}

function BottomNavLink({
  item,
  pathname,
}: {
  item: NavigationItem;
  pathname: string;
}) {
  const active = isCurrentPath(pathname, item.href);
  return (
    <Link
      href={item.href}
      aria-current={active ? "page" : undefined}
      className={cn(
        targetClassName,
        active ? "bg-foreground text-background" : "hover:bg-accent",
      )}
    >
      <NavigationIcon name={item.icon} className="size-5" />
      {item.label}
    </Link>
  );
}

/** Below lg: Home, Tasks, Post, Chats, Menu. Menu opens the full workspace navigation sheet. */
export function MobileBottomNav({
  user,
  authPreview = false,
}: {
  user?: WorkspaceUser | null;
  authPreview?: boolean;
}) {
  const pathname = usePathname();
  const [menuOpen, setMenuOpen] = useState(false);

  return (
    <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
      <nav
        aria-label="Quick navigation"
        className="bg-background fixed inset-x-0 bottom-0 z-30 grid grid-cols-5 border-t-2 pb-[env(safe-area-inset-bottom)] lg:hidden"
      >
        <BottomNavLink item={homeItem} pathname={pathname} />
        <BottomNavLink item={tasksItem} pathname={pathname} />
        <Link
          href="/dashboard#compose"
          onClick={() => requestCompose()}
          className={cn(targetClassName, "hover:bg-accent")}
        >
          <PenSquare className="size-5" aria-hidden="true" />
          Post
        </Link>
        <BottomNavLink item={chatsItem} pathname={pathname} />
        <SheetTrigger asChild>
          <button
            type="button"
            aria-haspopup="dialog"
            className={cn(targetClassName, "hover:bg-accent")}
          >
            <Menu className="size-5" aria-hidden="true" />
            Menu
          </button>
        </SheetTrigger>
      </nav>
      <SheetContent
        side="left"
        onOpenAutoFocus={focusFirstNavigationLink}
        className="bg-sidebar text-sidebar-foreground w-[min(90vw,20rem)] gap-0 border-r-2 p-0 shadow-none sm:max-w-none"
      >
        <SheetHeader className="border-sidebar-border min-h-16 justify-center border-b-2 px-5 py-3 text-left">
          <SheetTitle asChild>
            <Link
              href="/dashboard"
              onClick={() => setMenuOpen(false)}
              className="inline-flex min-h-11 items-center"
              aria-label="ArdaNova home"
            >
              <ArdaNovaWordmark />
            </Link>
          </SheetTitle>
          <SheetDescription className="sr-only">
            ArdaNova workspace navigation
          </SheetDescription>
        </SheetHeader>
        <WorkspaceNavigation
          user={user}
          authPreview={authPreview}
          onNavigate={() => setMenuOpen(false)}
        />
      </SheetContent>
    </Sheet>
  );
}
