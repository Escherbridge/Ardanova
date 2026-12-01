# Market: the platform-wide token read

`GET /api/market/projects` (`MarketController`, `MarketService`). One row per `ProjectTokenConfig` on a project the viewer may see.
Client: `ardanova-client/src/components/market/AGENTS.md`.

## Visibility

`MarketService` starts from `ProjectQueryFilters.VisibleTo(new ProjectViewer(viewerId, isAdmin))`, the projects list's own predicate
(a DRAFT is private to its creator, members and admins), and only then joins the token (`from project in projects from config in
project.ProjectTokenConfigs`). Filters (category, stage, search) are added after it, so none can widen the set. The controller sits
behind the service key like the feed: signed out is anonymous; the viewer is the verified actor, never a query value. Activity counts
read posts through `PostVisibilityPolicy.VisibleTo(viewerId)`.

Small groups: a token with fewer than `DisclosureFloor` (3) holders returns `amountsWithheld` and no raised, percent, mark,
allocated or remaining figure (the funding sort key is -1 for it); the count stays.

Never returned: any user id, name or balance. `holders` is `COUNT(DISTINCT userId)` over balances above zero.

## Field sources

| Field                              | Source                                                                                                                                                                  |
| ---------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| project id, name, slug, categories | `Project.id/title/slug/categories`                                                                                                                                      |
| stage                              | `Project.status`                                                                                                                                                        |
| token symbol, name, status, gate   | `ProjectTokenConfig.unitName/assetName/status/gateStatus`                                                                                                               |
| total, allocated, remaining        | `totalSupply`; contributor+investor+founder; total less allocated less `burnedSupply` (the team tab's own "available")                                                  |
| raised, target                     | `fundingRaised`, `fundingGoal` read through `ProjectFundingLedger.TryRead` (US dollars)                                                                                 |
| percent                            | SQL `fundingRaised * 100 / fundingGoal` (null with no goal); also the funding sort key                                                                                  |
| last mark                          | `FeedProjectionRules.HighestFundingThreshold` (25/50/75/100); its time is the matching FUNDING_PROGRESS card                                                            |
| mark change 7 d, mark history      | FUNDING_PROGRESS cards (`sourceId` `{configId}:{mark}`); change is null until the config is 7 days old                                                                  |
| holders                            | `TokenBalance`, distinct users with balance > 0                                                                                                                         |
| last event, 24 h / 7 d counts      | `Post` envelopes of type PROJECT_LAUNCHED, PROJECT_UPDATE, MILESTONE, FUNDING_PROGRESS                                                                                  |
| your quote                         | the VIEWER'S OWN newest `PayoutSaleQuote` (`userId == viewerId`) per config, per unit; anonymous viewers get none. Never another member's: a quote is a private request |
| offer per unit                     | `fundingGoal` (USD) over `investorPartitionSupply`, the primary raise's declared price (`ProjectRaiseOffering`); a project setting, no member involved                  |
| price, volume, change              | always null: swap execution is refused (`SwapService.SwapNotAvailable`), so there is no trade ledger                                                                    |

## Paging and cost

Keyset on `(sort key desc, config id desc)`; keys: activity (`lastEventAt ?? config.createdAt`), funding percent (-1 = no ask,
last), holders, newest (`config.createdAt`). The cursor (`MarketCursor`) is bound to its sort. Limit 1..50, default 25. The page is
one query with correlated aggregates for the sort keys; per-page facts (counts, latest event, marks, quotes) are four grouped
queries over the page's ids, never one per row. Uses existing indexes (`Post(projectId, createdAt)`, `TokenBalance` unique key). No
migration. A `PayoutSaleQuote(projectTokenConfigId, createdAt)` index would help if quotes pile up; it needs a migration, so it is
deferred.
