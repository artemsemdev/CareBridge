# Security Policy

## Supported Versions

CareBridge is maintained as a reference implementation. Security fixes go to the default branch (`master`) and to the latest 2.1.x release.

| Version | Supported |
|---|---|
| `master` and the latest `v2.1.x` release | Yes |
| `v2.0.x` (`v2.0.0`, the rewrite's first stable release) | No |
| `v2.0.0-alpha.1` to `v2.0.0-alpha.7` (the pre-releases of the rewrite) | No |
| `v0.6-legacy` (archived .NET 9 baseline; .NET 9 is out of support) | No |
| Older commits and snapshots | No |

## Reporting a Vulnerability

Please do not report security vulnerabilities in public GitHub issues, pull requests, or discussions.

Use this process instead:

1. Use GitHub's [private vulnerability reporting](https://github.com/artemsemdev/CareBridge/security/advisories/new) for this repository (Security tab → **Report a vulnerability**). This is the preferred channel: the report opens a draft [security advisory](https://docs.github.com/code-security/security-advisories/working-with-repository-security-advisories/about-repository-security-advisories) that only you and the maintainers can see, where the fix can be discussed and developed in a private fork. Once the fix is released, the advisory can be published, with a CVE if one is warranted.
2. If private reporting is not available, contact the repository maintainer privately through the contact options on [@artemsemdev](https://github.com/artemsemdev).
3. Include a concise description, impact, affected components, reproduction steps, and any proposed mitigation.

Findings that the automated checks below already show in the public Security tab (for example a Dependabot alert for a published advisory) do not need a private report; a pull request that fixes them is welcome.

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

Repository settings:

- Secret scanning with push protection, Dependabot alerts, Dependabot security updates and private vulnerability reporting are enabled.
- `master` is protected by a repository ruleset: pull request required, linear history, no force pushes or deletion, conversations resolved before merge.

Automated checks ([CI/CD Pipeline, "Security workflows"](docs/deployment/ci-cd.md#security-workflows)):

| Check | Runs on | What it does |
|---|---|---|
| [CodeQL](.github/workflows/codeql.yml) | Pull requests, pushes to `master`, on demand | Static analysis of C#, the SPA's JavaScript/TypeScript and the GitHub Actions workflows (`security-extended` queries). Alerts appear in the Security tab. |
| [Dependency review](.github/workflows/dependency-review.yml) | Pull requests | Fails a pull request that adds a dependency with a known high or critical vulnerability, or one under a strong copyleft license (GPL, AGPL, SSPL). |
| [gitleaks](.github/workflows/gitleaks.yml) | Pull requests (their commits), pushes to `master` (full history) | Secret scan with the repository's rules (`.gitleaks.toml`), the same as the pre-commit hook. |
| [Trivy](.github/workflows/trivy.yml) | Pull requests, pushes to `master`, on demand | Filesystem scan for vulnerable NuGet and npm packages, secrets and misconfigurations. Fails on high or critical findings; every finding appears in the Security tab. Container images are scanned the same way once they exist. |
| [OpenSSF Scorecard](.github/workflows/scorecard.yml) | Pushes to `master`, branch protection changes, on demand | Rates the repository's supply-chain practices; results in the Security tab and on the README badge. |
| [Dependabot](.github/dependabot.yml) | Weekly | Grouped, labeled update pull requests for GitHub Actions pins, NuGet, npm, the dev container features and its base image, each after a 7-day release cooldown. |

Supply-chain rules for the workflows themselves:

- Every workflow runs with a read-only token (`permissions: contents: read`); a job gets a write permission only when it needs it (`security-events: write` to upload results to the Security tab, `id-token: write` for the Scorecard job only). No workflow uses repository secrets.
- Every action is pinned to a full commit SHA with a `# vX.Y.Z` comment. Scanner binaries (gitleaks, Trivy) are downloaded from their release pages and verified against a SHA-256 committed to the repository. Trivy's GitHub actions are deliberately not used: their tags were hijacked in March 2026 ([GHSA-69fq-xp46-6x23](https://github.com/advisories/GHSA-69fq-xp46-6x23)).

## Scope Notes

- This repository is a synthetic-data-only reference project, but security issues still matter because the code and infrastructure patterns may be reused elsewhere.
- Low-signal reports without a plausible security impact may be closed after review.
