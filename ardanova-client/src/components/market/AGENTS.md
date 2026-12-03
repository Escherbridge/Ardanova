---
type: reference
---

# components/market: the token market view and Home's Feed | Market switch

Server side: `ArdaNova.Application/Market/AGENTS.md` (every field's source, visibility, paging). Proxy: `src/server/api/routers/market.ts`
(`market.getPage`, `market.economy`). Contract: `src/lib/contracts/market-contract.ts`.

| File                   | Role                                                                                                                                                                        |
| ---------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `market-view.tsx`      | `MarketView`: economy note, toolbar, cards, loading / error (retry) / filtered-empty / "No market data yet"                                                                 |
| `market-card.tsx`      | One project as the shared `FeedCard` (compact): stage badge, funding mark, categories; holders, supply, latest, offer and your quote as facts                               |
| (toolbar)              | `MarketView` uses the shared `FeedListToolbar`: search, category, stage, sort in the URL (`mq mcategory mstage msort`), one "Clear all"; cursor paging via `FeedListFooter` |
| `market-movers.tsx`    | Home rail in market mode; built from the same query as the table's default view                                                                                             |
| `home-mode.tsx`        | `HomeModeSwitch` (tablist) and `useHomeMode` (URL state, remembered choice, scroll per mode, prefetch)                                                                      |
| `market-sparkline.tsx` | Funding marks as a step line, only with two or more recorded marks                                                                                                          |
| `economy-note.tsx`     | "Practice economy" / "Test network" / "Live economy" beside the numbers, from `/health`                                                                                     |
| `use-market-pages.ts`  | `marketInput` + `useMarketPages`: one cache key shared by table, rail and prefetch                                                                                          |

## Honesty rules

- A missing figure reads "Unavailable" or "No target", never 0 and never a dash. Price, volume and change have no source until
  trades settle (swap execution is refused), so they are null and the table says so once, in one line.
- Only the viewer's own sale-back quote is ever sent, shown as "Your last quote"; another member's is private and never reaches this view. The
  "Offer" line is the project's declared raise price (ask over sponsor units), a setting, not a trade.
- Fewer than 3 holders: the count shows, amounts do not ("Withheld"), so a one- or two-person token cannot reveal who holds what.
- No wording about returns, gains or value. Funding change is "+N points in 7 d" (marks reached), not a performance figure.
- Holders is a count. The API sends no identity and this view never asks for one.

## The switch

- State is the URL: `?mode=feed|market` via `history.pushState` (Next syncs it into `useSearchParams`, per its History API guide), so
  reload, share and the back button all work. A `useSyncExternalStore` over `location.search` keeps the hook in step; server and first
  client render are "feed" so hydration matches.
- localStorage (`ardanova.home.mode`, try/catch) only applies when the URL names no mode; the URL always wins.
- Feed stays mounted and is `hidden` in market mode; the market mounts on first visit and then stays. Nothing refetches or
  loses state on a switch, and the column keeps its width, so nothing jumps. Scroll position is tracked per mode and restored in a
  layout effect before paint.
- Hover or focus on the inactive tab prefetches the market's first page (`prefetchInfinite`, 30 s fresh).
- Keyboard: `handleTabListKeyDown` (arrows, Home, End; focus follows selection).

## Not verified

The sticky header offset (`top-[4.25rem]`) assumes the 4rem top bar; with the top bar's optional banner showing it would sit under
it. Not checked in a browser.
