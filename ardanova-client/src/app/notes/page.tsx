import Link from "next/link";

import { FeedCard } from "~/components/feed/feed-card";
import { Button } from "~/components/ui/button";
import { noteCard } from "~/lib/feed/list-cards";
import { JsonLd } from "~/components/brand/json-ld";
import { NotesShell } from "~/components/brand/notes-shell";
import { SimulationNotice } from "~/components/brand/simulation-notice";
import { WorkspaceFunnelGate } from "~/components/brand/WorkspaceFunnelGate";
import { publicPageMetadata } from "~/lib/page-metadata";
import { NOTES_DESCRIPTION } from "~/lib/public-copy";
import { breadcrumbList, itemList } from "~/lib/schema";
import { noteCanonical, notes } from "~/lib/writing";

export const metadata = publicPageMetadata({
  path: "/notes",
  title: "Notes",
  description: NOTES_DESCRIPTION,
});

export default function NotesIndexPage() {
  return (
    <>
      <JsonLd
        data={breadcrumbList([
          { name: "Home", path: "/" },
          { name: "Notes", path: "/notes" },
        ])}
      />
      <JsonLd
        data={itemList(
          "Notes",
          notes.map((note) => noteCanonical(note.slug)),
        )}
      />
      <NotesShell
        kicker="Essays · Ownership, Solutionary Thinking & Social Ecology"
        title="Notes on building, owning, and stewarding together."
        trail={[
          { href: "/", label: "Home" },
          { href: "/notes", label: "Notes" },
        ]}
      >
        <p className="text-lg leading-relaxed">
          Essays on what happens when communities stop scrolling past problems
          and start building shared responses: organizing guilds around social
          ecology instead of extraction, keeping democratic voice apart from
          money contributed, and sharing in what a project creates without
          turning participants into tracked data.
        </p>

        <div role="list" className="flex flex-col pt-2">
          {notes.map((note) => (
            <div role="listitem" key={note.slug}>
              <FeedCard
                card={noteCard({
                  slug: note.slug,
                  title: note.title,
                  description: note.description,
                  publishedAt: note.publishedAt,
                  author: "Escherbridge",
                })}
                listing={{
                  authorHref: null,
                  titleHref: `/notes/${note.slug}`,
                  action: (
                    <Button asChild size="sm" variant="outline">
                      <Link href={`/notes/${note.slug}`} data-primary-action="">
                        Read note
                      </Link>
                    </Button>
                  ),
                }}
              />
            </div>
          ))}
        </div>

        <WorkspaceFunnelGate surface="notes-index" />

        <SimulationNotice includeAzoa includeLegalAdvice />

        <p className="text-muted-foreground text-sm">
          <Link className="underline underline-offset-4" href="/patterns">
            Pattern library
          </Link>
          {" · "}
          <Link className="underline underline-offset-4" href="/news">
            News
          </Link>
          {" · "}
          <Link className="underline underline-offset-4" href="/feed.xml">
            RSS feed
          </Link>
        </p>
      </NotesShell>
    </>
  );
}
