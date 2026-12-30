# Finesse

Install AMD graphics drivers on supported Lenovo Legion Go handhelds running Windows 11, with or without AMD Software: Adrenalin Edition.

**Finesse is free. All features are included.** [Donations](https://ko-fi.com/dontdomuch) are optional.

**[Download Finesse](https://github.com/DontDoMuch/Finesse/releases/latest)** · [Get help on Discord](https://discord.com/invite/PVsckVtQRu)

## Install in four steps

1. Install the [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vc14/vc_redist.x64.exe). Save your work and close games and Adrenalin.
2. On the [release page](https://github.com/DontDoMuch/Finesse/releases/latest), find **Assets** and download **Finesse.exe**. [Verify the file](VERIFYING.md) before opening it.
3. Choose **Install AMD Driver**. Select **Install with Adrenalin** or **Install driver only**, then follow the on-screen instructions.
4. We recommend restarting Windows after installation. Reopen Finesse and select **Verify installation**.

## Is my handheld supported?

| Handheld | Processor | Graphics |
| --- | --- | --- |
| Legion Go 1 | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go S | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go 2 | Ryzen Z2 | Radeon 780M |
| Legion Go 2 | Ryzen Z2 Extreme | Radeon 890M |

Finesse checks your device automatically. If your exact model is missing or the check fails, stop and [ask for help](https://discord.com/invite/PVsckVtQRu).

## Troubleshooting and recovery

| What do you need to do? | Choose |
| --- | --- |
| Check an existing setup | **Verify installation** |
| Fix missing AMD software or features | **Install AMD Driver** → **Fix Adrenalin** |
| Save your current setup before making changes | **Back up current setup** |
| Go back to an earlier driver | **Restore graphics driver** |

We recommend backing up before changing drivers. Keep the **Finesse** folder in Downloads. Before restoring, check what your backup includes. A driver backup alone won’t restore your Adrenalin settings.

Choose **Restore selected driver** to keep your apps in place. If available, **Restore driver and AMD Software** can also recover matching apps and profiles. See the [backup and feature guide](docs/Recovery.md) or the [release notes for your version](https://github.com/DontDoMuch/Finesse/releases).

## Windows or antivirus warnings

**Keep Secure Boot and antivirus protection on.** Finesse does not require Test Signing or Developer Mode. If Windows or your antivirus blocks Finesse, stop and check the warning.

Finesse uses a self-signed BYOF publisher certificate. Windows may show an unknown publisher or SmartScreen warning. Finesse may also ask to add a local driver signing certificate. Read the prompt before approving it.

Driver installation can involve administrator access, driver package changes, certificates and registry changes. Some antivirus products have flagged the installer. We ask vendors to review suspected false positives. Treat each alert seriously.

- Check the [release verification instructions](VERIFYING.md). If Smart App Control blocks the app, read [Microsoft’s guidance](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions) before proceeding.
- For an antivirus alert, [open an issue](https://github.com/DontDoMuch/Finesse/issues/new) with the vendor, detection name, Finesse version and file hash. Keep personal logs and backups private.
- If you suspect a compromised download or vulnerability, [report it privately](https://github.com/DontDoMuch/Finesse/security/advisories/new).

## About Finesse

Finesse is an independent, unofficial project. AMD and Lenovo do not sponsor or endorse it. Third-party software remains subject to its own terms.

The [installer source](Universal) is available for inspection under the [PolyForm Noncommercial License 1.0.0](LICENSE). Use the [official releases](https://github.com/DontDoMuch/Finesse/releases) for installation. [Release verification](VERIFYING.md) identifies the exact source for the published executable.

[Security policy](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [Build checks](https://github.com/DontDoMuch/Finesse/actions)
