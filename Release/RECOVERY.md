# BYOF Finesse signing identity recovery

One password-protected PFX backup on an external drive is sufficient for the maintainer's chosen recovery workflow. USB drives, external hard drives and SD cards are acceptable; whole-drive encryption, a second backup, cloud storage and a fixed password length are not required. Use a strong unique password and keep it separately. The backup directory must survive Windows reinstalls. A second copy is optional but recommended: losing the sole backup after a wipe can permanently lose the identity.

Create an empty BYOF-Finesse-Signing directory on the chosen drive. Run New-BYOFSigningIdentity.ps1 with PublicCertificatePath, BackupDirectory and BackupPassword (a SecureString from Read-Host -AsSecureString). The script exports an AES256_SHA256 encrypted PFX, verifies its certificate fingerprint and performs an in-memory signing challenge before deleting the temporary exportable working key and importing a non-exportable working copy. Existing identities and backup files are not overwritten. It does not change Windows root trust.

Keep BYOF-Finesse.pfx, BYOF-Finesse.cer, Certificate-SHA256.txt, Certificate-Thumbprint.txt, PFX-SHA256.txt and Recovery-Instructions.txt on the external drive. Never upload the PFX or password to GitHub, chat or release assets. Retain the public fingerprint independently (for example in the release verification receipt). Disconnect the drive when finished.

After reinstalling Windows, obtain verified Restore-BYOFSigningIdentity.ps1 and RecoveryHelpers.ps1 from the repository. Supply the PFX path, secure password, expected certificate SHA256 and expected PFX SHA256. The recovery script verifies both the key and fingerprint before importing without Exportable. It refuses to replace an existing identity. Before wiping Windows, check the backup and password. If creation fails, preserve all files and inspect the identity before rerunning.

Certificate expiry or compromise requires explicit documented rotation. Self-signed signatures do not establish public Windows trust and the existing signing script does not timestamp signatures.

Accepted installer source: 5be2b9f255d24fab6e20f2b7ad5c684ae8667544. Unsigned SHA256: 1EE460D68350AE66A0A1CE277542EB6FC61117FE62CD461BE15ED08DCE4BF4E3. Recovery tooling changes do not authorize replacing or recompiling the accepted artifact.
