# Verifying Finesse builds and releases

Transparency requires actual evidence, not a badge alone. Public source, automated tests, hashes, signatures and provenance are complementary; none proves absence of malicious behavior or physical driver compatibility.

## Current status

The development branch has passed offline compatibility and Windows single-file executable build workflows. These are unsigned hardware-test artifacts, not attested official releases. See [offline CI](https://github.com/DontDoMuch/Finesse/actions/runs/46508144202) and [Windows host CI](https://github.com/DontDoMuch/Finesse/actions/runs/46508144241) for the tested commit 0d36c865906e994162eb78b5ff237ca987535554. Independent unsigned builds and disposable signing regression have passed; the persistent project release-signing identity remains ungenerated according to the maintainer handoff. The authorized attestation workflow exists but has not been demonstrated on an official signed candidate.

Physical evidence is version- and device-specific. Earlier M193 Go 1 and M194 Go 2 tests established postboot Code 0 on their respective checkpoints. The later integrated 26.11.1 Go 1 baseline also completed postboot validation. These results do not establish physical compatibility of the latest development changes, Go S live success, or feature rendering on every device.

## Official release policy (planned)

- Keep the source and existing license public. Publish source for transparency and audit. Compilation is maintainer CI infrastructure, not a supported user installation path.
- Test and compile the tagged source in CI. Compare independent unsigned builds before signing; report the actual hashes and build environment.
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
gh attestation verify '.\Finesse.exe' -R DontDoMuch/Finesse --predicate-type https://github.com/DontDoMuch/Finesse/attestations/signed-candidate-approval/v1
```

The Authenticode status may report an untrusted chain for a self-signed certificate; inspection alone is not a complete signature-verification procedure. Use the attestation command only when an attestation actually exists. Complete certificate-pinning verification instructions will accompany the first signed release.

## Security warnings

Download only from the official repository. Do not assume detections are false positives or disable security protections merely to proceed. Review the detection, release hash, provenance and source. The locally generated driver catalog does not constitute AMD or Microsoft endorsement. Finesse is independent and not affiliated with Lenovo or AMD.

## Exact source provenance

Pull request CI validates GitHub's synthetic merge commit, not necessarily the branch head. Those builds are not hardware-test or release candidates. Release approval requires a successful push or manually dispatched Windows host build from this repository, with independent build evidence identifying the exact compiled commit and event. Matching unsigned hashes from separate source trees on one runner do not establish reproducibility across separate runners.
