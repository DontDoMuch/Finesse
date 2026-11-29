# Instructions

**Finesse** makes it easy to install newer AMD graphics drivers unofficially on supported Lenovo handhelds.

1. **Use a supported handheld running Windows 11 (any edition):** Legion Go 1 (Z1 Extreme), Legion Go S (Z1 Extreme), or Legion Go 2 (Z2 Extreme).
2. **Install the prerequisite:** [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vc14/vc_redist.x64.exe).
3. **Install Finesse:** Download **Finesse.exe** from [Releases](https://github.com/DontDoMuch/Finesse/releases), run it, and follow the on-screen instructions.
4. Expect about 10 minutes for the install and a one time reboot

## Windows Security

Windows or antivirus software may show a warning or block when running Finesse. Some warnings may be false positives, but a warning alone does not establish that the file is safe. Download only from the official repository and verify available release information.

If you downloaded **Finesse.exe** from our [Releases](https://github.com/DontDoMuch/Finesse/releases) and Windows blocks it from running, try to **Unblock** it by right-click the file → **Properties** → **General** → check **Unblock** → **Apply** → **OK**, then try again.

**Don't disable your antivirus.** If it detects or quarantines a specific threat, ask for help in our Discord before proceeding.

## Help & Support

Need help or having trouble with an installation? Our [**BYOF (Bring Your Own Finesse) Discord**](https://discord.com/invite/J2wBRCXzN7) is where we handle questions and troubleshooting.

---

*Finesse is an independent, unofficial project and is not affiliated with Lenovo or AMD.*

## Development & verification

Interested in the source or how releases will be verified? See [Building from source](BUILDING.md), [Release verification](VERIFYING.md), and [Contributing](CONTRIBUTING.md).

The development branch has automated offline tests and Windows single-file compilation. Official release signing and GitHub attestations are planned, not yet enabled. The existing license and public source remain unchanged. Independent compilation is a developer workflow, not a separate installer or supported distribution channel.
