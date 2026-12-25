# BYOF Finesse

**Bring Your Own Finesse**

An independent, unofficial AMD graphics driver installer for Lenovo Legion Go handhelds running Windows 11.

## Supported hardware

| Handheld | Processor | Graphics shown by Finesse |
| --- | --- | --- |
| Legion Go 1 | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go S | Ryzen Z1 Extreme | Radeon 780M |
| Legion Go 2 | Ryzen Z2 | Radeon 780M |
| Legion Go 2 | Ryzen Z2 Extreme | Radeon 890M |

## Installation

1. **Install the prerequisite:** [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vc14/vc_redist.x64.exe). Install this before running Finesse.
2. **Download Finesse.exe** from the official [Releases](https://github.com/DontDoMuch/Finesse/releases) page. Source archives are not installers.
3. [Verify the download](VERIFYING.md) before you **run Finesse** and follow the on-screen instructions. Allow the installation to finish.
4. **Restart when prompted** and complete Finesse's post-restart verification.

Allow approximately 10 minutes for installation, plus the restart and verification. Actual duration varies.

## Windows Security

Finesse uses a self-signed BYOF publisher certificate. Windows may display an unknown publisher or SmartScreen warning. Verify the download using [Release verification](VERIFYING.md) before deciding whether to proceed.

**Keep Secure Boot and antivirus protection enabled.** Test Signing and Developer Mode are not required. If antivirus detects or quarantines a specific threat, stop and contact support rather than assuming it is a false positive.

### Smart App Control (Windows 11)

Smart App Control may prevent Finesse from launching. It does not offer individual application exceptions. If it specifically blocks Finesse, first verify the official download and consult [Microsoft's Smart App Control FAQ](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions).

If you choose to turn Smart App Control off to install Finesse, use Windows Security → App & browser control → Smart App Control settings. Complete the installation and post-restart verification, then turn Smart App Control back on if your Windows version supports it. This reduces protection while it is off. Older Windows versions may require a reset or reinstall to re-enable it; check whether your version allows re-enabling before turning it off. If you cannot restore protection or are uncomfortable with the trade-off, do not proceed.

## Security & Antivirus Detections

The Finesse team is aware that some third-party antivirus vendors may flag Finesse as potentially malicious.

Graphics driver installation involves operations that may trigger heuristic and machine-learning detections, including administrative elevation, driver package modification, local certificate management, and registry changes.

The Finesse team proactively contacts affected security vendors to request manual analysis and correction of suspected false positives.

You can independently review Finesse using the following resources.

- [Publicly available source code](Source) for inspection.
- [Automated build verification](https://github.com/DontDoMuch/Finesse/actions) through GitHub Actions.
- [SHA-256 checksums](https://github.com/DontDoMuch/Finesse/releases) provided with official releases.
- [Release verification instructions](VERIFYING.md) and certificate information in the release notes.

**Keep antivirus protection and Secure Boot enabled.** Finesse does not require Windows Test Signing.

**Suspect a vulnerability or a compromised download?** [Report it privately](https://github.com/DontDoMuch/Finesse/security/advisories/new). See our [security policy](SECURITY.md) for response times, supported versions and certificate recovery.

For an antivirus alert alone, stop the installation and [open an issue](https://github.com/DontDoMuch/Finesse/issues/new). Please include the following details.

- Antivirus vendor
- Detection name
- Finesse version
- File SHA-256, if available

We encourage independent verification and take all security reports seriously.

## Help & support

Need help with installation or compatibility? Join the [**BYOF Discord**](https://discord.com/invite/J2wBRCXzN7).

## Source & transparency

Finesse is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE), not an OSI-approved open-source license. Source is provided for inspection and auditing. The supported installation method is the official precompiled executable, not source builds or CI artifacts.

[Source](Source) · [Security policy](SECURITY.md) · [Release verification](VERIFYING.md) · [Contributing](CONTRIBUTING.md) · [License](LICENSE)

Third-party AMD and Lenovo software remains subject to its respective rights and terms.

---

*Finesse is an independent, unofficial project and is not affiliated with AMD or Lenovo.*
