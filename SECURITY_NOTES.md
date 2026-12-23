# Security and antivirus false-positive notes

ProxyGate 1.5.1 hardening changes:

- The Windows build is published as a normal self-contained portable folder and ZIP, not a compressed self-extracting single-file bundle.
- Automatic background network activity is disabled by default. List downloads, GeoIP refresh, update checks, and automatic checks of newly imported proxies require explicit user opt-in. Manual actions remain available.
- Proxy checking defaults to four workers with a 100 ms per-worker delay.
- Update manifests and update binaries must use HTTPS. Update binaries must have a complete 64-character SHA-256 digest, which is verified before replacement.
- No obfuscation, anti-analysis, antivirus exclusions, or protection bypasses are used.

Authenticode signing is intentionally optional at build time because it requires a trusted code-signing certificate owned by the publisher. A self-signed certificate does not establish public publisher trust. Unsigned builds may still receive reputation or heuristic detections.

A clean build cannot guarantee that every endpoint-security product will accept the file. If Kaspersky still detects a build, submit that exact file and detection details to the Kaspersky Threat Intelligence Portal for reanalysis: https://opentip.kaspersky.com/
