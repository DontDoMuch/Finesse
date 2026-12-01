# BYOF Finesse signing identity recovery

Annual Windows reinstalls must not rotate the publisher identity. Generate the identity once on the maintainer's permanent Windows installation using New-BYOFSigningIdentity.ps1. Supply two existing directories on separate encrypted offline physical drives and a unique password of at least 20 characters from a password manager. Drive letters alone do not establish physical separation or encryption; the maintainer must verify both. The GitHub-hosted disposable regression alone permits two directories on one drive.

The script exports AES256_SHA256 encrypted PFX, verifies identical hashes and performs an in-memory private-key signing challenge on both copies before deleting the temporary exportable key and importing a non-exportable working copy. Never upload PFX/password to GitHub, chat, logs or release assets. Keep the public certificate fingerprint, PFX hash and thumbprint independently of the backup media. Disconnect both drives after verification. Do not wipe Windows until both copies and password have been verified.

After reinstalling Windows, download the verified recovery scripts from the official repository, use Restore-BYOFSigningIdentity.ps1 with the PFX path, secure password and independently retained hashes. It rejects an existing identity rather than overwriting it. No root trust changes. The working key is imported without Exportable. If creation fails, retain all files and inspect the identity; do not blindly rerun or delete keys.

Before every wipe, verify both backups and password. If either drive fails, replace that copy from the other verified backup. Certificate expiry or compromise requires an explicit documented rotation. A self-signed certificate does not establish public Windows trust. Existing signed release script is not timestamped.

The accepted installer remains at commit 5be2b9f255d24fab6e20f2b7ad5c684ae8667544 (unsigned SHA256 1EE460D68350AE66A0A1CE277542EB6FC61117FE62CD461BE15ED08DCE4BF4E3). Recovery tooling changes do not authorize recompiling or replacing that artifact.
