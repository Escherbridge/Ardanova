---
type: UX Pass Verdict
pass: "02-full-app-azoa"
phase: A
timestamp: "2026-12-02"
status: DRAFT (no fix lane, no adversarial review yet)
verdict: CHANGES_REQUESTED
---

# Verdict (draft): pass 02 Phase A

**CHANGES_REQUESTED.** Phase A exit checks:

| Check | Result |
|---|---|
| Gold >= 0.8 on present features | FAIL 4 of 7 = 0.57 (2 more FEATURE_ABSENT, excluded) |
| Zero new HIGH | FAIL 4 (T1 uploads, T2 vote dead end, T3 hidden role, T4 portfolio overflow and operator codes) |
| Probe coverage of 79 existing routes >= 0.95 | PASS 1.00 |
| Zero 5xx | FAIL 1 (`/api/ready` 503) |
| Zero auth leaks | PASS 0 |

Friction per journey 3.62 over 39 runs; browser coverage 42 of 64 pages.

## Recommended order for the fix pass

1. T3 and T2 (a recruiter's and a new member's first real jobs end silently).
2. T1 (configure storage, then fixed fallback text) and T6/T7 (wizard blockers).
3. T4 and T8/T9 (money honesty on the 375px first screen).
4. T5 feed-uniformity extraction, with T14 and T16 landing in the shared card (owner priority).
5. T10/T11 together (server page per route: `notFound()` plus `generateMetadata`), then T12, T13, T15, T17, T18.

## Before the verdict is final

- Fix lane with its own commits, then one test/lint/typecheck sweep at the end.
- Adversarial review in a separate context (`/code-review` high; `oh-my-claudecode:critic` on the T5 extraction design).
- Re-observe T1 to T4 and T6 to T9 with the same personas (fixture `uxqa-p2 Tool Hall` is published; republish not needed).
- Phase B stays gated until the node reports live testnet, the reserve is funded, ARDA genesis exists, custody mode is on, PR 111 is merged and adapter gaps G1 to G7 ship.

This verdict has not been reviewed by a second context; treat it as a draft.
