---
type: reference
---

# app/events

- **List** (`page.tsx`): every event title links to its own page (`feedRoutes.event`). Register / Unregister stay on the
  list for a quick RSVP.
- **Detail** (`[id]/page.tsx`): title, kicker (type), state badge (Scheduled / Live / Ended, `lib/events/event-state.ts`,
  shared with the list), when, where, attendee count, host, description, the RSVP, and "Share to feed". `[id]` accepts
  the event id or its slug (`event.getById` falls back to the slug).
- **Visibility is the existing read's.** The page calls `event.getById` and shows what it returns; it does not widen it. A
  read that fails (including an event this reader may not see) is a retryable "Event didn't load", never the raw error.
- **RSVP** uses `event.register` / `event.unregister`. No RSVP once the event is over, none for its own organizer, "Event
  is full" when `maxAttendees` is reached and the reader is not registered. Signed-out readers get "Sign in to register"
  with a return to this page.
- **Attendee count** is the `event.getAttendees` list without cancelled entries. The join link (`meetingUrl`) is shown
  only to someone registered and to the organizer.
- **Share to feed** is offered to the organizer only (the server also lets project and guild members share; this page does
  not know that membership, so it errs toward showing nothing). `feed.publish` states who can see the card afterwards.
- **Create** (`create/page.tsx`) carries the "Post to the feed" checkbox (default on) and lands on the new event's page.

## Event times

An event is one **instant** (UTC `startDate`/`endDate`) plus the organiser's IANA zone as a label (`timezone`). The create form defaults the zone to the organiser's browser zone; `event.create` turns the typed wall clock plus that zone into the instant with `wallTimeToInstant` (`lib/events/event-time.ts`), never with the server process zone (the old `new Date("2027-03-10T10:00")` read the wall time in whatever zone the Next server ran in, and the "UTC" default meant most organisers meant something else). Viewers see the instant in their own zone with the zone named (`formatEventRange`, `viewerZoneName`); the stored label is not printed as if it described the viewer's clock. The .NET side stores the instant as sent and returns it with a `Z` (`EventTimeFlowTests`); it does no zone work. Date-only fields elsewhere (opportunity deadline, milestone and task due dates) are stored as UTC midnight; show them with `timeZone: "UTC"` or members west of UTC read the previous day.

- The join link follows the server's rule (organiser, co-hosts, registered attendees). Registering or unregistering invalidates `event.getById` as well, because the server blanks the link in the read made before registering.
