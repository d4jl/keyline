# Security Policy

Keyline is a local-only Windows input automation tool: it makes no network connections and stores configuration locally with Windows DPAPI.

## Reporting a vulnerability

Please do **not** open a public issue for security problems.

Use GitHub's private vulnerability reporting on this repository (**Security → Report a vulnerability**) so the report can be triaged before details are disclosed. Include:

- the Keyline version and Windows version,
- steps to reproduce,
- the expected and observed behavior,
- any relevant files or logs with personal information removed.

## Scope

Useful reports include path traversal or unsafe file handling in `.acmacro` / `.acprofile` imports, bypasses of the DPAPI-protected local storage boundary, unsafe input-injection behavior, and dependency vulnerabilities.

Please only test against your own machine and data. Do not test against accounts, applications, or systems you do not own or have permission to use.
