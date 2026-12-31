# Finesse 26.12.1 for Windows

Looking for the installer? [Download the official release](https://github.com/DontDoMuch/Finesse/releases/latest) or [read the installation guide](../README.md). The instructions below are for maintainers.

This directory contains the .NET Framework installer for the Go 1, Go S Z1 Extreme, Go 2 Z2, and Go 2 Z2 Extreme. It is built separately from the .NET 10 host in Source. Keep Secure Boot and antivirus enabled. On modified profiles, Finesse first looks for a staged package, then checks saved successful staging catalogs for the exact template, a valid signature, current trust in both machine stores and more than 30 days of validity. A new local signer requires consent and remains in Trusted Root and Trusted Publishers after successful staging. The native Go 2 Z2 uses the original AMD catalog.

### Local certificate maintenance

Run `./Universal/Manage-CatalogTrust.ps1 | Format-List` from PowerShell 7.4 or later for a read-only inventory. Published, Prepared and Backups count matching catalog files, including duplicate staging copies. A reference protects the certificate even if its backup has no usable receipt. These counts do not certify that a backup is restorable.

Only successful new local signers with a machine ownership record can be reviewed for removal. Unknown owners, private keys, incomplete store pairs, pending work and known dependencies block removal. Close Finesse and wait for Windows driver operations to finish. Review other users, relocated backups and offline archives manually. If any might depend on the certificate, retain it. The tool does not search external archives.

For an unreferenced entry marked Review, use elevated 64-bit PowerShell as the same user. Supply its full certificate SHA-256 digest to `-RemoveDigest` with `-ExternalBackupsReviewed -WhatIf`. Omitting `-WhatIf` requests interactive approval and a second scan. Never delete certificates by display name. The installer never runs this maintenance tool automatically.

Restore checks the original receipt first. Two locally signed catalogs can represent the same current device template. Finesse verifies both against the embedded template and Windows trust and checks the driver payload before using the already staged package. This does not rewrite the saved backup or extend expired trust.

## Maintainer workflow

Run Universal/build.ps1 with PowerShell 7.4+ and VS 2022 or newer MSBuild on Windows. The tests run in an isolated workspace. The universal-26121 workflow checks two source trees, compares both unsigned executables and uploads the unsigned candidate with its build evidence. No installation or signing runs in this job.

### Repair build inputs

Use one of these commands from the repository root. The build checks SHA-256 before compiling and embeds the SDK and audio resources in the unsigned executable. Building does not install these components.

- `./Universal/build.ps1 -FetchComponents` downloads 7-Zip 26.04 (7zr.exe) and the AMD 26.12.1 and 26.11.2 Windows packages from their upstream sources. GitHub Actions selects this mode automatically. Each download allows up to three attempts for transient connection errors, timeouts and selected HTTP errors. The build discards partial transfers and waits 5 seconds before the second attempt and 10 seconds before the third. A SHA-256 mismatch stops the build immediately. Run ./Universal/Checks/Test-ComponentDownload.ps1 to test this behavior offline.
- `./Universal/build.ps1 -PackageDirectory C:\BuildInputs` uses those same three files offline. Keep the original filenames, including `whql-amd-software-adrenalin-edition-26.12.1-win11-c.exe` and `whql-amd-software-adrenalin-edition-26.11.2-win11-c.exe`.
- `./Universal/build.ps1 -ComponentDirectory C:\RepairInputs` accepts extracted `RyzenMasterSDK.msi`, `PreviousSDK.msi`, `amdsafd.inf`, `amdsafd.sys` and `amdsafd.cat`. Use the 26.12.1 files except for PreviousSDK.msi, which is the 26.11.2 RyzenMasterSDK.msi renamed for rollback. Keep these inputs outside the repository.

The elevated repair checks the device and installed components again. An unknown or partial SDK installation, an OEM audio device conflict, or an unrecognized staged filter can block repair. If Windows Installer requests a restart, reboot before retrying. On other installation errors Finesse attempts to restore the previous SDK and audio state.

### Signing and verification

Use the unsigned artifact from the approved commit and independently check its SHA-256. For local signing use Release/Sign-FinesseRelease.ps1 with -ReleaseVersion 26.12.1, that commit and the approved BYOF identity. Keep private keys offline. Follow VERIFYING.md for the four draft assets. After review and merge, dispatch attest-universal-26121 from main with the matching source build run, signed hash, certificate fingerprint, draft tag and physical evidence. Publication is a separate maintainer action.

## Evidence boundaries

The earlier privately signed candidate F714E392080FAF06624F3D5EFB5CA5A61D2BDBAE2F18760F6A195FB633033C40 used different compiler settings and version metadata. Its SecureAge detection remains unresolved. Do not transfer its signature, scan, or test claims to the CI binary. Automated checks do not establish physical acceptance on any device.

## Original catalog registration

Before activation, both fresh and reused packages require Windows to resolve the exact Finesse and original AMD catalog hashes for each of the 14 graphics files. If only the original is missing, Finesse checks the extracted Microsoft-signed catalog against the pinned inventory, verifies both Windows policies, adds it through the Windows catalog API and repeats the lookup. Missing or altered source files stop the repair. The registration persists without changing certificates or replacing the device catalog.

On an already current device choose Install AMD Driver, Install driver only, then Check current Driver Store catalogs. Approve repair only if prompted. Check that the final report shows 14/14 for each catalog. Keep the XML private. Run Release/Test-CatalogAudit.ps1 with -Audit pointing to the final Finesse-InstalledCatalogAudit XML and -Executable pointing to the signed candidate. Supply the resulting summary to the approval workflow. It binds the reviewed report digest and counts to the candidate hash. It is maintainer evidence. CI verifies decision logic and the compiled entry points, and does not perform an elevated installation or verify gameplay.

## Display and recording options

On supported handhelds, installing or updating Adrenalin 26.12.1 includes the 16:10 display profile and Record & Stream support. **Fix Adrenalin** shows the package plan on the main installer page and runs the same setup after repair. There is no separate recording dialog. Close games and AMD Software before installing. Use the built-in panel at native resolution for display setup.

- Already on 26.12.1? Choose **Install AMD Driver** then **Install with Adrenalin**. If Finesse offers **Continue setup**, review the proposed changes and keep the recommended backup. Finesse can refresh an older device profile while keeping verified AMD Software, or finish missing display, recording, audio and metrics setup. Stop recording, replay and noise suppression and close AMD Software first. If all checks pass, no further setup is offered.
- **Display resolutions** remains available under **Check current Driver Store catalogs** to restore the previous display list. The Go 1 profile includes 1280×800, 1600×1000, 1920×1200 and 2560×1600. The Go S and Go 2 profiles include the first three resolutions. Unrecognized custom lists are preserved.
- **Record & Stream** is enabled for the verified adapter. Finesse fills missing AV1, in-game resolution and landscape preferences for the interactive account. Existing choices, including previous FPS overrides, are preserved. Setup does not start recording or enable desktop capture, replay, microphone or camera.

Review the result and restart Windows. If an installer requires a restart before completion, resume installation after reboot. If display or recording setup was skipped, check the reported reason before retrying **Fix Adrenalin**.

### Recording FPS in AMD Software

Check **Record & Stream → Settings → Recording FPS**. The installed 26.12.1 interface can show an empty list on integrated graphics. Finesse does not add entries to that list. The encoder override used in earlier 120 and 144 FPS tests does not populate the menu. Automatic setup leaves the rate unchanged. At 1600×1000, AV1 may pad video to 1600×1008.

Only the Go 1 has physical test coverage. In one Gears 5 benchmark per target at 2560×1600 capture, gameplay averaged 50 FPS at 120 and 46.6 FPS at 144 versus 96.05 FPS across two baseline runs. The 144 target yielded about 140 encoded FPS. Results vary by workload and resolution.
