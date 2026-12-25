# Verifying Finesse

Check the download **before running it as administrator**. The commands below read the file without launching Finesse or changing certificate trust.

## Check your download

1. Open [official releases](https://github.com/DontDoMuch/Finesse/releases) and select the exact version you downloaded. Use the attached `Finesse.exe`. Source archives and automated build outputs are for review only.
2. Find the signed executable SHA-256 in the release notes. For 26.12.1, the [reference values below](#release-26121) also include the publisher certificate fingerprint.
3. Open PowerShell in the folder containing the file and run the following check.

```powershell
$file = '.\Finesse.exe'
$hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
$sig = Get-AuthenticodeSignature -LiteralPath $file
if (-not $sig.SignerCertificate) { throw 'No signer certificate found. Stop here.' }
$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $fingerprint = [BitConverter]::ToString($sha.ComputeHash($sig.SignerCertificate.RawData)).Replace('-', '')
} finally {
    $sha.Dispose()
}
[pscustomobject]@{
    FileSHA256 = $hash
    SignerCertificateSHA256 = $fingerprint
    WindowsStatus = $sig.Status
    WindowsMessage = $sig.StatusMessage
} | Format-List
```

### Read the result

| Field | What to check |
| --- | --- |
| `FileSHA256` | Compare all 64 hexadecimal characters with the signed executable hash for your version. Uppercase and lowercase are equivalent. |
| `SignerCertificateSHA256` | Compare with the published SHA-256 fingerprint of the publisher certificate. A matching display name alone is insufficient. |
| `WindowsStatus` and `WindowsMessage` | Read the message as well as the status. A self-signed certificate can produce an untrusted-root warning. Other errors require investigation. |

**Stop if a hash differs, the signer is missing, the signature is damaged or you cannot explain a warning.** Check that you selected the correct version. If a mismatch persists with a fresh official download, [report it privately](https://github.com/DontDoMuch/Finesse/security/advisories/new). Keep security protections enabled.

A matching file hash establishes that the bytes match the reference. The signer fingerprint identifies the embedded certificate. Neither check alone validates the signature or guarantees safe behavior. An attacker who controls a download page could also replace its checksum. Compare against a previously verified fingerprint or separately authenticated record when available.

## Release 26.12.1

These values apply only to [Finesse 26.12.1](https://github.com/DontDoMuch/Finesse/releases/tag/26.12.1). For other versions, use their own release evidence.

| Official download | SHA-256 |
| --- | --- |
| `BYOF-Finesse.cer` | `DFD146DA843AAA3CD5F0EDAED2D0BC10CF8AE1A28756733EC0315DE00F7F7BA6` |
| `Finesse-Verification.json` | `A3F557CF25C61DD3297DF70844AAE24A28EBB47D9F60575C2E94D742E01D981F` |
| `Finesse.exe` | `31E86BB1B78AE4C2D661A2B8930EF7C753C9CBD0E1F6CF347030DF7DB6C81590` |
| `SHA256SUMS.txt` | `BA32DA3CF4713A2A339B1DB57AC1122AB4B0E7AF561B56AAA182E34B996FABA3` |

The **Finesse.exe** row identifies the signed download. The **BYOF-Finesse.cer** row is also the expected signer certificate fingerprint. The **SHA256SUMS.txt** row identifies the checksum file itself. Open that file to see the executable hash.

The publisher is `CN=BYOF Finesse`. The release uses a self-signed certificate without a trusted timestamp. On a machine that did not trust the publisher, Windows returned `0x800B0109` (untrusted root). PowerShell may show `UnknownError` with that specific message. Do not treat every unknown error as an untrusted root.

Do not import the publisher certificate to silence a warning. The [local driver certificate](SECURITY.md#local-driver-certificate) serves a separate purpose.

### Source and build evidence

| Evidence | What to compare |
| --- | --- |
| [Exact source for the executable](https://github.com/DontDoMuch/Finesse/tree/8fe44c28c9313dccc5de936102dfb01612177422) | `8fe44c28c9313dccc5de936102dfb01612177422` |
| [Windows build run](https://github.com/DontDoMuch/Finesse/actions/runs/51804148414) | Both unsigned builds produced `21AB259D70022BBEEE8CAD58D189F2ACFB7079CBA68B220C3E0F5D627CBE0058`. |
| [Signed executable attestation](https://github.com/DontDoMuch/Finesse/attestations/86802852) | Check that the repository is `DontDoMuch/Finesse` and the subject digest matches the signed executable above. |

**Use the exact source link for this version.** GitHub’s automatic source archives for the 26.12.1 tag contain an earlier revision. The main branch can also change after publication.

Signing changes the file hash. Compare the unsigned digest only with build outputs. Separate builds on the same runner provide evidence of consistency within that environment. They do not establish reproducibility on other machines.

`Finesse-Verification.json` records the signing step. Compare `SourceCommit`, `SignedExecutableSha256`, `UnsignedExecutableSha256` and `CertificateSha256` with the values above. The publication flag records the state at signing time. The release page and subsequent attestation document publication and approval. The attestation does not independently verify the local signing process or physical device testing.

## Release verification policy

- Publish the exact compiled source revision and license. Distinguish pull request checks from builds of the approved source commit.
- Require a successful Windows build from a push or manual run in this repository. Compare separate unsigned builds before signing and record the build environment and hashes.
- Record physical acceptance separately with the device model and exact artifact tested.
- Restrict publisher signing to a manually approved operation. Keep the persistent signing key out of the repository, releases, installer and pull request workflows. Never use it for local driver catalogs.
- Verify the final signature and publish the signed file hash, public certificate, certificate fingerprint, verification record and build references. Finesse must never automatically trust its publisher certificate.
- Require maintainer approval before publication. Attest the exact signed file through the authorized release workflow and verify the result before claiming attestation. Never silently replace a published binary.

See the [security policy](SECURITY.md) for antivirus alerts, private reporting and certificate recovery.
