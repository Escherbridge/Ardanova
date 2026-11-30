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

Open: read tools still take a user id (`notification_get_*`, `activity_get_by_user_id`,
`wallet_get_*`, `membership_credential_get_by_user`, `user_get_by_email`). They
disclose another user's data to any stdio caller; scope or remove them with the
same principal work.
