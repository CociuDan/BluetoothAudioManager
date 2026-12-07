# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## What is signed

Only `BluetoothAudioManager-Setup.exe`, the installer attached to each release on this repository's **Releases** page. It's built from this repository's code by the **Build** workflow in `.github/workflows/build.yml`, on a GitHub-hosted machine, and signed during that same run. Nothing built anywhere else is signed.

## Team roles

- Committers and reviewers: [Dan Cociu](https://github.com/CociuDan)
- Approvers: [Dan Cociu](https://github.com/CociuDan)

Every release has to be approved in SignPath by an approver before it's signed. Everyone with these roles uses multi-factor authentication for GitHub and SignPath.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it, with this one exception:

- The installed updater service asks GitHub's API for this repository's latest release when it starts and every 4 hours, unless **Check for updates automatically** is turned off, and downloads the installer from GitHub when a newer version is out. These requests carry no personal information. GitHub's own [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) applies to them.

Bluetooth broadcasts from nearby headphones are only read, on the PC, and never sent anywhere.
