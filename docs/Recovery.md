# Backups and Adrenalin settings

[Return to the installation guide](../README.md#install-in-four-steps) · [Get help](https://discord.com/invite/PVsckVtQRu)

This guide describes the installer in this source tree. Check the [release notes](https://github.com/DontDoMuch/Finesse/releases) for the version you installed.

## Before changing your setup

1. Finish your recording, close Adrenalin and save your work.
2. Choose **Back up (recommended)**. Finesse starts with this option selected. You can also choose **Back up current setup** on the main screen.
3. If the backup is incomplete, try again. **Skip backup** shows a warning. **Cancel** takes you back. Choosing to continue applies only to this operation.

The backup covers the current graphics driver and, when available, matching AMD installers and profiles. Settings recovery also uses information saved on this Windows installation for this adapter and user account. Keep your Downloads → Finesse folder. Copying it to a different PC or reinstalling Windows can leave settings unavailable.

A saved driver may still require a manual reinstall. Finesse has matching graphics component lists for **26.11.2 and 26.12.1**. It checks the selected backup again before making changes. Files from an unsupported driver can be kept for reference.

## When the driver and Adrenalin versions differ

A driver-only restore leaves AMD Software installed. On all supported handhelds, Finesse checks the active driver separately from AMD Settings, DVR and Install Manager. For 26.11.2 and 26.12.1 it can save the installed software even when it belongs to the other release. Settings and DVR must form a supported pair. Install Manager is checked separately. Missing or unrecognized packages can leave a backup incomplete.

Before switching drivers, keep a verified backup with matching software. Restoring a mixed backup recreates the saved combination. Adrenalin may fail to open until the releases match. Use **Check selected backup** to review the saved versions and profile count. For a working matched setup, choose a verified backup with the driver and software from the same release. Older backups remain readable. A driver-only backup cannot supply missing software.

## If something is missing

- **Driver works, but Adrenalin needs attention** — Select **Install AMD Driver** → **Fix Adrenalin**. The repair checks the AMD packages and offers supported setup steps for your installed version.
- **Recording settings still need attention** — Finish any recording or replay and close Adrenalin. If capture settings prevent an update, Finesse leaves your choices in place. Check the settings in Adrenalin before trying again.
- **You want to go back** — Select **Restore graphics driver**, pick your earlier backup and check it. Choose **Restore selected driver** for the driver alone. **Restore driver and AMD Software** is available with compatible application files. If asked, keep your current game profiles or choose the saved ones.
- **Windows needs a restart** — Restart when prompted. Open Finesse, choose **Verify installation** and finish any remaining steps.

When Finesse cannot confirm a setting or safely change a shared AMD component, it reports that some items still need attention. Older backups may lack settings information. Finesse does not erase a shared audio device just because a previous backup lacks it.

### Restarting during component setup

If Windows Installer requests a restart while updating the metrics SDK or Streaming Audio, restart Windows before retrying. Return to **Install AMD Driver** and resume the update or repair. For a restore, use the same backup and restore option. A restart does not by itself mean setup succeeded.

Finesse checks the adapter, driver, installed components and the original recovery record before continuing. If these no longer match or the last change cannot be confirmed, stop and keep the original backup and reports. Do not delete shared audio devices or registry entries to force a retry. A restore may report partial recovery when shared audio remains installed.

## What Finesse checks

The same installation rules apply to all four supported handhelds. The standard Ryzen Z2 Legion Go 2 already has a matching AMD driver entry. Finesse retains that package and checks software settings after installation. The other three profiles need device-specific compatibility changes. The built-in screen's resolution and orientation determine the available display modes.

For 26.12.1, setup checks AMD audio, the metrics component, supported display modes, and Record & Stream availability. Existing preferences such as encoding, recording resolution and shortcuts take priority over missing defaults. An explicit reset of shared settings affects everyone on this PC.

Finesse checks saved settings when it runs. It does not run a background monitor, start a capture, change recording frame rates or verify performance in a game. Adrenalin is the place to confirm that a feature is active.

## What stays on this PC

Recovery records identify the driver, device, settings changed by Finesse and the account that made the changes. Shared settings and personal preferences are kept separately. A restore checks the current value before undoing a change. Keep backups and reports private. Recordings, passwords, streaming accounts and unrelated Windows settings are outside the backup.
