# Finesse security policy

## Where to report a concern

**If you suspect a vulnerability or a compromised download, [report it privately on GitHub](https://github.com/DontDoMuch/Finesse/security/advisories/new).** Sign in to GitHub and use the private report form. If you cannot reach it, open an issue asking for a private contact method without describing the vulnerability.

| What you observed | What to do |
| --- | --- |
| An antivirus detection with no other signs of compromise | Stop installation. [Verify the file](VERIFYING.md) and [report the detection](https://github.com/DontDoMuch/Finesse/issues/new) with the vendor, detection name, date, Finesse version, file SHA-256 and when the alert appeared. |
| An unexpected signer, a persistent checksum mismatch, a suspected key leak or a way to bypass an installation safeguard | Do not run the file. Report privately, even if antivirus reports no detections. |
| A compatibility or installation problem without a security concern | [Open a support issue](https://github.com/DontDoMuch/Finesse/issues/new) with the device model, Windows build and Finesse version. |

When in doubt, use the private channel. Keep vulnerability details out of public issues, pull requests, Discussions and Discord.

### What to include in a private report

Describe the impact, affected version, hardware, Windows build and steps to reproduce. Include the download URL and SHA-256 when relevant. For suspected key exposure, identify where you found it without sending the key.

Remove account names, device identifiers and unrelated personal data from evidence. Never send passwords, tokens, private keys, full diagnostic archives or proprietary driver packages.

## Supported versions and response times

| Distribution | Security support |
| --- | --- |
| [Latest stable release](https://github.com/DontDoMuch/Finesse/releases/latest) | We investigate reports and prioritize fixes according to impact. |
| Earlier official releases | We accept reports, check whether current users are affected and provide upgrade guidance. We may issue an advisory for an older release. We do not promise fixes for older versions. |
| Development builds and unofficial distributions | We do not maintain these builds. Please report any issue that also affects official releases. |

We aim to acknowledge private reports within **72 hours** and provide an initial assessment within **7 days** of receipt. These are best-effort targets subject to maintainer availability. They cover communication, not a deadline for a fix.

We prioritize credible reports of active exploitation, compromised downloads or exposed signing keys. Depending on impact, we may withdraw a release, publish a warning, issue a corrected version or publish a [security advisory](https://github.com/DontDoMuch/Finesse/security/advisories).

We welcome good-faith research on systems you own or have permission to test. Please coordinate disclosure with us so users have time to protect themselves. We will ask before publicly crediting a reporter.

## What Finesse changes in Windows

Finesse requests administrator privileges for operations that affect drivers and system configuration. Depending on the option you select, it can perform the following tasks.

| Operation | Purpose |
| --- | --- |
| Identify hardware and retrieve installation files | Select a compatible package and check downloaded dependencies. |
| Extract packages, modify installation information and sign driver catalogs | Prepare the graphics driver for supported handhelds. |
| Update certificate stores and manage Windows Driver Store packages | Establish trust for the prepared catalog and install, restore or remove driver packages. |
| Change registry settings and install or repair AMD Software components | Apply graphics settings and restore application functionality. |

Keep antivirus protection, Secure Boot and driver signature enforcement enabled. Finesse does not require Windows Test Signing or Developer Mode. Windows application control policies may still block execution.

## Certificates and recovery

### Publisher certificate

The project signs the official executable with a self-signed publisher certificate. Windows may show an unknown publisher or an untrusted chain. [Verify the download and signer](VERIFYING.md) before deciding whether to proceed. **Do not import the release certificate into a trust store to suppress a warning.**

The project keeps the publisher private key separate from the installer, public repository and driver catalog signing keys. Report suspected exposure privately.

### Local driver certificate

When a new catalog is needed, Finesse requests consent to add its public certificate to the local computer's **Trusted Root Certification Authorities** and **Trusted Publishers** stores. This affects every user of that computer.

- **Key handling.** Finesse generates a temporary key for the catalog, signs it and disposes of the key after signing. It stores only the public certificate. The certificate is restricted to code signing and is marked as a non-CA certificate.
- **Validity.** The certificate is valid for five years. After successful staging it remains in both stores. Expiration does not remove the entries. If Windows reports an expired certificate, stop and request support before trying to reinstall.
- **Interrupted installation.** Let Windows finish processing drivers. During a subsequent installation or restore, Finesse checks the pending record against the Driver Store. It keeps the certificate if the matching catalog was published. Otherwise it attempts to remove the matching entries from both stores. If it cannot complete the check or cleanup, it retains the record for another attempt.
- **Removal after successful installation.** Do not assume that rollback or deleting the executable removes trust entries. Restore a known-good driver first. Before removing a certificate, confirm that no installed or staged package still relies on it. Match its exact fingerprint to the driver catalog in both stores. Never delete certificates by display name alone. If you cannot establish the match, leave the entries in place and request help.

The publisher fingerprint in the release notes or verification guide cannot identify a locally generated driver certificate.

## Antivirus review

Driver installation, elevation and certificate changes may trigger security alerts. The Finesse team contacts vendors to request manual review of suspected false positives. Detection counts alone cannot establish whether a file is safe. Do not disable protection or create an exclusion to continue.

For checksums, source provenance and build evidence, see [Verifying Finesse](VERIFYING.md). For concerns specific to third-party software, also contact the relevant vendor.

Finesse is an independent project and is not affiliated with AMD, Lenovo or Microsoft.
