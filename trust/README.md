# The publisher record

This folder holds the public record that RDCore's add-in is signed under. HexIDE issued it, and HexIDE's packer copies it into every package. Everything here is public. The private key that signs a package is in the repository's `release` environment only.

| File | What it is |
|---|---|
| `publisher.json`, `publisher.sig` | RDCore's publisher record, which names its public key, and the signature of HexIDE's intermediate on it |
| `intermediate.json`, `intermediate.sig` | HexIDE's intermediate, and the signature of HexIDE's root on it |
| `hexide-root.pub` | HexIDE's public root key |

The signatures cover the exact bytes of the two `.json` files, so copy the files and never edit them.

## Replacing the publisher key

HexIDE issues a new record for the new key. These change together, in one pull request:

1. **The four record files here:** the ones of the new record, from [HexIDE.Publishers](https://github.com/hexide-io/HexIDE.Publishers/tree/main/publishers).
2. **`hexide-root.pub`:** the root the new record was issued under. Its fingerprint is the one HexIDE's [TRUST.md](https://github.com/hexide-io/HexIDE/blob/main/TRUST.md) publishes.
3. **`HEXIDE_PACKER_COMMIT`** in `.github/workflows/release.yml`: when the root changes, a commit of HexIDE that trusts the new root.
4. **`README.md` and `README.fr.md`:** only the new key's fingerprint, under "The publisher's signature", and the lowest version of HexIDE the add-in runs on, when the root changes.
5. **`tools/dependencies.json`:** when the root changes, a commit of HexIDE that trusts the new root. The lowest version of HexIDE in the package's manifest is the version of HexIDE.Core at that commit.

The new private key goes into the `release` environment's `HEXIDE_FIRSTPARTY_KEY` secret before the release is tagged. The packer refuses a key that `publisher.json` does not name, so a release whose key and record don't match stops before anything is published.
