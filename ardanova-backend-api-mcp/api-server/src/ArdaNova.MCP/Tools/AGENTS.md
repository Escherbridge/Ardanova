# MCP tool boundaries

The stdio MCP host currently has no trusted end-user principal. Tools in this
directory may expose non-sensitive discovery operations, but must not accept a
caller-supplied user ID as authorization or invoke value-, role-, credential-,
or governance-changing services directly.

Escrow mutation tools were removed because they bypassed the actor and funder
checks enforced by the HTTP API. Reintroduce them only after the transport
provides a verified principal and the tool layer shares the HTTP authorization
policy rather than duplicating it.

Membership credential lifecycle, vote-delegation, and referral reward-claim
tools are removed for the same reason. Grant reasons, delegator identities, and
reward amounts supplied by an MCP caller are data, not authority; reward
derivation and beneficiary binding must also be server-owned, atomic, and
idempotent.

## Identity-carrying mutations are removed (G-14)

`activity_create`, `notification_create`, `notification_mark_read`,
`notification_mark_all_read`, `streak_record_activity`, `streak_reset` and
`referral_complete` were removed. Each acted on a caller-supplied user or record
id (or, for `referral_complete`, on no authorisation at all), so any stdio
caller could write as any user. The surface is discovery-only: every tool name
is `*_get_*` or `*_check`.

`ArdaNova.MCP.Tests/McpToolAuthorityTests.cs` drives the real tool registration
over an in-memory MCP client and fails if a non-read tool appears or a
non-read tool exposes an identity parameter. A new mutating tool needs a
verified principal from the transport first, with the acting identity taken
from it and never from an argument.

## Read surface (27 tools, all `ReadOnly = true`)

`McpToolAuthorityTests.AllowedTools` is the exact allow-list; adding a tool is a
reviewed edit there. Registration lives once in `McpServerRegistration.cs`,
called by `Program.cs` and the tests.

Removed as personal-data disclosure: `user_get_by_email`,
`notification_get_by_user_id`, `notification_get_unread` (message bodies),
`wallet_get_by_user_id`, `wallet_get_primary` (no documented read use).
Redacted: `user_get_by_id` / `user_get_paged` return `UserPublicProfileDto`
(id, name, image, bio, userType, level, totalXP, verificationLevel, createdAt:
what the public profile page renders; no email, phone, role, emailVerified,
trustScore). `user_get_paged` clamps `pageSize` to 50 server-side.
`notification_get_summary` stays (counts only).

Also removed (closeout): `notification_get_by_id` (title, message, data, action
URL for any id), `wallet_get_by_id` and `wallet_get_by_address` (address plus
owner user id maps a public address to a platform user; `WalletTools` deleted).
Guild tools return `GuildPublicDto` (id, name, slug, description, logo,
specialties, isVerified, rating, projectsCount, createdAt, ownerId: what
`app/guilds/[slug]` renders; no email, phone, address, website, portfolio) and
`guild_get_paged` clamps `pageSize` to 50.

Open (planned `security-track-closeout`): `membership_credential_get_by_user` /
`_check` (scope to a verified principal), `referral_get_by_referrer` (drop code
and equity fields), `activity_get_by_user_id` (redact Metadata),
`project_get_by_user`.
