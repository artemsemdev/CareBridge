# Security Policy

## Supported Versions

CareBridge is maintained as a reference implementation. Security fixes go to the default branch (`master`) and to the latest v2 release.

| Version | Supported |
|---|---|
| `master` and the latest `v2.x` release (or the latest `v2.0.0-*` pre-release until v2.0.0 ships) | Yes |
| `v0.6-legacy` (archived .NET 9 baseline; .NET 9 is out of support) | No |
| Older commits and snapshots | No |

## Reporting a Vulnerability

Please do not report security vulnerabilities in public GitHub issues, pull requests, or discussions.

Use this process instead:

1. Use GitHub's [private vulnerability reporting](https://github.com/artemsemdev/CareBridge/security/advisories/new) for this repository (Security tab → **Report a vulnerability**). This is the preferred channel.
2. If private reporting is not available, contact the repository maintainer privately through the contact options on [@artemsemdev](https://github.com/artemsemdev).
3. Include a concise description, impact, affected components, reproduction steps, and any proposed mitigation.

## What to Report

Please report issues such as:

- Exposed secrets, credentials, tokens, or insecure secret-handling patterns.
- Authentication, authorization, or access-control flaws.
- Vulnerabilities in APIs, infrastructure configuration, or dependency handling.
- Disclosure of sensitive data, including accidental inclusion of real patient data or personally identifiable information.
- Supply-chain risks that materially affect the repository or its build process.

## Response Expectations

- Initial acknowledgment target: within 5 business days.
- Triage target: within 10 business days after acknowledgment.
- Remediation timing depends on severity, exploitability, and maintainer availability.

## Disclosure Policy

- Please give maintainers reasonable time to investigate and prepare a fix before public disclosure.
- If a secret or credential is exposed, revoke or rotate it immediately when possible and include that detail in the report.
- Once the issue is understood and addressed, maintainers may publish a summary so users can assess impact and upgrade guidance.

## Security Tooling in This Repository

- Secret scanning with push protection, Dependabot alerts and Dependabot security updates are enabled.
- `master` is protected by a repository ruleset: pull request required, linear history, no force pushes or deletion, conversations resolved before merge.
- The CI workflow runs with a read-only token (`permissions: contents: read`), pins every action to a full commit SHA and uses no repository secrets. Dependabot version updates keep the action pins, NuGet and npm packages current (see [CI/CD Pipeline](docs/deployment/ci-cd.md)).
- CodeQL, dependency review, gitleaks, Trivy and OpenSSF Scorecard workflows are added during the v2 rewrite (see [#45](https://github.com/artemsemdev/CareBridge/issues/45)).

## Scope Notes

- This repository is a synthetic-data-only reference project, but security issues still matter because the code and infrastructure patterns may be reused elsewhere.
- Low-signal reports without a plausible security impact may be closed after review.
