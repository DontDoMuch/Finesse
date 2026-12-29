# Finesse engineering notes

For installation, see [the main guide](../README.md). For this branch, see [backup and recovery](Recovery.md).

## Current installer

[Universal](../Universal) contains the Windows installer, [build instructions](../Universal/README.md) and isolated checks. [Verification](../VERIFYING.md) identifies the source and hashes for the published build. The [Go 1 restart audit](26.12.1-go1-audit.md) applies only to the executable identified in that report.

## Earlier work

The [compatibility host](../Source) preserves earlier source and file formats. The [original engineering archive](https://github.com/DontDoMuch/Finesse/tree/e1562032ef7db0bac3067d8b43195534d3e25c5e/docs) retains the complete set of historical design notes, build commands, audits, file names and evidence at the revision where they were written. They describe older builds. Use the release verification page for current checks.

- [Go 1 acceptance record](FINESSE-26111-INTEGRATED-GO1-20261201.md)
- [Recording runtime](FINESSE-26111-DVR-RUNTIME-REPAIR.md)
- [FSR configuration](FINESSE-26111-FSR-BACKEND.md)
- [FSR observations on Go 1](FINESSE-26111-FSR-LIVE-GO1-20261201.md)
