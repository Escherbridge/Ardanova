# Geospatial plane

Projects, tasks, opportunities, guilds and events can be on-site, so each carries a **work mode** (`WorkMode`: REMOTE, ON_SITE, HYBRID) and, for on-site and hybrid, a **place**. Events keep their existing format fields (`isOnline` + `location`); their mode is derived (online only = REMOTE, online plus a place = HYBRID, otherwise ON_SITE) and only `placeId` is new.

## One writer, one shape

- `Place` (table) is the shared shape: label, latitude, longitude, locality, region, country, countryCode, optional `serviceRadiusKm` (0-100), `isApproximate`, `source`. Hosts reference it by `placeId` (no foreign key, indexed). **`PlaceCatalog` is the only code that writes or reads Place rows**; entity services take it as an optional trailing constructor parameter (null in hand-built test services = modes are taken as given, no place is stored).
- `PlaceCatalog.ChooseAsync` is the single rule: REMOTE keeps no place; ON_SITE/HYBRID must have one; a new place replaces the old (the old row is left behind, it is a few bytes). Writing a place on remote work makes it ON_SITE.
- Legacy rows (`Opportunity.isRemote`, free-text `location`) are untouched: `workMode` defaults to REMOTE and no place. `Opportunity.isRemote` follows the mode whenever a caller names a mode or a place; older callers that only send `isRemote` keep working.

## Near queries

`GeoQuery(lat, lng, radiusKm, includeRemote, workMode)` is resolved by `PlaceCatalog.ResolveAsync` into a **subquery over Place** (bounding box on the (latitude, longitude) index, then haversine in `PlaceFilters.Within`, plain `Math.*` that Npgsql translates; no PostGIS). No id list is ever materialised: `GeoFilter.Where` builds `(REMOTE and includeRemote) or EXISTS (near place with id = entity.placeId)`, narrowed by `workMode`, and the paged entity query bounds the result. A place's own service radius widens its reach, so the box is padded by the 100 km service-radius cap. Radius is validated to 0-500 km (anything larger is refused, not clamped). Search endpoints take `lat`, `lng`, `radiusKm`, `includeRemote`, `workMode` on `opportunities/search`, `projects/search`, `tasks/search`. Each host owns its Place row; replacing a place or going remote deletes the old row (deleting the host itself leaves its row behind: deferred).

## Members: coarse only

A member's home area is written only by `MemberAreaService`, through `PlaceCatalog.CreateMemberAreaAsync`: the point is snapped to the centre of a 0.04 degree cell (about 4.4 km, `GeoMath.SnapToMemberCell`), the label is rebuilt from locality, region and country (a street never survives), no service radius is kept, `isApproximate` is true. Nothing precise is stored, so nothing precise can be returned. `User.travelRadiusKm` is 0-500. `UserDto` does not carry the place; the member reads their own area at `GET/PUT /api/places/me/area`. People search by area is not built (see the PR notes).

## Place search (geocoding)

`PlaceSearchService` fronts an `IGeocoder`. The default is OpenStreetMap **Nominatim** (`Infrastructure/Geo/NominatimGeocoder`), called from the server only, over HTTPS to `https://nominatim.openstreetmap.org/` (override with `Geocoding:BaseUrl`). Its usage policy and how we meet it:

- At most **1 request/second** in total: the service serialises calls and waits `MinimumGap` (1.1 s) between them, process-wide (singleton). A caller that would wait more than 4 s gets "busy" (503).
- A **valid identifying User-Agent**: `ardanova-place-search/1.0` (generic; no personal data, no contact address).
- **Results are cached** for 24 h by normalised text (max 2000 entries) so repeated text never reaches the provider.
- **No autocomplete**: the client searches on submit, not per keystroke. Text is 3-120 characters.
- Only the text the user typed is in the query string (`q`, plus format/limit constants). No member, session or request data.
- Attribution ("Data (c) OpenStreetMap contributors") is returned with every result and shown by the picker.

To swap provider (Photon, Pelias, Mapbox, ...), implement `IGeocoder` and register it instead of calling `AddGeocoding`; `PlaceSearchService` (throttle, cache, bounds) stays. A paid provider can lower `MinimumGap`. Bulk or batch geocoding is out of policy for the public Nominatim instance; if volume grows, self-host Nominatim or move to a hosted provider before it does.
