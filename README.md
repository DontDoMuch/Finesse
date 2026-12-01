# BYOF Finesse

**Bring Your Own Finesse**

An independent, unofficial AMD graphics driver installer for Lenovo Legion Go handhelds running Windows 11.

[**Download Finesse.exe — GitHub Releases**](https://github.com/DontDoMuch/Finesse/releases) · [BYOF Discord](https://discord.com/invite/J2wBRCXzN7)

## Supported hardware targets

| Handheld | Processor | 26.11.1 acceptance |
| --- | --- | --- |
| Legion Go 1 | Ryzen Z1 Extreme | Final unsigned build tested; signed preview passed |
| Legion Go S | Ryzen Z1 Extreme | Final device acceptance pending |
| Legion Go 2 | Ryzen Z2 Extreme | Final device acceptance pending |

Finesse 26.11.1 is in release preparation. If no official release is available yet, do not install CI artifacts as substitutes.

## Installation

1. **Install the prerequisite:** [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vc14/vc_redist.x64.exe). Install this before running Finesse.
2. **Download Finesse.exe** from the official [Releases](https://github.com/DontDoMuch/Finesse/releases) page. Source archives are not installers.
3. **Run Finesse** and follow the on-screen instructions. Allow the installation to finish.
4. **Restart when prompted** and complete Finesse's post-restart verification.

Allow approximately 10 minutes for installation, plus the restart and verification. Actual duration varies.

## Windows Security

Finesse uses a self-signed BYOF publisher certificate. Windows may display an unknown publisher or SmartScreen warning. Verify the download using [Release verification](VERIFYING.md) before deciding whether to proceed.

**Keep Secure Boot and antivirus protection enabled.** Test Signing and Developer Mode are not required. If antivirus detects or quarantines a specific threat, stop and contact support rather than assuming it is a false positive.

### Smart App Control (Windows 11)

Smart App Control may prevent Finesse from launching. It does not offer individual application exceptions. If it specifically blocks Finesse, first verify the official download and consult [Microsoft's Smart App Control FAQ](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions).

If you choose to turn Smart App Control off to install Finesse, use Windows Security → App & browser control → Smart App Control settings. Complete the installation and post-restart verification, then turn Smart App Control back on if your Windows version supports it. This reduces protection while it is off. Older Windows versions may require a reset or reinstall to re-enable it; check whether your version allows re-enabling before turning it off. If you cannot restore protection or are uncomfortable with the trade-off, do not proceed.

## Help & support

Need help with installation or compatibility? Join the [**BYOF Discord**](https://discord.com/invite/J2wBRCXzN7).

## Source & transparency

Finesse is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE), not an OSI-approved open-source license. Source is provided for inspection and auditing. The supported installation method is the official precompiled executable, not source builds or CI artifacts.

[Source](Source) · [Release verification](VERIFYING.md) · [Contributing](CONTRIBUTING.md) · [License](LICENSE)

Third-party AMD and Lenovo software remains subject to its respective rights and terms.

---

*Finesse is an independent, unofficial project and is not affiliated with AMD or Lenovo.*
