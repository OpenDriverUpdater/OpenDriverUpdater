# Security Policy

## Supported Versions

OpenDriverUpdater **has no released version yet**. Development happens on
`main`; pre-release artifacts (for example `v0.1.0-alpha.1`) are unsigned and
are intended for testing only. Do not rely on them on security-sensitive
systems.

| Version                     | Supported |
| --------------------------- | --------- |
| unreleased (`main`)         | Testing only — no security support |
| `0.1.0-alpha.1` pre-release | Not signed; manual verification via `SHA256SUMS.txt` |
| anything else               | No |

## Reporting a Vulnerability

- Report **privately** through GitHub: repository → **Security** tab →
  **Report a vulnerability**.
- Do **not** open a public issue for anything exploitable, especially around:
  - the driver install pipeline (`pnputil`),
  - download integrity,
  - Authenticode / catalog signature validation,
  - trust scoring and update recommendations.
- Expect an initial response within 7 days.
- Fixes are shipped first for `main`, then reflected in the next pre-release
  or release with a security note.

## In Scope

- The WinUI 3 desktop application.
- The `odu` CLI.
- The download/install pipeline and signature validation.

## Out of Scope (current)

- The static website (`Web/`): it is deployed separately and processes no
  user data server-side. If you found an issue in it, please still report it
  through GitHub issues.

## Clarification about historical security commits

Commit `9a29cb9` is the security hardening change for the Python release
builder. It replaced shell-interpolated command strings (`shell=True`) with
argument lists and `shell=False`.

Commit `068962d` was later given the same security commit title by mistake, but
it only changes `Web/index.html` (loading, markup, and motion behavior). It
does not change the driver installer or privileged process execution. The
website is static and does not execute operating-system commands.

The application’s privileged Windows commands are intentionally started with
explicit executable paths, `UseShellExecute=false`, and separate argument
lists. User-controlled paths are passed as arguments rather than concatenated
into a shell command. This clarification does not replace private reporting
for a newly discovered vulnerability.
