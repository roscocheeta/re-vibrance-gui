# Security Policy

## Supported Versions

Security fixes and updates are provided for the latest release line only:

| Version | Supported          |
| ------- | ------------------ |
| 1.0.x   | :white_check_mark: |
| < 1.0.0 | :x:                |

We recommend staying on the latest release using the built-in auto-updater or downloading from [GitHub Releases](https://github.com/roscocheeta/re-vibrance-gui/releases).

---

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues.**

Instead, please report them privately using GitHub's Private Vulnerability Reporting:

1. Navigate to the repository's **Security** tab on GitHub.
2. Click **Advisories** → **Report a vulnerability** (or open directly: [Report a security vulnerability](https://github.com/roscocheeta/re-vibrance-gui/security/advisories/new)).
3. Provide as much detail as possible:
   - Affected version(s) of ReVibranceGUI
   - Step-by-step reproduction instructions or proof-of-concept
   - Potential impact and any suggested mitigation

### Response Timeline

- **Acknowledgement:** Within 72 hours of submission.
- **Triage & Assessment:** Within 7 days, including severity evaluation and planned fix window.
- **Fix & Disclosure:** Patches are developed privately and released with a security advisory once verified.

---

## Security Architecture & Guarantees

ReVibranceGUI is designed as a minimal, local-only Windows utility with defense-in-depth protections:

- **Zero Telemetry & Minimal Network Access:** The application collects no analytics or telemetry. The only outbound network requests are read-only HTTPS calls to the GitHub Releases API (`api.github.com`) and GitHub release asset downloads (`github.com`) for update checks and optional user-initiated updates.
- **Cryptographic Update Verification (Fail-Closed):** The native in-app auto-updater requires a valid `.sha256` checksum asset for every release and fails closed if the checksum is missing, unreachable, malformed, or mismatched. Self-updating into write-protected directories (such as `Program Files`) is intentionally disallowed — the updater never self-elevates (`runas`) scripts from user-writable staging folders, eliminating local privilege escalation vectors.
- **Unsigned Binary Transparency:** As an independent open-source project, release binaries are not currently Authenticode-signed. All releases are built reproducibly via GitHub Actions directly from tagged source commits and published with verifiable `.sha256` checksums.
- **Safe Process Execution & URL Whitelisting:** All shell navigations validate `https://` or `http://` URI schemes before calling `Process.Start`. Executable and script paths used in Windows Startup registry keys (`HKCU\...\Run`) and updater helper invocations are explicitly quoted to prevent unquoted path vulnerabilities (CWE-428).
- **Atomic Local Persistence:** User settings (`%AppData%\ReVibranceGUI\settings.json`) are written atomically via temporary swap files and sanitized on load (rejecting UNC paths and enforcing strict field bounds).
- **Automated Security Pipeline:** Every commit and Pull Request is gated by:
  - Compile-time SAST via `SecurityCodeScan` and `WpfAnalyzers` (`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`)
  - Transitive dependency auditing via `.NET 10 <NuGetAudit>`
  - Secret scanning via **Gitleaks**
  - Semantic taint-tracking analysis via **GitHub CodeQL**

---

## Scope

### In Scope
- ReVibranceGUI application code (`ReVibranceGUI/`), including the auto-updater, settings sanitizer, game manifest scanners, and startup registry manager.
- Build, packaging, and CI/CD workflows (`.github/workflows/`).

### Out of Scope
- Vulnerabilities in third-party GPU vendor drivers (NVIDIA NVAPI, AMD ADL, Intel IGCL) or Windows OS components.
- Issues requiring pre-existing administrative or local code-execution privileges on the host machine.
