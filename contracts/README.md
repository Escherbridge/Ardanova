# contracts/

ArdaNova deploys no smart contracts. Chain logic (asset creation, transfers, settlement) is owned by the AZOA node; the backend reaches it through `Algorand:Provider=Azoa`.

## Contents

- `azoa-upstream/` is a git submodule of the AZOA repository (`https://github.com/JadeZaher/azoa-autonomous-zones-of-action.git`). It is not a build input for any contract. ArdaNova reads shared schemas from it, for example `azoa-upstream/contracts/commercial-primitives.v1.json`, so the API and client stay in step with the node. Run `git submodule update --init contracts/azoa-upstream` to populate it.
- `escrow/`, `exchange/`, `governance/`, `ico/`, `tokens/` are empty placeholders: each `__init__.py` holds a docstring and no code. There is no PyTeal source, no compile step and no deployment. They are kept pending an owner decision to delete them.
