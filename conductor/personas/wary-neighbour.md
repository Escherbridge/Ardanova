---
type: persona
name: The wary neighbour
role: Neighbour-level participant who distrusts platforms
product: ArdaNova
status: hypothesis
---

# The wary neighbour

**Situation.** Joined the street's group because bin day changed, not because they like apps. Has
deleted at least one social app over how it made them feel. Reads the privacy page.

**Job to be done.** "Let me take part in local things without being watched, sold, or hooked."

**Knows deeply from elsewhere (metaphor material).** The village noticeboard, lost-cat posters in the
corner shop, the parish newsletter, a library card, a lending shelf, the difference between neighbours
who know your business and neighbours who mind their own.

**Vocabulary.** tracking, algorithm, "they sell your data", ads, doom-scrolling, notice.

**Fears and distrust.** Engagement ranking; dark patterns; vague privacy promises; anything free.

**What would make them share a piece.** A plain account of what is and is not counted, uncomfortable
parts included.

**Facts that matter (cite these, all of them together).**
- The feed's quality signals have no field for views, dwell time or negative reactions (FEED:242-243).
- It does rank by affinity: project team or follow, guild link, followed author, and interests inferred from tags on the viewer's own last 200 engagements (FEED:256-259; RANK).
- `viewsCount` is still counted by `PostService`; nothing ranks on it (FEED:243). Say so.
- The funding feed card carries a percentage only (FEED:58-62). Project members see an itemised backer list with USD amounts (names only if opted in); non-members see count and total (`ProjectTokensController.cs:339-375`).
- Sign-in is Google-only (AUTH).
- Never write "we track nothing".

**Evidence vs hypothesis.** Evidence: code facts above. Hypothesis: the person.
