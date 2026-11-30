# Algorand provider boundary

`Algorand:Provider` is an allow-listed runtime choice: `Simulated`, `Azoa`, or
`Legacy`. `Simulated` is an in-process, deterministic no-chain implementation.
`Legacy` is quarantined (see below). `Azoa` does not claim the address-based credential lifecycle it
cannot implement; capability checks keep those flows distinct.

## Legacy provider quarantine

`AlgorandService` (`Legacy`) never had a working signer: its old `SignTransaction`
prepended `"TX"` to a JSON blob and never touched the key, so algod would have rejected
every transaction. It is quarantined, not deleted (deletion is an owner decision).

- Value operations (`MintSoulboundASAAsync`, `BurnASAAsync`, `CreateFungibleASAAsync`,
  `TransferASAAsync`, `ClawbackASAAsync`) return `AlgorandService.DirectSignerNotImplementedMessage`
  and touch no network, so nothing is recorded as settled.
- Read-only queries (`GetASAInfoAsync`, `VerifyOwnershipAsync`, `GetASABalanceAsync`) and
  `BuildARC19MetadataAsync` still work; all callers reach them only through `IAlgorandService`
  when `Algorand:Provider=Legacy` is selected (dev/test only).
- Production refuses `Legacy` at startup (`DependencyInjection.ValidateAlgorandProvider`) with
  no override: the break-glass flag and `PlatformMnemonic` setting were removed.
- Economy mode: `Legacy` registers `IsNoChain=true`, so it can never resolve to `live`
  (`EconomyModeResolution.IsNoChain`). `Azoa` and `Simulated` are unchanged.
