# Plan: sign the installer with SignPath

Status: prepared, not started. Releases are still unsigned.

## Why

People downloading `BluetoothAudioManager-Setup.exe` from GitHub get Microsoft Defender SmartScreen warnings in Edge and Windows: "isn't commonly downloaded", "Publisher: Unknown". The installer works; SmartScreen warns about any unsigned file that few people have downloaded.

Signing the installer shows a publisher instead of "Unknown", and SmartScreen then builds trust in the certificate rather than in each file, so new releases keep the trust earlier ones earned. It doesn't remove the warning on day one: trust builds over several weeks of downloads.

## Options considered

| Option | Cost | Why not chosen, or the catch |
| --- | --- | --- |
| **SignPath Foundation** (chosen) | Free for open-source projects | Needs an OSI-approved licence and a public repo built on GitHub Actions. The certificate names the SignPath Foundation as the publisher. Every release is approved by hand on signpath.io. |
| Microsoft Store | Free to publish | Store apps install their own way, which doesn't fit the updater service that updates the app in Program Files. Would mean reworking install and updates. |
| Commercial OV certificate | Yearly fee | Paid, with identity checks. Treated by SmartScreen the same as Microsoft's own service. |
| Azure Artifact Signing (formerly Trusted Signing) | Monthly fee | Individuals only in the US and Canada. |

## Already in the repo

These were added on 2026-11-16 and do nothing until signing is switched on:

- `LICENSE`: MIT, in Dan Cociu's name, with a note that it doesn't cover the Apple, Jabra, Marshall and Sony pictures. The README has a matching **License** section.
- `docs/code-signing-policy.md`: the page SignPath requires, with their statement ("Free code signing provided by SignPath.io, certificate by SignPath Foundation"), what's signed, team roles and a privacy policy.
- `.github/workflows/build.yml`: after **Make the installer**, it uploads the installer as an artifact, submits it with `signpath/github-action-submit-signing-request@v3`, waits up to an hour for approval, copies the signed installer from `signed/` over `release/`, and checks the signature before tagging and releasing. It runs only when the `SIGNPATH_API_TOKEN` secret exists. Without it, the release is made unsigned and the run warns. The workflow also has `actions: read` so SignPath can download the artifact.
- `.signpath/artifact-configurations/setup.xml`: the artifact configuration to paste into SignPath, signing `BluetoothAudioManager-Setup.exe` inside GitHub's zip.
- README: the signing setup under **Build on GitHub**, and Edge's **Keep** → **Keep anyway** steps in the install section.

## Steps to do

1. Settle the risks below, especially the product pictures.
2. Push the files above, as SignPath reviews the public repository.
3. Apply at [signpath.org](https://signpath.org/). Everyone with a role needs multi-factor authentication on GitHub and SignPath.
4. Once accepted, in SignPath: create the project (slug `BluetoothAudioManager`), the signing policy (slug `release-signing`) and the artifact configuration (slug `setup`) from `.signpath/artifact-configurations/setup.xml`. Create an API token for a user allowed to submit signing requests.
5. In GitHub, **Settings → Secrets and variables → Actions**: add the secret `SIGNPATH_API_TOKEN` and the variable `SIGNPATH_ORGANIZATION_ID`. If any slug differs from the defaults above, also add `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG` or `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG`.
6. The repository only allows actions from GitHub and verified creators. If GitHub refuses the SignPath action, allow `signpath/github-action-submit-signing-request` in **Settings → Actions → General**.
7. Run **Build**, approve the signing request on signpath.io, and check the release's installer shows a publisher in its **Properties → Digital Signatures**.
8. Update the README's install section once SmartScreen stops warning.

## Risks to settle first

- **Product pictures.** The Apple, Marshall, Jabra and Sony pictures are for private use only. SignPath may refuse to sign a release that contains them, and publishing them in a signed public release is a legal risk. Replacing them with own drawings or generic pictures avoids both.
- **Jabra's SDK.** The app ships Jabra's closed-source SDK packages. Check whether SignPath's conditions allow closed-source components.
- **Privacy policy.** It says the only network traffic is the updater checking GitHub. Check whether Jabra's SDK sends anything itself, and add it to `docs/code-signing-policy.md` if so.
- **`UPDATE_TOKEN`.** The updater has this token built in, from when the repository was private, so anyone can extract it from a public installer. Now that the repository is public, the updater can probably read releases without a token: consider removing it.
- **The action's version.** `@v3` follows SignPath's docs. Check the action's current major version and inputs before the first run.

## Sources

- [SignPath GitHub integration](https://docs.signpath.io/trusted-build-systems/github)
- [SignPath Foundation terms](https://signpath.org/terms)
- [SignPath for open source](https://about.signpath.io/product/open-source)
- [Microsoft: code signing options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Azure Artifact Signing quickstart](https://learn.microsoft.com/azure/artifact-signing/quickstart)
