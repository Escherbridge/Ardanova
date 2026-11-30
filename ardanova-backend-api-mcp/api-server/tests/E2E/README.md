# ArdaNova <-> AZOA golden-path E2E

A live, cross-process test that drives the real ArdaNova transports against a real AZOA node over HTTP.

- Test: [`../ArdaNova.Application.Tests/E2E/AzoaGoldenPathE2ETests.cs`](../ArdaNova.Application.Tests/E2E/AzoaGoldenPathE2ETests.cs)
- Runner: [`../run-azoa-e2e.ps1`](../run-azoa-e2e.ps1)

## What it proves

1. **Tenant-custodial provisioning**: `PUT /api/tenant/custodial-accounts/{subject}` with the custody key (through `AzoaCustodialAccountGateway.EnsureAsync`) returns a concrete account user id. ArdaNova has no self-registration path; this is the only product path.
2. **Exactly-once allocation**: an `IssueUnits` allocation (value key) from a named reserve partition, delivered twice under one `Idempotency-Key`: the first is `replayed == false`; the second is `replayed == true` with the same `operationId`. (`Mint` is refused for tenant keys.)

## Skipped vs run

The test uses `[E2EFact]`, which makes xUnit report it as **Skipped** (with the reason) unless `AZOA_E2E=1`. A plain `dotnet test` therefore shows it under Skipped, never Passed.

Once `AZOA_E2E=1`, nothing is skipped: a missing variable below, or an unreachable node, **fails** the test.

| Variable                   | Meaning                                                                     |
| -------------------------- | --------------------------------------------------------------------------- |
| `AZOA_E2E`                 | `1` opts in                                                                 |
| `AZOA_E2E_API_KEY`         | value key (`nft:mint`, `token:create:sign`)                                 |
| `AZOA_E2E_CUSTODY_API_KEY` | custody key (`tenant:provision`, `wallet:manage`, `kyc:read`, `kyc:submit`) |
| `AZOA_E2E_ASSET_ID`        | reserve asset the units are drawn from                                      |
| `AZOA_E2E_PARTITION`       | reserve partition; default `rewards`                                        |
| `AZOA_E2E_BASE_URL`        | node URL; default `http://localhost:5000`                                   |

Both keys are issued by the node operator for a tenant on a test node. Never point this at a live economy.

## Running

Prerequisites: .NET SDK, SurrealDB at `http://127.0.0.1:8000` (AZOA persists to it), and an oasis-sleek checkout (`Blockchain:Mode = Simulated` in its Development config).

```powershell
# from api-server/tests
$env:AZOA_E2E_API_KEY = "<value key>"
$env:AZOA_E2E_CUSTODY_API_KEY = "<custody key>"
$env:AZOA_E2E_ASSET_ID = "<reserve asset id>"
pwsh ./run-azoa-e2e.ps1              # starts the node if nothing answers, stops only what it started
pwsh ./run-azoa-e2e.ps1 -NoStartAzoa # reuse a running node
```

Manual: set the variables above plus `AZOA_E2E=1`, then `dotnet test <sln> --filter "Category=E2E"`. Exclude it with `--filter "Category!=E2E"`.

A failed assertion on a live run is a real contract regression.
