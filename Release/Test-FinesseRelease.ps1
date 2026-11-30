#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$PublicCertificate,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedCertificateSha256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedExecutableSha256
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$exePath = (Get-Item -LiteralPath $Executable).FullName
$certPath = (Get-Item -LiteralPath $PublicCertificate).FullName
$actualFileHash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash
if ($actualFileHash -ine $ExpectedExecutableSha256) { throw 'Executable SHA-256 mismatch.' }
if ((Get-FileHash -LiteralPath $certPath -Algorithm SHA256).Hash -ine $ExpectedCertificateSha256) { throw 'Public certificate SHA-256 mismatch.' }
$sig = Get-AuthenticodeSignature -LiteralPath $exePath
if ($null -eq $sig.SignerCertificate -or $sig.SignatureType.ToString() -ne 'Authenticode') { throw 'Embedded Authenticode signature required.' }
$sha = [Security.Cryptography.SHA256]::Create()
try { $embeddedHash = [BitConverter]::ToString($sha.ComputeHash($sig.SignerCertificate.RawData)).Replace('-', '') }
finally { $sha.Dispose() }
if ($embeddedHash -ine $ExpectedCertificateSha256) { throw 'Embedded signer certificate SHA-256 mismatch.' }
# WinVerifyTrust checks the PE digest and signature. Accept only success or
# CERT_E_UNTRUSTEDROOT for this explicitly pinned self-signed identity.
# Do not install a certificate into any Windows trust store.
if (-not ('BYOFFinesse.ReleaseTrust' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace BYOFFinesse {
 public static class ReleaseTrust {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct FileInfo {
   public uint Size;
   [MarshalAs(UnmanagedType.LPWStr)] public string Path;
   public IntPtr File, Subject;
  }
  [StructLayout(LayoutKind.Sequential)]
  struct TrustData {
   public uint Size;
   public IntPtr Policy, Sip;
   public uint UI, Revocation, Choice;
   public IntPtr Info;
   public uint StateAction;
   public IntPtr StateData, Url;
   public uint Flags, Context;
   public IntPtr SignatureSettings;
  }
  [DllImport("wintrust.dll", ExactSpelling=true)]
  static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);
  public static int Verify(string path) {
   var file = new FileInfo { Size=(uint)Marshal.SizeOf(typeof(FileInfo)), Path=path };
   IntPtr pointer=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
   Marshal.StructureToPtr(file,pointer,false);
   var data=new TrustData { Size=(uint)Marshal.SizeOf(typeof(TrustData)), UI=2, Choice=1,
     Info=pointer, StateAction=1, Flags=0x1000 };
   var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
   try { return WinVerifyTrust(new IntPtr(-1),ref action,ref data); }
   finally {
    data.StateAction=2;
    WinVerifyTrust(new IntPtr(-1),ref action,ref data);
    Marshal.DestroyStructure(pointer,typeof(FileInfo));
    Marshal.FreeHGlobal(pointer);
   }
  }
 }
}
'@
}
$status = [BYOFFinesse.ReleaseTrust]::Verify($exePath)
$hex = '{0:X8}' -f $status
if ($hex -notin @('00000000','800B0109')) { throw "Authenticode verification failed: 0x$hex" }
if ($sig.Status.ToString() -notin @('Valid','NotTrusted','UnknownError')) { throw "Unexpected Authenticode status: $($sig.Status)" }
[pscustomobject]@{
    ExecutableSha256 = $actualFileHash
    CertificateSha256 = $embeddedHash
    AuthenticodeWinVerifyTrust = "0x$hex"
    WindowsPublicTrust = ($status -eq 0)
    SignatureStatus = $sig.Status.ToString()
}
