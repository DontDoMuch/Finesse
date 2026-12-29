# Finesse 26.11.1 — Go 1 live FSR dispatch evidence

Date: 2026-12-01. Source: operator-pasted WinDbg output in the hardware validation conversation. This is a selected transcript excerpt, not an original debugger log or independently signed capture.

## Environment and scope

Legion Go 1 Z1 Extreme / Radeon 780M, secondary Windows installation. Previously reported driver 32.0.32015.16001, oem28.inf. Existing backend configuration, not a fresh integrated installer check. WinDbg 1.2611.4001.0. Game: Clair Obscur: Expedition 33, SandFall-Win64-Shipping.exe, DX12. No game binary replacement or MLFI changes requested. Game-specific fullscreen behavior is out of scope.

Previously observed native provider enumeration: 0xF5A5CA1E81001002 = 4.1.2 *; 0xF5A5CA1E00C01005 = 3.1.5; 0xF5A5CA1E00803004 = 2.3.4. The original enumeration artifact is not included here; this mapping is carried forward from the earlier test record. Pinned provider SHA-256: 95176889A16DFDC1F1DFF4C3C535301065F2DC1761519A0C92FE2067EDBC6218. Prior reported bundled upscaler version 4.0.2.44888, SHA-256 241E6E5E4D848424EB8EC9A6B22C43FE34CF0CF52D30002CA435BA42E53A9CA0. Hashes were not recomputed during this debugger capture.

## Selected live transcript

Addresses are session-specific; do not hardcode them in the installer.

```text
Breakpoint 0 hit
amd_fidelityfx_upscaler_dx12!ffxDispatch:
00007ffb`4a9f15f0 48895c2408 mov qword ptr [rsp+8],rbx
rcx=0000022c438542e8
rdx=0000022c2caf0fa8
1:035> dq @rdx L8
0000022c`2caf0fa8  00000000`00010001 00000000`00000000

Breakpoint 1 hit
amd_fidelityfx_upscaler_dx12!ffxDispatch+0x39:
00007ffb`4a9f1629 49ffe1 jmp r9
rcx=00007ffb4b66a9c0
r9=00007ffb4aa2cc60
1:035> dq @rcx L10
00007ffb`4b66a9c0  00007ffb`4b636158 f5a5ca1e`81001002
00007ffb`4b66a9d0  00007ffb`47f77eb0 00007ffb`43168590
00007ffb`4b66a9e0  00007ffb`43168680 00007ffb`43168840
00007ffb`4b66a9f0  00007ffb`43168630 00007ffb`43168ae0
00007ffb`4b66aa00  00007ffb`43168900 00000000`00000001
1:035> u @r9 L20
00007ffb`4aa2cc60 488b4140 mov rax,qword ptr [rcx+40h]
00007ffb`4aa2cc64 4c8bca mov r9,rdx
00007ffb`4aa2cc67 498bc9 mov rcx,r9
00007ffb`4aa2cc6a 498bd0 mov rdx,r8
00007ffb`4aa2cc6d 48ffe0 jmp rax
1:035> ba e 1 00007ffb`43168900
1:035> g
Breakpoint 2 hit
amdxcffx64+0x218900:
00007ffb`43168900 4881ece8010000 sub rsp,1E8h
rcx=0000022c438542e8
rdx=0000022c2caf0fa8
rip=00007ffb43168900
1:035> lm a @rip
00007ffb`42f50000 00007ffb`47f9a000 amdxcffx64 (export symbols)
C:\WINDOWS\System32\DriverStore\FileRepository\u0206030.inf_amd64_97e8e86744801f34\B026778\amdxcffx64.dll
1:035> dq @rdx L8
0000022c`2caf0fa8  00000000`00010001 00000000`00000000
1:035> k
00 000000f9`8a23f538 00007ff7`f3de10ce amdxcffx64+0x218900
01 000000f9`8a23f540 00007ff7`f3de5f02 SandFall_Win64_Shipping!ffxSetPrintMessageCallback+0x2fde
```

## Interpretation and acceptance

The game dispatch descriptor 0x10001 and context pointer are identical at entry and external dispatch. The routing object contains the previously enumerated 4.1.2 provider ID at +0x08; the forwarding function loads its dispatch pointer at +0x40. The hardware execution breakpoint proves entry into the installed external provider at RVA 0x218900. This is strong runtime evidence for FSR 4.1.2 provider selection and dispatch on this Go 1, rather than merely loading a DLL. It does not independently establish shader completion, exact shader precision/model, dispatch return code, performance improvement or universal game compatibility. Earlier telemetry reporting 4.0.2 may reflect the bundled interface; its semantics are not established.

Acceptance: Go 1 existing backend live provider selection and dispatch observed. Fresh integrated installer, post-reboot persistence, Go S physical validation and Adrenalin frontend toggle remain separate pending tests. Go 2 stays native. No production debugger dependency, hardcoded addresses, provider spoofing, MLFI change or automatic runtime verification claim. Installer configuration evidence must continue to distinguish configured state from observed game execution. No change to the archived driver or 26.11.2.
