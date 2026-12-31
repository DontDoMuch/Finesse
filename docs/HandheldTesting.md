# Handheld acceptance checklist

Use the same privately signed candidate and record its SHA-256, handheld model, Windows build, starting driver, and whether Adrenalin is installed. Verify the publisher fingerprint using [VERIFYING.md](../VERIFYING.md). Never use the published executable hash to authenticate a different candidate. Keep raw logs, profiles and backups private.

| Device | Expected graphics | Driver path | Built-in display |
| --- | --- | --- | --- |
| Go 1, Z1 Extreme | 780M | Device-specific | 2560 × 1600 |
| Go S, Z1 Extreme | 780M | Device-specific | 1920 × 1200 |
| Go 2, Z2 | 780M | Native AMD entry | 1920 × 1200 |
| Go 2, Z2 Extreme | 890M | Device-specific | 1920 × 1200 |

## Before testing

Keep Secure Boot on, test signing off, and a verified way back to the starting configuration. Use an isolated Windows installation for clean installs or failure testing. Save work, stop captures, close games and Adrenalin, and use the built-in panel at native resolution. Stop on a device mismatch, a missing recovery path or an unexpected publisher. Never disconnect power or force a reboot during installation.

## Run separately on each profile

1. **Baseline.** Record the active driver and software versions, display modes, overlays, shortcuts, encoder, recording resolution, FPS, capture switches and game profiles. Verify installation. Back up the current setup and check the saved backup in the restore screen before proceeding.
2. **Consent.** Check that backup is recommended. Try Skip backup then Cancel. No driver or application change should occur. Start over and confirm backup is offered again. Check retry behavior with a partial backup on a test installation.
3. **Install.** On separate clean baselines, test driver only and installation with Adrenalin. Then add Adrenalin to the driver-only setup. Check the exact device, active driver, signed packages and catalog evidence applicable to that driver path. The standard Z2 must retain its native AMD entry. Record elevation prompts and restarts for each operation.
4. **Existing installation.** On each 26.12.1 profile choose **Install AMD Driver** then **Install with Adrenalin**. Check that missing features offer **Continue setup** and a backup. On devices with a previous Finesse profile, confirm the profile change is explained before proceeding. The standard Z2 keeps its native AMD entry. Verify after restarting. Repeat with a healthy installation and confirm no setup action is offered and existing settings are preserved.
5. **Repair.** Test Fix Adrenalin with a healthy setup and, on prepared test images, a missing SDK or Streaming Audio component. Check the package plan, version, working metrics and problem-free audio device. Stop on OEM conflicts. Do not remove shared components just to simulate a fault.
6. **Recording.** Check Record & Stream visibility, shortcuts, overlay and metrics. Confirm existing preferences and FPS overrides survive. Check a fresh account separately for missing AV1 and in-game defaults. Existing replay or capture settings must not be silently disabled. Record a short game clip with audio, play it back, and check orientation, resolution and synchronization. Confirm a second account was not changed.
7. **Display.** Check the 16:10 modes through native resolution, rotation, restart persistence and restoration of the prior mode list. Verify an unrecognized custom list is preserved.
8. **Recovery.** Check a known prior driver backup. Test driver-only restore separately from full restore. Test keeping current profiles and restoring saved profiles on separate runs. An older backup without settings history may report partial recovery. Never treat partial recovery as a full pass.
9. **Round trip.** On 26.11.2 create a fresh backup with this candidate, including software and settings. Upgrade to 26.12.1. After restarting, verify the new SDK, audio, recording and profiles. Restore that fresh 26.11.2 backup, check the previous SDK and shared audio state, then upgrade again. Check the active driver and Adrenalin after each restart.
10. **Restart and failure.** If Windows requests a restart, record the step, restart normally and resume with the same backup. Verify no duplicate installs or lost profiles. On isolated fixtures check busy and failed installers, stale device identity, missing or changed backup files and interruption. A blocked operation must not report success.

11. **Mixed releases.** For each profile, back up 26.11.2 graphics with 26.12.1 software and repeat with the releases reversed. Keep known matching backups. Review the three installer versions, warning and profile count. Restore on an isolated system, verify actual registrations, display, SDK, audio, profile choice and launch separately. Check restart and retry. A missing installer, a changed receipt or a split Settings/DVR pair must not pass full verification.

Record each case as pass, fail, blocked or untested. Include the expected and actual behavior, prompt and restart counts, driver versions before and after, and any partial recovery message. Report only redacted evidence. A simulated case does not establish physical acceptance.
