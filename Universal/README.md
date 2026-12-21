# Finesse 26.12.1 universal Windows candidate

This directory contains the .NET Framework installer for the Go 1, Go S Z1 Extreme, and Go 2 Z2 Extreme. It is built separately from the .NET 10 host in Source. Keep Secure Boot and antivirus enabled. Fresh driver staging requires consent to add a separate local driver signing certificate to machine Root and Trusted Publishers. That trust remains after successful staging.

## Maintainer workflow

Run Universal/build.ps1 with PowerShell 7 and VS 2022 or newer MSBuild on Windows. The tests run in an isolated workspace. The universal-26121 workflow checks two source trees, compares both unsigned executables and uploads the unsigned candidate with its build evidence. No installation or signing runs in this job.

Use the unsigned artifact from the approved commit and independently check its SHA-256. For local signing use Release/Sign-FinesseRelease.ps1 with -ReleaseVersion 26.12.1, that commit and the approved BYOF identity. Keep private keys offline. Follow VERIFYING.md for the four draft assets. After review and merge, dispatch attest-universal-26121 from main with the matching source build run, signed hash, certificate fingerprint, draft tag and physical evidence. Publication is a separate maintainer action.

## Evidence boundaries

The earlier privately signed candidate F714E392080FAF06624F3D5EFB5CA5A61D2BDBAE2F18760F6A195FB633033C40 used different compiler settings and version metadata. Its SecureAge detection remains unresolved. Do not transfer its signature, scan, or test claims to the CI binary. Automated checks do not establish physical acceptance on any device.

## Original catalog registration

Before activation, both fresh and reused packages require Windows to resolve the exact Finesse and original AMD catalog hashes for each of the 14 graphics files. If only the original is missing, Finesse checks the extracted Microsoft-signed catalog against the pinned inventory, verifies both Windows policies, adds it through the Windows catalog API and repeats the lookup. Missing or altered source files stop the repair. The registration persists without changing certificates or replacing the device catalog.

On an already current device choose Install AMD Driver, Install driver only, then Check current Driver Store catalogs. Approve repair only if prompted. Check that the final report shows 14/14 for each catalog. Keep the XML private. Run Release/Test-CatalogAudit.ps1 with -Audit pointing to the final Finesse-InstalledCatalogAudit XML and -Executable pointing to the signed candidate. Supply the resulting summary to the approval workflow. It binds the reviewed report digest and counts to the candidate hash. It is maintainer evidence. CI verifies decision logic and the compiled entry points, and does not perform an elevated installation or verify gameplay.
