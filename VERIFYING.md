# Verifying Finesse builds and releases

Transparency requires actual evidence, not a badge alone. Public source, automated tests, hashes, signatures and provenance are complementary; none proves absence of malicious behavior or physical driver compatibility.

## Current status

The development branch has passed offline compatibility and Windows single-file executable build workflows. These are unsigned hardware-test artifacts, not attested official releases. See [offline CI](https://github.com/DontDoMuch/Finesse/actions/runs/46310700497) and [Windows host CI](https://github.com/DontDoMuch/Finesse/actions/runs/46310700499) for the tested commit 1e4b0d208190b106b11a1fa8b1b08454d06fde9b. No project release-signing certificate has yet been issued.

Physical evidence is version- and device-specific. Earlier M193 Go 1 and M194 Go 2 tests established postboot Code 0 on their respective checkpoints. The later integrated 26.11.1 Go 1 baseline also completed postboot validation. These results do not establish physical compatibility of the latest development changes, Go S live success, or feature rendering on every device.

## Official release policy (planned)

- Keep the source and existing license public. Provide ordinary developer build instructions, not a separate source-build distribution.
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
gh attestation verify '.\Finesse.exe' -R DontDoMuch/Finesse
```

The Authenticode status may report an untrusted chain for a self-signed certificate; inspection alone is not a complete signature-verification procedure. Use the attestation command only when an attestation actually exists. Complete certificate-pinning verification instructions will accompany the first signed release.

## Security warnings

Download only from the official repository. Do not assume detections are false positives or disable security protections merely to proceed. Review the detection, release hash, provenance and source. The locally generated driver catalog does not constitute AMD or Microsoft endorsement. Finesse is independent and not affiliated with Lenovo or AMD.
