# Finesse

Install AMD graphics drivers and AMD Software: Adrenalin Edition on supported Lenovo Legion Go handhelds running Windows 11.

**Finesse is free. All features are included.** [Donations](https://ko-fi.com/dontdomuch) are optional.

**[Download Finesse.exe from the latest release](https://github.com/DontDoMuch/Finesse/releases/latest)** · [Check your download](VERIFYING.md) · [Get help on Discord](https://discord.com/invite/J2wBRCXzN7)

## Is my handheld supported?

| Handheld | Processor | Graphics |
| --- | --- | --- |
| Legion Go 1 | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go S | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go 2 | Ryzen Z2 | Radeon 780M |
| Legion Go 2 | Ryzen Z2 Extreme | Radeon 890M |

Finesse checks your device automatically. If your exact model is missing or the check fails, stop and [ask for help](https://discord.com/invite/J2wBRCXzN7).

## Install in four steps

1. Install the [Microsoft Visual C++ Redistributable for Windows x64](https://aka.ms/vc14/vc_redist.x64.exe). Save your work, stop any recording and close Adrenalin.
2. On the [release page](https://github.com/DontDoMuch/Finesse/releases/latest), find **Assets** and download **Finesse.exe**. Skip the source code ZIP. [Verify the file](VERIFYING.md) before opening it.
3. Choose **Install AMD Driver**, then **Install with Adrenalin**. Keep the recommended backup. Review the changes and approve the Windows administrator prompt if everything looks right.
4. Restart when prompted. Open Finesse again and select **Verify installation**.

**Keep Secure Boot and antivirus protection on.** Finesse may ask to add a local driver signing certificate. Read the prompt before approving it. If Windows or your antivirus blocks a file, stop and [check the warning](#windows-or-antivirus-warnings).

## Which option should I choose?

| If you want to… | Choose |
| --- | --- |
| Get the graphics driver, AMD controls, overlay and supported recording features | **Install with Adrenalin** |
| Change only the graphics driver | **Install driver only** |
| Check an existing setup | **Verify installation** |
| Fix missing AMD software or features | **Install AMD Driver** → **Fix Adrenalin** |
| Save your current setup before making changes | **Back up current setup** |
| Go back to an earlier driver | Choose **Restore graphics driver** and check the selected backup first |

## Backups and recovery

Keep the **Finesse** folder in Downloads. A saved driver alone cannot bring back all your Adrenalin settings. If a backup is incomplete, close Adrenalin and try again. You can still continue after reading the warning.

During restore, check which items Finesse can recover. Choose **Restore selected driver** to leave your apps in place. Choose **Restore driver and AMD Software** when available to recover matching apps and profiles. Read the release notes for your version. This branch includes changes in development.

Finesse uses your existing recording choices. Making Record & Stream available does not start recording or turn on your microphone. See the [backup and feature guide](docs/Recovery.md) for details.

## Windows or antivirus warnings

Finesse uses a self-signed BYOF publisher certificate. Windows may show an unknown publisher or SmartScreen warning. Driver installation can involve administrator access, driver package changes, certificates and registry changes. Some antivirus products have flagged the installer. Treat each alert seriously.

- Check the [release verification instructions](VERIFYING.md). If Smart App Control blocks the app, read [Microsoft’s guidance](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions) before proceeding.
- For an antivirus alert, [open an issue](https://github.com/DontDoMuch/Finesse/issues/new) with the vendor, detection name, Finesse version and file hash. Keep personal logs and backups private.
- If you suspect a compromised download or vulnerability, [report it privately](https://github.com/DontDoMuch/Finesse/security/advisories/new).

## About Finesse

Finesse is an independent, unofficial project. AMD and Lenovo do not sponsor or endorse it. Third-party software remains subject to its own terms.

The [installer source](Universal) is available for inspection under the [PolyForm Noncommercial License 1.0.0](LICENSE). Use the [official releases](https://github.com/DontDoMuch/Finesse/releases) for installation. [Release verification](VERIFYING.md) identifies the exact source for the published executable.

[Security policy](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [Build checks](https://github.com/DontDoMuch/Finesse/actions)
