# Verifying Finesse builds and releases

Transparency requires actual evidence, not a badge alone. Public source, automated tests, hashes, signatures and provenance are complementary; none proves absence of malicious behavior or physical driver compatibility.

## Current status — 26.11.1 candidate (not published)

The maintainer reports final Go 1 installation acceptance, AFMF 2.1 and Radeon Image Sharpening functionality, and live FSR 4.1.2 provider selection and CPU-side dispatch entry in Expedition 33. This does not prove shader execution, precision, performance, or universal game compatibility. Go S and Go 2 final candidate acceptance remains pending. The signed executable passed a preparation-window launch smoke test, not a separate full installation.

| Evidence | Value |
| --- | --- |
| Compiled source commit | `5be2b9f255d24fab6e20f2b7ad5c684ae8667544` |
| Unsigned executable SHA-256 | `1EE460D68350AE66A0A1CE277542EB6FC61117FE62CD461BE15ED08DCE4BF4E3` |
| Signed candidate SHA-256 (maintainer and CI verification) | `1C563B5C50DFBDC3BEF1A09FA338ADB03E1D5BC5CAEBA42A10DDDAC55C85FEB9` |
| Public certificate SHA-256 | `DFD146DA843AAA3CD5F0EDAED2D0BC10CF8AE1A28756733EC0315DE00F7F7BA6` |
| Publisher | CN=BYOF Finesse |
| Windows public trust | Not established; self-signed |
| Timestamp | None |
| GitHub signed-candidate attestation | [Verified — run 46759657528](https://github.com/DontDoMuch/Finesse/actions/runs/46759657528) |

[Windows build evidence](https://github.com/DontDoMuch/Finesse/actions/runs/46729163873) records matching unsigned builds from separate source trees on one runner. [Offline checks](https://github.com/DontDoMuch/Finesse/actions/runs/46729163943) passed 452 tests. [Recovery regression](https://github.com/DontDoMuch/Finesse/actions/runs/46751949172) passed using a disposable signing identity. Permanent identity creation, signing and verification were performed locally by the maintainer; The manually authorized [signed-candidate approval workflow](https://github.com/DontDoMuch/Finesse/actions/runs/46759657528) independently downloaded all four draft assets, checked original CI build evidence, pinned executable and certificate hashes and Authenticode verification, generated the custom approval attestation, and verified it. This attestation does not independently establish the local signing operation or physical acceptance. The original local signing receipt records attestation status at signing time; the later workflow is the separate attestation evidence.

## Official release policy

- Keep the source and existing license public. Publish source for transparency and audit. Compilation is maintainer CI infrastructure, not a supported user installation path.
- Test and compile the exact approved source in CI; release documentation may advance separately. Compare independent unsigned builds before signing; report the actual hashes and build environment.
- Record physical acceptance evidence separately, including the exact tested artifact and device.
- Sign the approved executable with a persistent, project-controlled BYOF Authenticode code-signing key, separate from all installer-generated driver catalog signing keys. Keep the private key outside the repository, release artifacts and executable. Restrict access to a manually approved signing operation; never expose it to pull-request workflows.
- Publish the final signed executable's SHA-256, public certificate and SHA-256 certificate fingerprint, source commit, test/build references and final-signature verification result. Record the unsigned build hash separately.
- Attest the exact signed artifact through the authorized GitHub release workflow. Do not claim an attestation exists until it can be verified.
- Require maintainer approval before public release. Never silently replace a published binary.

Expected release assets: Finesse.exe, SHA256SUMS.txt, BYOF-Finesse.cer and Finesse-Verification.json. Names and verification status must reflect actual artifacts. No paid public CA certificate is required by this policy.

## Self-signed identity is not Windows public trust

A BYOF self-signature can establish continuity with a previously authenticated project certificate and detect changes to Authenticode-covered content. A certificate subject alone does not authenticate BYOF. Compare the SHA-256 fingerprint of the actual embedded signer certificate with the independently obtained project fingerprint. The separate whole-file SHA-256 covers the exact distributed file, including signature bytes. Windows may still report an untrusted chain, unknown publisher or security warning. Do not install the release signing certificate into Trusted Root or Trusted Publishers merely to remove warnings. Finesse must not automatically trust its release-signing certificate. The driver catalog trust operations are a separate installation mechanism.

For a released artifact with actual published checksums and provenance:

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\Finesse.exe'
Get-AuthenticodeSignature -LiteralPath '.\Finesse.exe' | Format-List Status,StatusMessage,SignerCertificate
gh attestation verify '.\Finesse.exe' -R DontDoMuch/Finesse --predicate-type https://github.com/DontDoMuch/Finesse/attestations/signed-candidate-approval/v1 --signer-workflow DontDoMuch/Finesse/.github/workflows/attest-signed-candidate.yml
```

The Authenticode status may report an untrusted chain for a self-signed certificate; inspection alone is not a complete signature-verification procedure. Use the attestation command only when an attestation actually exists. For the candidate above, use the repository's Release/Test-FinesseRelease.ps1 with the independently obtained signed executable and certificate SHA-256 values. Verify the script itself against the repository before running it.

## Security warnings

Download only from the official repository. Do not assume detections are false positives or disable antivirus merely to proceed. See the README for Smart App Control limitations. Review the detection, release hash, provenance and source. The locally generated driver catalog does not constitute AMD or Microsoft endorsement. Finesse is independent and not affiliated with Lenovo or AMD.

## Exact source provenance

Pull request CI validates GitHub's synthetic merge commit, not necessarily the branch head. Those builds are not hardware-test or release candidates. Release approval requires a successful push or manually dispatched Windows host build from this repository, with independent build evidence identifying the exact compiled commit and event. Matching unsigned hashes from separate source trees on one runner do not establish reproducibility across separate runners.


## Automatic updates

Use **Check for updates** in the Finesse window to look for a newer stable release. You choose whether to download and open it. The updater authenticates the release receipt and verifies the full executable SHA-256. After a successful installation, you can opt into a daily notification while signed in. Turn it off from the main Finesse window.

When preparing an update-capable release, pass `-ReleaseVersion` to `Release/Sign-FinesseRelease.ps1` with the version embedded in the Windows build, such as `-ReleaseVersion 26.11.2`. The script adds `UpdateSignature` to `Finesse-Verification.json` using the existing BYOF signing identity. Upload the four standard release assets together and use the matching version for the stable release tag. The updater will skip releases whose receipts predate this signature.
