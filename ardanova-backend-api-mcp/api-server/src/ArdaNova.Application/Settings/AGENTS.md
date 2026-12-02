---
type: reference
---

# Settings

## Directory (`DirectoryOptions`, `Directory:HiddenAccountIdPrefixes`)

A list of account-id prefixes (default empty). Read once into a singleton (`DependencyInjection.AddApplication`), with entries
under 3 characters dropped and counted in one startup warning: an empty or one-letter prefix would hide most of the platform.
It only ever hides. It is honoured in exactly three places and nowhere else:

1. **Member directory read**: `UserService.GetAllAsync / GetPagedAsync / SearchAsync` filter by `DirectoryOptions.VisibleTo`.
   `GetByIdAsync` is untouched (the account's own view, and profile links).
2. **Feed projector**: `FeedProjectorCycle.EvaluateSubject` judges a hidden account's MEMBER row as an incomplete sign-up, so no
   "joined" card is drawn and a stored one is retracted (immediately in the cycle window, otherwise by the 5-minute subject sweep).
3. **Feed read**: `FeedService.Readable` drops cards whose `authorId` is hidden unless the viewer IS that author. In the shared
   candidate query, so paging, the new-since pill and scoped feeds all agree.

`VisibleTo` builds `NOT (id LIKE 'qa-%' OR ...) [OR id = viewer]` from constants (the viewer rides as a parameter, keeping one
cached query shape). Ops steps live in `conductor/RUNBOOK.md` §Hide QA fixture accounts.
