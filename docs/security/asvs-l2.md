# OWASP ASVS 5.0 Level 2 Checklist

**Document type:** Security record
**Status:** Living document. Update a row in the pull request that changes its evidence.
**Last updated:** 2026-12-05
**Related:** [#93](https://github.com/artemsemdev/CareBridge/issues/93), [Threat model](threat-model.md),
[Security and Compliance](../architecture/security-and-compliance.md)

CareBridge is assessed against **OWASP ASVS 5.0.0** (May 2025), the current version; 4.0.3 is superseded and its
numbering differs. Level 2 is every requirement of level 1 and 2: 253 requirements. The requirement
text is shortened (the full text is in the [standard](https://github.com/OWASP/ASVS/tree/v5.0.0/5.0)); the
numbers are ASVS 5.0's own (cite them as `v5.0.0-<id>`).

Status:

- **Met**: the evidence shows it. Where the evidence is an identity-provider or platform behaviour that this project
  does not test, the note says so.
- **Partial**: some of it is built; the note says what is missing (follow-ups F1 to F5 are in the
  [threat model](threat-model.md#6-follow-ups-not-fixed-in-93)).
- **N/A**: the feature the requirement is about does not exist (no uploads, no MFA, no GraphQL, no WebRTC...), or
  belongs entirely to the identity provider.
- **Risk-accepted**: not met, accepted with the reason given (and in the threat model's accepted risks).

## Tally

| | Met | Partial | N/A | Risk-accepted | Total |
|---|---|---|---|---|---|
| V1 Encoding and Sanitization | 15 | 0 | 12 | 0 | 27 |
| V2 Validation and Business Logic | 7 | 4 | 0 | 0 | 11 |
| V3 Web Frontend Security | 17 | 1 | 1 | 0 | 19 |
| V4 API and Web Service | 6 | 0 | 3 | 1 | 10 |
| V5 File Handling | 3 | 0 | 6 | 0 | 9 |
| V6 Authentication | 10 | 0 | 18 | 7 | 35 |
| V7 Session Management | 13 | 2 | 1 | 2 | 18 |
| V8 Authorization | 3 | 1 | 3 | 0 | 7 |
| V9 Self-contained Tokens | 7 | 0 | 0 | 0 | 7 |
| V10 OAuth and OIDC | 20 | 1 | 8 | 0 | 29 |
| V11 Cryptography | 9 | 3 | 2 | 0 | 14 |
| V12 Secure Communication | 6 | 2 | 1 | 0 | 9 |
| V13 Configuration | 11 | 1 | 0 | 1 | 13 |
| V14 Data Protection | 5 | 4 | 0 | 0 | 9 |
| V15 Secure Coding and Architecture | 7 | 6 | 0 | 0 | 13 |
| V16 Security Logging and Error Handling | 9 | 7 | 0 | 0 | 16 |
| V17 WebRTC | 0 | 0 | 7 | 0 | 7 |
| **All** | **148** | **32** | **62** | **11** | **253** |

Of the 191 applicable requirements, 148 are met, 32 partially met and 11 not met by
accepted decision. The partial ones are mostly documentation (data classification, logging and cryptographic
inventories), security event logging (F1) and session management features of a multi-user product (F3).

## V1 Encoding and Sanitization

### V1.1 Encoding and Sanitization Architecture

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 1.1.1 | 2 | Input is decoded or unescaped into a canonical form only once, it is only decoded when encoded data in that form is expected, and that this is done before processing the… | Met | No application-level decoding: Kestrel, routing and System.Text.Json decode once, before validation. |
| 1.1.2 | 2 | The application performs output encoding and escaping either as a final step before being used by the interpreter for which it is intended or by the interpreter itself. | Met | Encoding at the sink: React escapes JSX text and attributes, EF Core parameters, Scriban renders plain text, the audit CSV escapes on write ([csv-tests]). |

### V1.2 Injection Prevention

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 1.2.1 | 1 | Output encoding for an HTTP response, HTML document, or XML document is relevant for the context required, such as encoding the relevant characters for HTML elements… | Met | HTML only from React (escaped), JSON only from System.Text.Json, headers set through the framework's typed APIs. |
| 1.2.2 | 1 | When dynamically building URLs, untrusted data is encoded according to its context (e.g., URL encoding or base64url encoding for query or path parameters). Ensure that… | Met | The SPA calls generated API clients (path parameters encoded); links from data must be local ([spa-session], `isLocalUrl` in the notification list). |
| 1.2.3 | 1 | Output encoding or escaping is used when dynamically building JavaScript content (including JSON), to avoid changing the message or document structure (to avoid… | Met | No hand-built JavaScript or JSON: System.Text.Json and `JSON.stringify` only. |
| 1.2.4 | 1 | Data selection or database queries (e.g., SQL, HQL, NoSQL, Cypher) use parameterized queries, ORMs, entity frameworks, or are otherwise protected from SQL Injection and… | Met | EF Core LINQ everywhere; the few raw statements (Insights projections) are constants with `NpgsqlParameter`s. |
| 1.2.5 | 1 | The application protects against OS command injection and that operating system calls use parameterized OS queries or use contextual command line output encoding. | N/A | No runtime code starts a process or builds a shell command. |
| 1.2.6 | 2 | The application protects against LDAP injection vulnerabilities, or that specific security controls to prevent LDAP injection have been implemented. | N/A | No LDAP. |
| 1.2.7 | 2 | The application is protected against XPath injection attacks by using query parameterization or precompiled queries. | N/A | No XPath. |
| 1.2.8 | 2 | LaTeX processors are configured securely (such as not using the "--shell-escape" flag) and an allowlist of commands is used to prevent LaTeX injection attacks. | N/A | No LaTeX. |
| 1.2.9 | 2 | The application escapes special characters in regular expressions (typically using a backslash) to prevent them from being misinterpreted as metacharacters. | Met | No regular expression is built from user input. |

### V1.3 Sanitization

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 1.3.1 | 1 | All untrusted HTML input from WYSIWYG editors or similar is sanitized using a well-known and secure HTML sanitization library or framework feature. | N/A | No rich-text (HTML) input. |
| 1.3.2 | 1 | The application avoids the use of eval() or other dynamic code execution features such as Spring Expression Language (SpEL). Where there is no alternative, any user… | Met | No `eval`, `new Function` or `innerHTML` in `src/Frontend/src`; CSP `script-src 'self'` ([headers]); no dynamic code in the services. |
| 1.3.3 | 2 | Data being passed to a potentially dangerous context is sanitized beforehand to enforce safety measures, such as only allowing characters which are safe for this context… | Met | Data reaching a spreadsheet is escaped ([csv-tests]); e-mail is built with MimeKit ([smtp]); logs are structured. |
| 1.3.4 | 2 | User-supplied Scalable Vector Graphics (SVG) scriptable content is validated or sanitized to contain only tags and attributes (such as draw graphics) that are safe for… | N/A | No user-supplied SVG (no uploads). |
| 1.3.5 | 2 | The application sanitizes or disables user-supplied scriptable or expression template language content, such as Markdown, CSS or XSL stylesheets, BBCode, or similar. | N/A | No user-supplied Markdown, CSS or other template content. |
| 1.3.6 | 2 | The application protects against Server-side Request Forgery (SSRF) attacks, by validating untrusted data against an allowlist of protocols, domains, paths and ports and… | Met | No request goes to a URL taken from user input: the BFF calls only the configured authority and the contexts' configured addresses ([proxy-routes]); the demo sign-in's form fill (#100, local demo runs only) refuses any URL, redirect or form action off the authority's origin ([demo-agent], threat model T-E2-12); the contexts make no outbound HTTP calls. |
| 1.3.7 | 2 | The application protects against template injection attacks by not allowing templates to be built based on untrusted input. Where there is no alternative, any untrusted… | Met | E-mail templates are embedded resources, checked at start-up and rendered with strict variables ([templates]); none is built from input. |
| 1.3.8 | 2 | The application appropriately sanitizes untrusted input before use in Java Naming and Directory Interface (JNDI) queries and that JNDI is configured securely to prevent… | N/A | No JNDI (.NET). |
| 1.3.9 | 2 | The application sanitizes content before it is sent to memcache to prevent injection attacks. | N/A | No memcache. |
| 1.3.10 | 2 | Format strings which might resolve in an unexpected or malicious way when used are sanitized before being processed. | Met | Log messages are constant templates (`LoggerMessage` source generators); user data only as arguments. |
| 1.3.11 | 2 | The application sanitizes user input before passing to mail systems to protect against SMTP or IMAP injection. | Met | Recipients come from configuration and are validated; MimeKit builds the message ([smtp], [routing-policy]). |

### V1.4 Memory, String, and Unmanaged Code

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 1.4.1 | 2 | The application uses memory-safe string, safer memory copy and pointer arithmetic to detect or prevent stack, buffer, or heap overflows. | N/A | Managed code only (.NET, TypeScript); no `unsafe` code or native interop in the application. |
| 1.4.2 | 2 | Sign, range, and input validation techniques are used to prevent integer overflows. | Met | Numeric inputs are range-checked: page size 1 to 100, observation values within plausible ranges, batches of 1 to 500 ([obs-request], [obs-batch]). |
| 1.4.3 | 2 | Dynamically allocated memory and resources are released, and that references or pointers to freed memory are removed or set to null to prevent dangling pointers and… | N/A | Managed memory (garbage-collected). |

### V1.5 Safe Deserialization

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 1.5.1 | 1 | The application configures XML parsers to use a restrictive configuration and that unsafe features such as resolving external entities are disabled to prevent XML… | N/A | No XML is parsed from untrusted input. |
| 1.5.2 | 2 | Deserialization of untrusted data enforces safe input handling, such as using an allowlist of object types or restricting client-defined object types, to prevent… | Met | System.Text.Json into fixed request records, no polymorphic type names from input; messages map to known contract types and unknown ones are dead-lettered ([messaging]). |

## V2 Validation and Business Logic

### V2.1 Validation and Business Logic Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 2.1.1 | 1 | The application's documentation defines input validation rules for how to check the validity of data items against an expected structure. This could be common data… | Met | The OpenAPI contracts state types, formats, lengths and ranges for every request ([openapi]); [api-conventions]. |
| 2.1.2 | 2 | The application's documentation defines how to validate the logical and contextual consistency of combined data items, such as checking that suburb and ZIP code match. | Partial | Cross-field rules (for example the case lifecycle, milestone order) are described in the context READMEs (for example [care management][care-management-readme]) and the domain code, not as one validation specification. |
| 2.1.3 | 2 | Expectations for business logic limits and validations are documented, including both per-user and globally across the application. | Partial | Limits are documented where they are built (BFF rate and size limits in [bff-readme], page and batch sizes in the contracts) but not collected per user and globally. |

### V2.2 Input Validation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 2.2.1 | 1 | Input is validated to enforce business or functional expectations for that input. This should either use positive validation against an allow list of values, patterns… | Met | DataAnnotations plus domain factories validate every request; 400 ProblemDetails names each field (`OpenCase_InvalidField_Returns400NamingTheField`, [opencase-tests]). |
| 2.2.2 | 1 | The application is designed to enforce input validation at a trusted service layer. While client-side validation improves usability and should be encouraged, it must not… | Met | Validation runs in the context APIs; the SPA's checks are convenience only. |
| 2.2.3 | 2 | The application ensures that combinations of related data items are reasonable according to the pre-defined rules. | Met | Domain rules check combinations (dates, transitions, units against codes, [obs-request]) and answer 400 or 409. |

### V2.3 Business Logic Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 2.3.1 | 1 | The application will only process business logic flows for the same user in the expected sequential step order and without skipping steps. | Met | State machines in the domains refuse out-of-order steps with 409 ([domain-problems]). |
| 2.3.2 | 2 | Business logic limits are implemented per the application's documentation to avoid business logic flaws being exploited. | Partial | Implemented limits: rate and body limits in the BFF, batch and page sizes, one open alert per rule (de-duplication); no per-user quotas (see 2.1.3). |
| 2.3.3 | 2 | Transactions are being used at the business logic level such that either a business logic operation succeeds in its entirety or it is rolled back to the previous correct… | Met | One transaction per command: EF Core changes and the outbox message commit together (Wolverine `AutoApplyTransactions`, [messaging]). |
| 2.3.4 | 2 | Business logic level locking mechanisms are used to ensure that limited quantity resources (such as theater seats or delivery slots) cannot be double-booked by… | Met | Optimistic concurrency on PostgreSQL `xmin` with `If-Match` (428/412) on every transition ([concurrency], [if-match]). |

### V2.4 Anti-automation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 2.4.1 | 2 | Anti-automation controls are in place to protect against excessive calls to application functions that could lead to data exfiltration, garbage-data creation, quota… | Partial | Per-user fixed-window limit on `/api`, `/fhir` and `/bff` in the BFF ([rate-limit], [rate-tests]); no per-function limits in the contexts. |

## V3 Web Frontend Security

### V3.2 Unintended Content Interpretation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 3.2.1 | 1 | Security controls are in place to prevent browsers from rendering content or functionality in HTTP responses in an incorrect context (e.g., when an API, a user-uploaded… | Met | `X-Content-Type-Options: nosniff`, CSP and CORP on every response; APIs answer JSON with a JSON content type ([headers], [spa-tests]). |
| 3.2.2 | 1 | Content intended to be displayed as text, rather than rendered as HTML, is handled using safe rendering functions (such as createTextNode or textContent) to prevent… | Met | React renders data as text nodes; no HTML injection APIs are used. |

### V3.3 Cookie Setup

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 3.3.1 | 1 | Cookies have the 'Secure' attribute set, and if the '\__Host-' prefix is not used for the cookie name, the '__Secure-' prefix must be used for the cookie name. | Met | Session cookie `__Host-carebridge-session`, `Secure`; the sign-in's correlation and nonce cookies `__Secure-carebridge.*` (#93) ([session-tests]: `Login_SetsTheCorrelationAndNonceCookies_WithTheSecurePrefix`). |
| 3.3.2 | 2 | Each cookie's 'SameSite' attribute value is set according to the purpose of the cookie, to limit exposure to user interface redress attacks and browser-based request… | Met | Session `SameSite=Strict`; correlation and nonce `Lax`, needed for the top-level redirect back from the identity provider ([bff-auth]). |
| 3.3.3 | 2 | Cookies have the '__Host-' prefix for the cookie name unless they are explicitly designed to be shared with other hosts. | Partial | The session cookie has `__Host-`; the correlation and nonce cookies are scoped to the callback path, which `__Host-` forbids, so they use `__Secure-`. |
| 3.3.4 | 2 | If the value of a cookie is not meant to be accessible to client-side scripts (such as a session token), the cookie must have the 'HttpOnly' attribute set and the same… | Met | All BFF cookies are `HttpOnly`; tokens never reach the browser ([session-tests]). |

### V3.4 Browser Security Mechanism Headers

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 3.4.1 | 1 | A Strict-Transport-Security header field is included on all responses to enforce an HTTP Strict Transport Security (HSTS) policy. A maximum age of at least 1 year must… | Met | `max-age=31536000; includeSubDomains` outside Development (#93, [bff-hosting], `SpaResponses_CarryTheSecurityHeaders_AndHsts`). Not sent for loopback hosts, so the local ZAP scan reports it missing. |
| 3.4.2 | 1 | The Cross-Origin Resource Sharing (CORS) Access-Control-Allow-Origin header field is a fixed value by the application, or if the Origin HTTP request header field value… | Met | No CORS policy: no `Access-Control-Allow-Origin` is ever sent. |
| 3.4.3 | 2 | HTTP responses include a Content-Security-Policy response header field which defines directives to ensure the browser only loads and executes trusted content or… | Met | Global CSP with `object-src 'none'`, `base-uri 'none'`, `script-src 'self'` ([headers], [spa-tests]); `style-src 'unsafe-inline'` accepted (threat model R5). |
| 3.4.4 | 2 | All HTTP responses contain an 'X-Content-Type-Options: nosniff' header field. This instructs browsers not to use content sniffing and MIME type guessing for the given… | Met | On every response, proxied ones included ([spa-tests]). |
| 3.4.5 | 2 | The application sets a referrer policy to prevent leakage of technically sensitive data to third-party services via the 'Referer' HTTP request header field. This can be… | Met | `Referrer-Policy: no-referrer` ([spa-tests]). |
| 3.4.6 | 2 | The web application uses the frame-ancestors directive of the Content-Security-Policy header field for every HTTP response to ensure that it cannot be embedded by… | Met | `frame-ancestors 'none'` on every response ([spa-tests]). |

### V3.5 Browser Origin Separation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 3.5.1 | 1 | If the application does not rely on the CORS preflight mechanism to prevent disallowed cross-origin requests to use sensitive functionality, these requests are validated… | Met | The only request to sensitive functionality that cannot carry `X-CSRF`, the live hub's WebSocket upgrade, must come from the BFF's own `Origin` ([csrf], [livehub-tests]). |
| 3.5.2 | 1 | If the application relies on the CORS preflight mechanism to prevent disallowed cross-origin use of sensitive functionality, it is not possible to call the functionality… | Met | Every `/api`, `/fhir` and `/bff` request needs the custom `X-CSRF` header, which forces a preflight that the BFF never grants ([csrf], [csrf-tests]). |
| 3.5.3 | 1 | HTTP requests to sensitive functionality use appropriate HTTP methods such as POST, PUT, PATCH, or DELETE, and not methods defined by the HTTP specification as "safe"… | Met | Changes use POST, PUT, PATCH or DELETE; logout and the demo sign-in (#100) are POSTs; the GET navigations (`/bff/login`, the end-session redirect) act on no existing session. |
| 3.5.4 | 2 | Separate applications are hosted on different hostnames to leverage the restrictions provided by same-origin policy, including how documents or scripts loaded by one… | Met | The BFF's origin serves only CareBridge; Keycloak and the Aspire dashboard have their own origins. |
| 3.5.5 | 2 | Messages received by the postMessage interface are discarded if the origin of the message is not trusted, or if the syntax of the message is invalid. | N/A | No `postMessage` listeners. |

### V3.7 Other Browser Security Considerations

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 3.7.1 | 2 | The application only uses client-side technologies which are still supported and considered secure. Examples of technologies which do not meet this requirement include… | Met | React, TypeScript and standard browser APIs only; no plug-ins. |
| 3.7.2 | 2 | The application will only automatically redirect the user to a different hostname or domain (which is not controlled by the application) where the destination appears on… | Met | Redirects go to a local `returnUrl` or to the configured identity provider only ([bff-paths] `IsLocalUrl`). |

## V4 API and Web Service

### V4.1 Generic Web Service Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 4.1.1 | 1 | Every HTTP response with a message body contains a Content-Type header field that matches the actual content of the response, including the charset parameter to specify… | Met | JSON responses carry `charset=utf-8`; the SPA's text files name `charset=utf-8` (#93, `TextFiles_NameTheirCharset`). `application/problem+json` carries none; JSON is UTF-8 by definition (RFC 8259). |
| 4.1.2 | 2 | Only user-facing endpoints (intended for manual web-browser access) automatically redirect from HTTP to HTTPS, while other services or endpoints do not implement… | Risk-accepted | Container Apps ingress (`allowInsecure: false`) redirects every HTTP request to HTTPS, the API's included. The API's only client is the SPA on the HSTS-protected HTTPS origin. |
| 4.1.3 | 2 | Any HTTP header field used by the application and set by an intermediary layer, such as a load balancer, a web proxy, or a backend-for-frontend service, cannot be… | Met | YARP sets (overwrites) `X-Forwarded-*` on the hop to the contexts; the contexts do not use forwarded headers. See threat model R8 for the BFF itself in Azure. |

### V4.2 HTTP Message Structure Validation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 4.2.1 | 2 | All application components (including load balancers, firewalls, and application servers) determine boundaries of incoming HTTP messages using the appropriate mechanism… | Met | Kestrel and YARP frame HTTP/1.1 and HTTP/2 messages themselves and reject ambiguous `Content-Length`/`Transfer-Encoding`; no custom parsing. |

### V4.3 GraphQL

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 4.3.1 | 2 | A query allowlist, depth limiting, amount limiting, or query cost analysis is used to prevent GraphQL or data layer expression Denial of Service (DoS) as a result of… | N/A | No GraphQL. |
| 4.3.2 | 2 | GraphQL introspection queries are disabled in the production environment unless the GraphQL API is meant to be used by other parties. | N/A | No GraphQL. |

### V4.4 WebSocket

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 4.4.1 | 1 | WebSocket over TLS (WSS) is used for all WebSocket connections. | Met | The hub is on the HTTPS origin (`wss:`); CSP `upgrade-insecure-requests`. |
| 4.4.2 | 2 | During the initial HTTP WebSocket handshake, the Origin header field is checked against a list of origins allowed for the application. | Met | `Origin` must equal the BFF's origin on the upgrade ([csrf], [livehub-tests]). |
| 4.4.3 | 2 | If the application's standard session management cannot be used, dedicated tokens are being used for this, which comply with the relevant Session Management security… | N/A | The hub uses the standard cookie session. |
| 4.4.4 | 2 | Dedicated WebSocket session management tokens are initially obtained or validated through the previously authenticated HTTPS session when transitioning an existing HTTPS… | Met | `negotiate` needs the session and `X-CSRF` ([csrf]). |

## V5 File Handling

### V5.1 File Handling Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 5.1.1 | 2 | The documentation defines the permitted file types, expected file extensions, and maximum size (including unpacked size) for each upload feature. Additionally, ensure… | N/A | No file upload. |

### V5.2 File Upload and Content

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 5.2.1 | 1 | The application will only accept files of a size which it can process without causing a loss of performance or a denial of service attack. | N/A | No file upload; request bodies are capped at 1 MiB in the BFF ([size-limit]). |
| 5.2.2 | 1 | When the application accepts a file, either on its own or within an archive such as a zip file, it checks if the file extension matches an expected file extension and… | N/A | No file upload. |
| 5.2.3 | 2 | The application checks compressed files (e.g., zip, gz, docx, odt) against maximum allowed uncompressed size and against maximum number of files before uncompressing the… | N/A | No archives are accepted. |

### V5.3 File Storage

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 5.3.1 | 1 | Files uploaded or generated by untrusted input and stored in a public folder, are not executed as server-side program code when accessed directly with an HTTP request. | N/A | No uploaded files are stored. |
| 5.3.2 | 1 | When the application creates file paths for file operations, instead of user-submitted filenames, it uses internally generated or trusted data, or if user-submitted… | Met | No file path is built from input; the SPA's files come from a fixed root through `PhysicalFileProvider`, which refuses paths outside it ([spa-hosting]). |

### V5.4 File Download

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 5.4.1 | 2 | The application validates or ignores user-submitted filenames, including in a JSON, JSONP, or URL parameter and specifies a filename in the Content-Disposition header… | Met | The only download, the audit CSV, has a fixed name built from the case id GUID ([audit-export]). |
| 5.4.2 | 2 | File names served (e.g., in HTTP response header fields or email attachments) are encoded or sanitized (e.g., following RFC 6266) to preserve document structure and… | Met | Same: `audit-trail-{caseId}.csv`, no user text. |
| 5.4.3 | 2 | Files obtained from untrusted sources are scanned by antivirus scanners to prevent serving of known malicious content. | N/A | No files from untrusted sources are served. |

## V6 Authentication

### V6.1 Authentication Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.1.1 | 1 | Application documentation defines how controls such as rate limiting, anti-automation, and adaptive response, are used to defend against attacks such as credential… | Met | Threat model T-E4-1: Keycloak brute-force detection and password policy (#93, [realm]), the BFF's rate limit, Entra External ID's smart lockout in Azure. |
| 6.1.2 | 2 | A list of context-specific words is documented in order to prevent their use in passwords. The list could include permutations of organization names, product names… | Risk-accepted | No context-specific word list: passwords belong to the identity provider and the four demo personas have generated 24-character passwords (threat model R1). |
| 6.1.3 | 2 | If the application includes multiple authentication pathways, these are all documented together with the security controls and authentication strength which must be… | Met | People: OIDC through the BFF; machines: client credentials for the device simulator only ([identity-doc], threat model E8). The demo's one-click sign-in (#100) is the same OIDC code flow with the BFF filling in the login form for a synthetic persona, in a local `Development` run with Keycloak only, documented in [bff-readme] and the threat model (T-E2-10 to T-E2-12, T-E4-5, R13). |

### V6.2 Password Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.2.1 | 1 | User set passwords are at least 8 characters in length although a minimum of 15 characters is strongly recommended. | Met | Keycloak policy `length(15)` (#93, [realm]); generated persona passwords have 24 characters ([identity-hosting]). |
| 6.2.2 | 1 | Users can change their password. | N/A | Password management belongs to the identity provider (Keycloak account console, Entra External ID); CareBridge has no password functions. |
| 6.2.3 | 1 | Password change functionality requires the user's current and new password. | N/A | As 6.2.2. |
| 6.2.4 | 1 | Passwords submitted during account registration or password change are checked against an available set of, at least, the top 3000 passwords which match the… | Risk-accepted | No common-password check in the local Keycloak realm (it needs a word-list file); synthetic accounts with generated passwords. |
| 6.2.5 | 1 | Passwords of any composition can be used, without rules limiting the type of characters permitted. There must be no requirement for a minimum number of upper or lower… | Met | The realm's policy has no composition rules ([realm]). |
| 6.2.6 | 1 | Password input fields use type=password to mask the entry. Applications may allow the user to temporarily view the entire masked password, or the last typed character of… | N/A | The identity provider's form (Keycloak, Entra) masks the field; CareBridge renders no password field. |
| 6.2.7 | 1 | "paste" functionality, browser password helpers, and external password managers are permitted. | N/A | As 6.2.6. |
| 6.2.8 | 1 | The application verifies the user's password exactly as received from the user, without any modifications such as truncation or case transformation. | N/A | As 6.2.6. |
| 6.2.9 | 2 | Passwords of at least 64 characters are permitted. | Met | `maxLength(128)` ([realm]). |
| 6.2.10 | 2 | A user's password stays valid until it is discovered to be compromised or the user rotates it. The application must not require periodic credential rotation. | Met | No forced expiry in the realm's policy. |
| 6.2.11 | 2 | The documented list of context specific words is used to prevent easy to guess passwords being created. | Risk-accepted | As 6.1.2. |
| 6.2.12 | 2 | Passwords submitted during account registration or password changes are checked against a set of breached passwords. | Risk-accepted | No breached-password check locally (Keycloak has none built in); Entra External ID applies its own. |

### V6.3 General Authentication Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.3.1 | 1 | Controls to prevent attacks such as credential stuffing and password brute force are implemented according to the application's security documentation. | Met | As 6.1.1 (#93). |
| 6.3.2 | 1 | Default user accounts (e.g., "root", "admin", or "sa") are not present in the application or are disabled. | Risk-accepted | Keycloak's bootstrap `admin` (master realm) and PostgreSQL's `postgres` exist locally, each with a generated password parameter; neither exists in Azure (Keycloak is not published; PostgreSQL uses Entra authentication). |
| 6.3.3 | 2 | Either a multi-factor authentication mechanism or a combination of single-factor authentication mechanisms, must be used in order to access the application. For L3, one… | Risk-accepted | No MFA for the demo personas (threat model R1). |
| 6.3.4 | 2 | If the application includes multiple authentication pathways, there are no undocumented pathways and that security controls and authentication strength are enforced… | Met | No other path: deny by default in the BFF and every context, machine clients allow-listed per API ([jwt], [machine-tests]). The demo sign-in (#100) is documented (6.1.3), not mapped unless turned on, and refused by the BFF outside `Development` with Keycloak ([demo-tests]). |

### V6.4 Authentication Factor Lifecycle and Recovery

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.4.1 | 1 | System generated initial passwords or activation codes are securely randomly generated, follow the existing password policy, and expire after a short period of time or… | Risk-accepted | Persona passwords are generated (CSPRNG, 24 characters) but do not expire: they are the demo's standing accounts. |
| 6.4.2 | 1 | Password hints or knowledge-based authentication (so-called "secret questions") are not present. | Met | No hints or secret questions. |
| 6.4.3 | 2 | A secure process for resetting a forgotten password is implemented, that does not bypass any enabled multi-factor authentication mechanisms. | N/A | Self-service reset is off (`resetPasswordAllowed: false`); in Entra the user flow owns it. |
| 6.4.4 | 2 | If a multi-factor authentication factor is lost, evidence of identity proofing is performed at the same level as during enrollment. | N/A | No MFA. |

### V6.5 General Multi-factor authentication requirements

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.5.1 | 2 | Lookup secrets, out-of-band authentication requests or codes, and time-based one-time passwords (TOTPs) are only successfully usable once. | N/A | No MFA (6.5.x). |
| 6.5.2 | 2 | When being stored in the application's backend, lookup secrets with less than 112 bits of entropy (19 random alphanumeric characters or 34 random digits) are hashed with… | N/A | No MFA. |
| 6.5.3 | 2 | Lookup secrets, out-of-band authentication code, and time-based one-time password seeds, are generated using a Cryptographically Secure Pseudorandom Number Generator… | N/A | No MFA. |
| 6.5.4 | 2 | Lookup secrets and out-of-band authentication codes have a minimum of 20 bits of entropy (typically 4 random alphanumeric characters or 6 random digits is sufficient). | N/A | No MFA. |
| 6.5.5 | 2 | Out-of-band authentication requests, codes, or tokens, as well as time-based one-time passwords (TOTPs) have a defined lifetime. Out of band requests must have a maximum… | N/A | No MFA. |

### V6.6 Out-of-Band authentication mechanisms

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.6.1 | 2 | Authentication mechanisms using the Public Switched Telephone Network (PSTN) to deliver One-time Passwords (OTPs) via phone or SMS are offered only when the phone number… | N/A | No out-of-band authentication. |
| 6.6.2 | 2 | Out-of-band authentication requests, codes, or tokens are bound to the original authentication request for which they were generated and are not usable for a previous or… | N/A | No out-of-band authentication. |
| 6.6.3 | 2 | A code based out-of-band authentication mechanism is protected against brute force attacks by using rate limiting. Consider also using a code with at least 64 bits of… | N/A | No out-of-band authentication. |

### V6.8 Authentication with an Identity Provider

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 6.8.1 | 2 | If the application supports multiple identity providers (IdPs), the user's identity cannot be spoofed via another supported identity provider (eg. by using the same user… | N/A | One identity provider per environment (Keycloak or Entra External ID, never both). |
| 6.8.2 | 2 | The presence and integrity of digital signatures on authentication assertions (for example on JWTs or SAML assertions) are always validated, rejecting any assertions… | Met | The OIDC handler validates the ID token's signature; every API validates the access token's RS256 signature ([jwt], [zerotrust-tests]). |
| 6.8.3 | 2 | SAML assertions are uniquely processed and used only once within the validity period to prevent replay attacks. | N/A | No SAML. |
| 6.8.4 | 2 | If an application uses a separate Identity Provider (IdP) and expects specific authentication strength, methods, or recentness for specific functions, the application… | N/A | No function requires a specific authentication strength. |

## V7 Session Management

### V7.1 Session Management Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.1.1 | 2 | The user's session inactivity timeout and absolute maximum session lifetime are documented, are appropriate in combination with other controls, and that the… | Met | Idle 30 minutes, absolute 8 hours, with the reasoning in [adr-018] §1 and [security-doc]; the realm's SSO session uses the same values ([realm]). |
| 7.1.2 | 2 | The documentation defines how many concurrent (parallel) sessions are allowed for one account as well as the intended behaviors and actions to be taken when the maximum… | Met | Documented in the threat model (T-E3-3, F3): parallel sessions are not limited; each is its own server-side session. |
| 7.1.3 | 2 | All systems that create and manage user sessions as part of a federated identity management ecosystem (such as SSO systems) are documented along with controls to… | Met | [identity-doc]: Keycloak locally, Entra External ID in Azure; session ends at the IdP on logout (RP-initiated) and when a refresh is refused. |

### V7.2 Fundamental Session Management Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.2.1 | 1 | The application performs all session token verification using a trusted, backend service. | Met | The BFF resolves every session from its own store ([ticketstore]). |
| 7.2.2 | 1 | The application uses either self-contained or reference tokens that are dynamically generated for session management, i.e. not using static API secrets and keys. | Met | Random per-session reference tokens; no static keys. |
| 7.2.3 | 1 | If reference tokens are used to represent user sessions, they are unique and generated using a cryptographically secure pseudo-random number generator (CSPRNG) and… | Met | 32 bytes from `RandomNumberGenerator` ([ticketstore]). |
| 7.2.4 | 1 | The application generates a new session token on user authentication, including re-authentication, and terminates the current session token. | Met | Every sign-in stores a new ticket under a new key; logout deletes it ([session-tests]). |

### V7.3 Session Timeout

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.3.1 | 2 | There is an inactivity timeout such that re-authentication is enforced according to risk analysis and documented security decisions. | Met | 30-minute sliding idle timeout ([bff-auth]). |
| 7.3.2 | 2 | There is an absolute maximum session lifetime such that re-authentication is enforced according to risk analysis and documented security decisions. | Met | 8-hour absolute lifetime ([bff-auth]). |

### V7.4 Session Termination

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.4.1 | 1 | When session termination is triggered (such as logout or expiration), the application disallows any further use of the session. For reference tokens or stateful… | Met | Logout deletes the server-side session, so a copy of the cookie stops working (`Logout_DeletesTheServerSession_SoACopyOfTheOldCookieNoLongerWorks`). |
| 7.4.2 | 1 | The application terminates all active sessions when a user account is disabled or deleted (such as an employee leaving the company). | Partial | A disabled user's session ends at the next token refresh or exchange, within one access-token lifetime (5 minutes) (threat model T-E3-3); no immediate termination. |
| 7.4.3 | 2 | The application gives the option to terminate all other active sessions after a successful change or removal of any authentication factor (including password change via… | Risk-accepted | Authentication factors are changed at the identity provider; the BFF offers no session list (follow-up F3). |
| 7.4.4 | 2 | All pages that require authentication have easy and visible access to logout functionality. | Met | Sign-out in the user menu on every authenticated page (E2E session tests). |
| 7.4.5 | 2 | Application administrators are able to terminate active sessions for an individual user or for all users. | Partial | An administrator can end the user's IdP sessions and revoke refresh tokens in Keycloak or Entra, which ends the BFF session within 5 minutes; no administrative termination in the BFF (F3). |

### V7.5 Defenses Against Session Abuse

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.5.1 | 2 | The application requires full re-authentication before allowing modifications to sensitive account attributes which may affect authentication such as email address… | N/A | CareBridge changes no account attributes; the identity provider owns them. |
| 7.5.2 | 2 | Users are able to view and (having authenticated again with at least one factor) terminate any or all currently active sessions. | Risk-accepted | No session list or 'sign out everywhere' (F3). |

### V7.6 Federated Re-authentication

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 7.6.1 | 2 | Session lifetime and termination between Relying Parties (RPs) and Identity Providers (IdPs) behave as documented, requiring re-authentication as necessary such as when… | Met | The realm's SSO idle (30 min) and maximum (8 h) match the BFF's ([realm]); RP-initiated logout ends both. |
| 7.6.2 | 2 | Creation of a session requires either the user's consent or an explicit action, preventing the creation of new application sessions without user interaction. | Met | A session is created only after the user navigates to sign in or to a protected page; API calls never start a sign-in (401 instead of a redirect). |

## V8 Authorization

### V8.1 Authorization Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 8.1.1 | 1 | Authorization documentation defines rules for restricting function-level and data-specific access based on consumer permissions and resource attributes. | Met | [adr-018] §4 (role and permission matrix) and the resource rules (assignee, recipient) in [security-doc]. |
| 8.1.2 | 2 | Authorization documentation defines rules for field-level access restrictions (both read and write) based on consumer permissions and resource attributes. Note that… | N/A | No field-level rules: every permitted reader sees the whole resource, which holds a synthetic patient reference and no contact data. |

### V8.2 General Authorization Design

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 8.2.1 | 1 | The application ensures that function-level access is restricted to consumers with explicit permissions. | Met | Every endpoint declares one permission; authorization-matrix tests per context ([matrix-tests]). |
| 8.2.2 | 1 | The application ensures that data-specific access is restricted to consumers with explicit permissions to specific data items to mitigate insecure direct object… | Partial | Notifications are scoped to their recipient and tasks to their assignee ([inbox], [task]); cases are readable by every role with `cases.read`, with no care-team scope (threat model R2). |
| 8.2.3 | 2 | The application ensures that field-level access is restricted to consumers with explicit permissions to specific fields to mitigate broken object property level… | N/A | As 8.1.2. |

### V8.3 Operation Level Authorization

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 8.3.1 | 1 | The application enforces authorization rules at a trusted service layer and doesn't rely on controls that an untrusted consumer could manipulate, such as client-side… | Met | Each context API enforces permissions from the validated token; the SPA only hides navigation. |

### V8.4 Other Authorization Considerations

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 8.4.1 | 2 | Multi-tenant applications use cross-tenant controls to ensure consumer operations will never affect tenants with which they do not have permissions to interact. | N/A | Single tenant. |

## V9 Self-contained Tokens

### V9.1 Token source and integrity

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 9.1.1 | 1 | Self-contained tokens are validated using their digital signature or MAC to protect against tampering before accepting the token's contents. | Met | Signature validated against the authority's JWKS ([jwt]). |
| 9.1.2 | 1 | Only algorithms on an allowlist can be used to create and verify self-contained tokens, for a given context. The allowlist must include the permitted algorithms, ideally… | Met | RS256 only ([jwt]). |
| 9.1.3 | 1 | Key material that is used to validate self-contained tokens is from trusted pre-configured sources for the token issuer, preventing attackers from specifying untrusted… | Met | Keys from the configured authority's discovery document; the issuer is pinned for Entra ([identity-doc]). |

### V9.2 Token content

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 9.2.1 | 1 | If a validity time span is present in the token data, the token and its content are accepted only if the verification time is within this validity time span. For… | Met | `exp` required, 30 s clock skew, validated ([jwt]). |
| 9.2.2 | 2 | The service receiving a token validates the token to be the correct type and is meant for the intended purpose before accepting the token's contents. For example, only… | Met | ID tokens carry the BFF's client id as audience and are refused; machine tokens must carry application roles only ([machine-tests]). |
| 9.2.3 | 2 | The service only accepts tokens which are intended for use with that service (audience). For JWTs, this can be achieved by validating the 'aud' claim against an… | Met | Each API accepts only its own audience ([zerotrust-tests], [entra-tests]). |
| 9.2.4 | 2 | If a token issuer uses the same private key for issuing tokens to different audiences, the issued tokens contain an audience restriction that uniquely identifies the… | Met | One audience per context, obtained by token exchange or per-API scope ([adr-018] §3). |

## V10 OAuth and OIDC

### V10.1 Generic OAuth and OIDC Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.1.1 | 2 | Tokens are only sent to components that strictly need them. For example, when using a backend-for-frontend pattern for browser-based JavaScript applications, access and… | Met | Tokens stay in the BFF; each API receives only a token for its own audience ([proxy-tests]). |
| 10.1.2 | 2 | The client only accepts values from the authorization server (such as the authorization code or ID Token) if these values result from an authorization flow that was… | Met | The OIDC handler binds `state` and `nonce` to the correlation and nonce cookies of the same browser. |

### V10.2 OAuth Client

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.2.1 | 2 | If the code flow is used, the OAuth client has protection against browser-based request forgery attacks, commonly known as cross-site request forgery (CSRF), which… | Met | PKCE S256 and `state` ([session-tests]: `Login_StartsTheCodeFlow_WithPkceS256_AndNoTokenInTheBrowser`); the demo sign-in (#100) runs the same challenge and needs `X-CSRF` ([demo-tests]). |
| 10.2.2 | 2 | If the OAuth client can interact with more than one authorization server, it has a defense against mix-up attacks. For example, it could require that the authorization… | N/A | One authorization server per environment. |

### V10.3 OAuth Resource Server

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.3.1 | 2 | The resource server only accepts access tokens that are intended for use with that service (audience). The audience may be included in a structured access token (such as… | Met | As 9.2.3. |
| 10.3.2 | 2 | The resource server enforces authorization decisions based on claims from the access token that define delegated authorization. If claims such as 'sub', 'scope', and… | Partial | Decisions use `roles`, `sub` and `aud`; Entra's `scp` (`access_as_user`) is not checked separately, the audience alone limits the token to one API. |
| 10.3.3 | 2 | If an access control decision requires identifying a unique user from an access token (JWT or related token introspection response), the resource server identifies the… | Met | The user is `sub` from the validated token, as a GUID ([subject-ids]); Entra's pairwise `sub` is noted in [identity-doc]. |
| 10.3.4 | 2 | If the resource server requires specific authentication strength, methods, or recentness, it verifies that the presented access token satisfies these constraints. For… | N/A | No endpoint requires a specific authentication strength. |

### V10.4 OAuth Authorization Server

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.4.1 | 1 | The authorization server validates redirect URIs based on a client-specific allowlist of pre-registered URIs using exact string comparison. | Met | One exact redirect URI and post-logout URI per client ([realm], [realm-tests]). |
| 10.4.2 | 1 | If the authorization server returns the authorization code in the authorization response, it can be used only once for a token request. For the second valid request with… | Met | Identity-provider behaviour (Keycloak, Entra): codes are single-use. Not tested by this project. |
| 10.4.3 | 1 | The authorization code is short-lived. The maximum lifetime can be up to 10 minutes for L1 and L2 applications and up to 1 minute for L3 applications. | Met | Keycloak's default code lifetime (60 s); Entra's 10 minutes. Not tested by this project. |
| 10.4.4 | 1 | For a given client, the authorization server only allows the usage of grants that this client needs to use. Note that the grants 'token' (Implicit flow) and 'password'… | Met | BFF: code flow and token exchange only; simulator: client credentials only; implicit, password, device and CIBA grants off ([realm]). |
| 10.4.5 | 1 | The authorization server mitigates refresh token replay attacks for public clients, preferably using sender-constrained refresh tokens, i.e., Demonstrating Proof of… | N/A | No public clients. |
| 10.4.6 | 2 | If the code grant is used, the authorization server mitigates authorization code interception attacks by requiring proof key for code exchange (PKCE). For authorization… | Met | PKCE S256 required for the BFF client ([realm]). |
| 10.4.7 | 2 | If the authorization server supports unauthenticated dynamic client registration, it mitigates the risk of malicious client applications. It must validate client… | N/A | No dynamic client registration is used; Keycloak's default anonymous-registration policies are unchanged. |
| 10.4.8 | 2 | Refresh tokens have an absolute expiration, including if sliding refresh token expiration is applied. | Met | Refresh tokens end with the SSO session's 8-hour maximum ([realm]). |
| 10.4.9 | 2 | Refresh tokens and reference access tokens can be revoked by an authorized user using the authorization server user interface, to mitigate the risk of malicious clients… | Met | Keycloak's admin console and Entra can revoke a user's sessions and refresh tokens; logout revokes the BFF's refresh token. |
| 10.4.10 | 2 | Confidential client is authenticated for client-to-authorized server backchannel requests such as token requests, pushed authorization requests (PAR), and token… | Met | Confidential BFF client with a client secret on every back-channel request ([identity-doc]). |
| 10.4.11 | 2 | The authorization server configuration only assigns the required scopes to the OAuth client. | Met | The BFF requests `openid profile` (plus `offline_access` in Entra) and one audience per exchange ([session-tests]). |

### V10.5 OIDC Client

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.5.1 | 2 | The client (as the relying party) mitigates ID Token replay attacks. For example, by ensuring that the 'nonce' claim in the ID Token matches the 'nonce' value sent in… | Met | `nonce` validated by the OIDC handler. |
| 10.5.2 | 2 | The client uniquely identifies the user from ID Token claims, usually the 'sub' claim, which cannot be reassigned to other users (for the scope of an identity provider). | Met | `sub` ([subject-ids]). |
| 10.5.3 | 2 | The client rejects attempts by a malicious authorization server to impersonate another authorization server through authorization server metadata. The client must reject… | Met | The issuer must match the discovery document (Keycloak) or the configured tenant issuer (Entra) ([identity-doc]). |
| 10.5.4 | 2 | The client validates that the ID Token is intended to be used for that client (audience) by checking that the 'aud' claim from the token is equal to the 'client_id'… | Met | The OIDC handler checks `aud` = the client id. |
| 10.5.5 | 2 | When using OIDC back-channel logout, the relying party mitigates denial of service through forced logout and cross-JWT confusion in the logout flow. The client must… | N/A | No back-channel logout. |

### V10.6 OpenID Provider

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.6.1 | 2 | The OpenID Provider only allows values 'code', 'ciba', 'id_token', or 'id_token code' for response mode. Note that 'code' is preferred over 'id_token code' (the OIDC… | Met | Keycloak clients allow the code flow only (no implicit or hybrid) ([realm]). |
| 10.6.2 | 2 | The OpenID Provider mitigates denial of service through forced logout. By obtaining explicit confirmation from the end-user or, if present, validating parameters in the… | Met | RP-initiated logout sends `id_token_hint`, kept server-side behind a single-use handle ([end-session]). |

### V10.7 Consent Management

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 10.7.1 | 2 | The authorization server ensures that the user consents to each authorization request. If the identity of the client cannot be assured, the authorization server must… | N/A | First-party clients only; no third-party consent. |
| 10.7.2 | 2 | When the authorization server prompts for user consent, it presents sufficient and clear information about what is being consented to. When applicable, this should… | N/A | As 10.7.1. |
| 10.7.3 | 2 | The user can review, modify, and revoke consents which the user has granted through the authorization server. | N/A | As 10.7.1. |

## V11 Cryptography

### V11.1 Cryptographic Inventory and Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.1.1 | 2 | There is a documented policy for management of cryptographic keys and a cryptographic key lifecycle that follows a key management standard such as NIST SP 800-57. This… | Partial | Rotation is described per key (client secret in [adr-018], Data Protection's default 90-day key rotation, Key Vault wrapping in [identity-doc]) but there is no key-management policy (follow-up F2). |
| 11.1.2 | 2 | A cryptographic inventory is performed, maintained, regularly updated, and includes all cryptographic keys, algorithms, and certificates used by the application. It must… | Partial | The threat model lists the keys and algorithms per element; no maintained cryptographic inventory (F2). |

### V11.2 Secure Cryptography Implementation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.2.1 | 2 | Industry-validated implementations (including libraries and hardware-accelerated implementations) are used for cryptographic operations. | Met | .NET cryptography (OS libraries), ASP.NET Core Data Protection, Azure Key Vault. |
| 11.2.2 | 2 | The application is designed with crypto agility such that random number, authenticated encryption, MAC, or hashing algorithms, key lengths, rounds, ciphers and modes can… | Met | Algorithms are configuration: the JWT algorithm allow-list, Data Protection's algorithms, the audit hash version column ([audit-chain]). |
| 11.2.3 | 2 | All cryptographic primitives utilize a minimum of 128-bits of security based on the algorithm, key size, and configuration. For example, a 256-bit ECC key provides… | Partial | AES-256, SHA-256, RSA-3072 Key Vault key; but the identity providers sign tokens with RSA-2048 (112-bit security) by default. |

### V11.3 Encryption Algorithms

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.3.1 | 1 | Insecure block modes (e.g., ECB) and weak padding schemes (e.g., PKCS#1 v1.5) are not used. | Met | No ECB; Data Protection uses CBC with HMAC, Key Vault wrapping uses RSA-OAEP. |
| 11.3.2 | 1 | Only approved ciphers and modes such as AES with GCM are used. | Met | AES-256-CBC + HMAC-SHA256 (Data Protection's authenticated scheme); TLS by the platform. |
| 11.3.3 | 2 | Encrypted data is protected against unauthorized modification preferably by using an approved authenticated encryption method or by combining an approved encryption… | Met | Data Protection authenticates every payload (encrypt-then-MAC). |

### V11.4 Hashing and Hash-based Functions

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.4.1 | 1 | Only approved hash functions are used for general cryptographic use cases, including digital signatures, HMAC, KDF, and random bit generation. Disallowed hash functions… | Met | SHA-256 for every security use (session key digest, audit chain). MD5 appears once as a non-security change checksum of the Insights projections. |
| 11.4.2 | 2 | Passwords are stored using an approved, computationally intensive, key derivation function (also known as a "password hashing function"), with parameter settings… | N/A | CareBridge stores no passwords; the identity provider does. |
| 11.4.3 | 2 | Hash functions used in digital signatures, as part of data authentication or data integrity are collision resistant and have appropriate bit-lengths. If collision… | Met | SHA-256 for the audit chain and the session key digest ([audit-chain], [ticketstore]). |
| 11.4.4 | 2 | The application uses approved key derivation functions with key stretching parameters when deriving secret keys from passwords. The parameters in use must balance… | N/A | No keys are derived from passwords. |

### V11.5 Random Values

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.5.1 | 2 | All random numbers and strings which are intended to be non-guessable must be generated using a cryptographically secure pseudo-random number generator (CSPRNG) and have… | Met | `RandomNumberGenerator` for session keys and end-session handles (256 bits) ([ticketstore], [end-session]); Aspire generates the secrets. |

### V11.6 Public Key Cryptography

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 11.6.1 | 2 | Only approved cryptographic algorithms and modes of operation are used for key generation and seeding, and digital signature generation and verification. Key generation… | Met | RS256 tokens, RSA-3072 Key Vault key, keys generated by Keycloak, Entra and Key Vault. |

## V12 Secure Communication

### V12.1 General TLS Security Guidance

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 12.1.1 | 1 | Only the latest recommended versions of the TLS protocol are enabled, such as TLS 1.2 and TLS 1.3. The latest version of the TLS protocol must be the preferred option. | Met | TLS 1.2 and 1.3 only: Kestrel's defaults locally, Container Apps ingress in Azure. |
| 12.1.2 | 2 | Only recommended cipher suites are enabled, with the strongest cipher suites set as preferred. L3 applications must only support cipher suites which provide forward… | Met | Platform defaults (OS cipher suites, Container Apps ingress). |
| 12.1.3 | 2 | The application validates that mTLS client certificates are trusted before using the certificate identity for authentication or authorization. | N/A | No mTLS. |

### V12.2 HTTPS Communication with External Facing Services

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 12.2.1 | 1 | TLS is used for all connectivity between a client and external facing, HTTP-based services, and does not fall back to insecure or unencrypted communications. | Met | The BFF is HTTPS only, with HSTS outside Development ([bff-hosting]). |
| 12.2.2 | 1 | External facing services use publicly trusted TLS certificates. | Met | Container Apps managed certificates in Azure; the ASP.NET Core development certificate locally. |

### V12.3 General Service to Service Communication Security

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 12.3.1 | 2 | An encrypted protocol such as TLS is used for all inbound and outbound connections to and from the application, including monitoring systems, management tools, remote… | Partial | Azure: PostgreSQL with `SslMode.Require` ([npgsql-auth]), Service Bus and Key Vault over TLS; the Container Apps ingress-to-container hop is HTTP (F4); locally containers talk plaintext on the developer's machine. |
| 12.3.2 | 2 | TLS clients validate certificates received before communicating with a TLS server. | Met | Default certificate validation; no validation callback is overridden in `src`. |
| 12.3.3 | 2 | TLS or another appropriate transport encryption mechanism used for all connectivity between internal, HTTP-based services within the application, and does not fall back… | Partial | The BFF calls the contexts at `https://<ctx>.internal...` in Azure, but the ingress forwards to the container over HTTP (F4). |
| 12.3.4 | 2 | TLS connections between internal services use trusted certificates. Where internally generated or self-signed certificates are used, the consuming service must be… | Met | Platform-managed certificates for internal ingress. |

## V13 Configuration

### V13.1 Configuration Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 13.1.1 | 2 | All communication needs for the application are documented. This must include external services which the application relies upon and cases where an end user might be… | Met | The data-flow diagram of the threat model, [identity-doc] and [azure-doc]. |

### V13.2 Backend Communication Configuration

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 13.2.1 | 2 | Communications between backend application components that don't support the application's standard user session mechanism, including APIs, middleware, and data layers… | Met | APIs: per-audience JWT; PostgreSQL and Service Bus: managed identities in Azure, generated credentials locally. |
| 13.2.2 | 2 | Communications between backend application components, including local or operating system services, APIs, middleware, and data layers, are performed with accounts… | Partial | Service Bus Data Sender/Receiver only (no Manage); the audit API's login is append-only locally; but each app's identity is a PostgreSQL Entra administrator in Azure (threat model R3). |
| 13.2.3 | 2 | If a credential has to be used for service authentication, the credential being used by the consumer is not a default credential (e.g., root/root or admin/admin). | Risk-accepted | Every credential is generated, except the Service Bus emulator's fixed development key, which only the local emulator accepts. |
| 13.2.4 | 2 | An allowlist is used to define the external resources or systems with which the application is permitted to communicate (e.g., for outbound requests, data loads, or file… | Met | Outbound destinations are configuration only: the authority, the contexts (service discovery), SMTP; the demo sign-in stays on the authority's origin ([demo-agent]). |
| 13.2.5 | 2 | The web or application server is configured with an allowlist of resources or systems to which the server can send requests or load data or files from. | Met | The proxy routes only `/api/{context}/...` and the FHIR paths listed in `FhirRoutes` to configured contexts ([proxy-routes]). |

### V13.3 Secret Management

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 13.3.1 | 2 | A secrets management solution, such as a key vault, is used to securely create, store, control access to, and destroy backend secrets. These could include passwords, key… | Met | Key Vault in Azure; Aspire parameters in user secrets locally; nothing in tracked files ([gitleaks]). |
| 13.3.2 | 2 | Access to secret assets adheres to the principle of least privilege. | Met | The BFF's identity is Key Vault Secrets User and Crypto Service Encryption User on its vault only ([identity-doc]). |

### V13.4 Unintended Information Leakage

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 13.4.1 | 1 | The application is deployed either without any source control metadata, including the .git or .svn folders, or in a way that these folders are inaccessible both… | Met | The BFF serves only the Vite build output; images contain publish output only. |
| 13.4.2 | 2 | Debug modes are disabled for all components in production environments to prevent exposure of debugging features and information leakage. | Met | Azure apps run as Production (no `ASPNETCORE_ENVIRONMENT`); exception details and API documents only in Development ([problem-tests], [openapi-tests]). |
| 13.4.3 | 2 | Web servers do not expose directory listings to clients unless explicitly intended. | Met | No directory browsing is enabled. |
| 13.4.4 | 2 | Using the HTTP TRACE method is not supported in production environments, to avoid potential information leakage. | Met | No endpoint answers TRACE: the SPA fallback answers 405, unknown `/api`, `/fhir` and `/bff` paths 404. |
| 13.4.5 | 2 | Documentation (such as for internal APIs) and monitoring endpoints are not exposed unless explicitly intended. | Met | OpenAPI and Scalar only in Development and never routed by the BFF ([openapi-tests]); health probes return only an aggregate status. |

## V14 Data Protection

### V14.1 Data Protection Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 14.1.1 | 2 | All sensitive data created and processed by the application has been identified and classified into protection levels. This includes data that is only encoded and… | Partial | PHI rules for telemetry and events ([observability-dev] §5, [phi-guard]); no data classification document (F2). |
| 14.1.2 | 2 | All sensitive data protection levels have a documented set of protection requirements. This must include (but not be limited to) requirements related to general… | Partial | As 14.1.1 (F2). |

### V14.2 General Data Protection

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 14.2.1 | 1 | Sensitive data is only sent to the server in the HTTP message body or header fields, and that the URL and query string do not contain sensitive information, such as an… | Partial | No tokens or keys in URLs; the case list's patient-reference prefix search is a query parameter (a synthetic reference, not a name). |
| 14.2.2 | 2 | The application prevents sensitive data from being cached in server components, such as load balancers and application caches, or ensures that the data is securely… | Met | `Cache-Control: no-store` on API responses (#93); no output or response caching in the services. |
| 14.2.3 | 2 | Defined sensitive data is not sent to untrusted parties (e.g., user trackers) to prevent unwanted collection of data outside of the application's control. | Met | No analytics or third-party scripts; CSP `connect-src 'self'`. |
| 14.2.4 | 2 | Controls around sensitive data related to encryption, integrity verification, retention, how the data is to be logged, access controls around sensitive data in logs… | Partial | Logging and audit rules exist ([observability-dev], [audit-doc]); retention is not defined (F2). |

### V14.3 Client-side Data Protection

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 14.3.1 | 1 | Authenticated data is cleared from client storage, such as the browser DOM, after the client or session is terminated. The 'Clear-Site-Data' HTTP response header field… | Met | Sign-out is a full-page navigation that drops the in-memory cache; nothing else is stored client-side. |
| 14.3.2 | 2 | The application sets sufficient anti-caching HTTP response header fields (i.e., Cache-Control: no-store) so that sensitive data is not cached in browsers. | Met | `no-store` on every `/api`, `/fhir` and `/bff` response (#93, [spa-tests]). |
| 14.3.3 | 2 | Data stored in browser storage (such as localStorage, sessionStorage, IndexedDB, or cookies) does not contain sensitive data, with the exception of session tokens. | Met | `localStorage` holds only the theme preference. |

## V15 Secure Coding and Architecture

### V15.1 Secure Coding and Architecture Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 15.1.1 | 1 | Application documentation defines risk based remediation time frames for 3rd party component versions with vulnerabilities and for updating libraries in general, to… | Partial | Dependabot weekly and the Trivy gate on fixable HIGH/CRITICAL ([trivy]); [security-policy] gives no remediation time frames for vulnerable components (F5). |
| 15.1.2 | 2 | An inventory catalog, such as software bill of materials (SBOM), is maintained of all third-party libraries in use, including verifying that components come from… | Met | SPDX SBOM and provenance attestations for every image ([images]); locked restores (NuGet lock files, `pnpm --frozen-lockfile`). |
| 15.1.3 | 2 | The application documentation identifies functionality which is time-consuming or resource-demanding. This must include how to prevent a loss of availability due to… | Partial | Projection rebuilds and the audit chain verification are known to be heavy ([insights-readme], [audit-doc]) but not listed as a set with their limits. |

### V15.2 Security Architecture and Dependencies

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 15.2.1 | 1 | The application only contains components which have not breached the documented update and remediation time frames. | Partial | Dependabot and Trivy keep components current; without documented time frames (15.1.1, F5) compliance cannot be shown. |
| 15.2.2 | 2 | The application has implemented defenses against loss of availability due to functionality which is time-consuming or resource-demanding, based on the documented… | Partial | Page and batch caps, BFF rate and size limits; the audit verification reads the whole chain without a limit. |
| 15.2.3 | 2 | The production environment only includes functionality that is required for the application to function, and does not expose extraneous functionality such as test code… | Met | Development features (OpenAPI, Scalar, the device simulator, Mailpit, Keycloak) are absent in publish mode ([apphost]). |

### V15.3 Defensive Coding

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 15.3.1 | 1 | The application only returns the required subset of fields from a data object. For example, it should not return an entire data object, as some individual fields should… | Met | Each endpoint returns its own response record, never an entity. |
| 15.3.2 | 2 | Where the application backend makes calls to external URLs, it is configured to not follow redirects unless it is intended functionality. | Partial | YARP passes redirects through without following them; the BFF's back-channel HTTP client to the configured authority keeps the default redirect handling. |
| 15.3.3 | 2 | The application has countermeasures to protect against mass assignment attacks by limiting allowed fields per controller and action, e.g., it is not possible to insert… | Met | Requests bind to dedicated records ([opencase]). |
| 15.3.4 | 2 | All proxying and middleware components transfer the user's original IP address correctly using trusted data fields that cannot be manipulated by the end user, and the… | Partial | The BFF partitions anonymous rate limits by the client address, taken from `X-Forwarded-For` in Azure with every proxy trusted (threat model R8). |
| 15.3.5 | 2 | The application explicitly ensures that variables are of the correct type and performs strict equality and comparator operations. This is to avoid type juggling or type… | Met | C# and TypeScript in strict mode; no loose comparisons. |
| 15.3.6 | 2 | JavaScript code is written in a way that prevents prototype pollution, for example, by using Set() or Map() instead of object literals. | Met | The SPA never merges untrusted JSON into objects; typed clients and `Map`/`Set` for keyed data. |
| 15.3.7 | 2 | The application has defenses against HTTP parameter pollution attacks, particularly if the application framework makes no distinction about the source of request… | Met | Minimal API parameters bind from one declared source; `X-CSRF` must appear exactly once ([csrf]). |

## V16 Security Logging and Error Handling

### V16.1 Security Logging Documentation

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 16.1.1 | 2 | An inventory exists documenting the logging performed at each layer of the application's technology stack, what events are being logged, log formats, where that logging… | Partial | [observability-dev] and [observability-arch] describe the telemetry; no inventory per layer (F2). |

### V16.2 General Logging

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 16.2.1 | 2 | Each log entry includes necessary metadata (such as when, where, who, what) that would allow for a detailed investigation of the timeline when an event happens. | Met | OpenTelemetry logs with timestamp, service, trace and span ids; changes carry the actor in their events. |
| 16.2.2 | 2 | Time sources for all logging components are synchronized, and that timestamps in security event metadata use UTC or include an explicit time zone offset. UTC is… | Met | UTC timestamps (OpenTelemetry, `TimeProvider`). |
| 16.2.3 | 2 | The application only stores or broadcasts logs to the files and services that are documented in the log inventory. | Met | OTLP to the Aspire dashboard locally; nowhere else ([observability-dev]). |
| 16.2.4 | 2 | Logs can be read and correlated by the log processor that is in use, preferably by using a common logging format. | Met | OTLP. |
| 16.2.5 | 2 | When logging sensitive data, the application enforces logging based on the data's protection level. For example, it may not be allowed to log certain data, such as… | Partial | Rules forbid PHI, tokens and secrets in logs ([observability-dev] §5); events are checked by [phi-guard], logs are not. |

### V16.3 Security Events

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 16.3.1 | 2 | All authentication operations are logged, including successful and unsuccessful attempts. Additional metadata, such as the type of authentication or factors used, should… | Partial | The BFF logs failed sign-ins (OIDC errors), refused token requests and ended sessions; successful sign-ins and the identity provider's events are not logged (F1). |
| 16.3.2 | 2 | Failed authorization attempts are logged. For L3, this must include logging all authorization decisions, including logging when sensitive data is accessed (without… | Partial | 401 and 403 in the context APIs are returned without a security log entry (F1). |
| 16.3.3 | 2 | The application logs the security events that are defined in the documentation and also logs attempts to bypass the security controls, such as input validation, business… | Partial | As 16.3.2 (F1). |
| 16.3.4 | 2 | The application logs unexpected errors and security control failures such as backend TLS failures. | Met | Unhandled exceptions are logged by the exception handler; dead letters are counted and logged ([dlq]). |

### V16.4 Log Protection

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 16.4.1 | 2 | All logging components appropriately encode data to prevent log injection. | Met | Structured logging: values are fields, not concatenated text. |
| 16.4.2 | 2 | Logs are protected from unauthorized access and cannot be modified. | Partial | Locally the dashboard is the only reader; in Azure Log Analytics would apply RBAC, but no exporter is wired. |
| 16.4.3 | 2 | Logs are securely transmitted to a logically separate system for analysis, detection, alerting, and escalation. The aim is to ensure that if the application is breached… | Partial | Telemetry leaves the process (OTLP to the dashboard), but no separate analysis system receives it in Azure. |

### V16.5 Error Handling

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 16.5.1 | 2 | A generic message is returned to the consumer when an unexpected or security-sensitive error occurs, ensuring no exposure of sensitive internal system data such as stack… | Met | ProblemDetails without exception details outside Development ([problem-tests]). |
| 16.5.2 | 2 | The application continues to operate securely when external resource access fails, for example, by using patterns such as circuit breakers or graceful degradation. | Met | Retries and dead letters for messages; health checks; a refused token exchange is a 401, never a call without a token. |
| 16.5.3 | 2 | The application fails gracefully and securely, including when an exception occurs, preventing fail-open conditions such as processing a transaction despite errors… | Met | Deny by default; validation failures stop the command before any change; one transaction per command. |

## V17 WebRTC

### V17.1 TURN Server

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 17.1.1 | 2 | The Traversal Using Relays around NAT (TURN) service only allows access to IP addresses that are not reserved for special purposes (e.g., internal networks, broadcast… | N/A | No WebRTC. |

### V17.2 Media

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 17.2.1 | 2 | The key for the Datagram Transport Layer Security (DTLS) certificate is managed and protected based on the documented policy for management of cryptographic keys. | N/A | No WebRTC. |
| 17.2.2 | 2 | The media server is configured to use and support approved Datagram Transport Layer Security (DTLS) cipher suites and a secure protection profile for the DTLS Extension… | N/A | No WebRTC. |
| 17.2.3 | 2 | Secure Real-time Transport Protocol (SRTP) authentication is checked at the media server to prevent Real-time Transport Protocol (RTP) injection attacks from leading to… | N/A | No WebRTC. |
| 17.2.4 | 2 | The media server is able to continue processing incoming media traffic when encountering malformed Secure Real-time Transport Protocol (SRTP) packets. | N/A | No WebRTC. |

### V17.3 Signaling

| # | L | Requirement | Status | Evidence and notes |
|---|---|---|---|---|
| 17.3.1 | 2 | The signaling server is able to continue processing legitimate incoming signaling messages during a flood attack. This should be achieved by implementing rate limiting… | N/A | No WebRTC. |
| 17.3.2 | 2 | The signaling server is able to continue processing legitimate signaling messages when encountering malformed signaling message that could cause a denial of service… | N/A | No WebRTC. |

[headers]: ../../src/Bff/CareBridge.Bff/Security/SecurityHeadersMiddleware.cs
[csrf]: ../../src/Bff/CareBridge.Bff/Security/CsrfHeaderMiddleware.cs
[demo-agent]: ../../src/Bff/CareBridge.Bff/Demo/DemoLoginAgent.cs
[size-limit]: ../../src/Bff/CareBridge.Bff/Security/RequestSizeLimitMiddleware.cs
[rate-limit]: ../../src/Bff/CareBridge.Bff/Security/BffRateLimiting.cs
[bff-auth]: ../../src/Bff/CareBridge.Bff/Authentication/BffAuthenticationExtensions.cs
[bff-hosting]: ../../src/Bff/CareBridge.Bff/BffHostingExtensions.cs
[bff-paths]: ../../src/Bff/CareBridge.Bff/BffPaths.cs
[bff-readme]: ../../src/Bff/CareBridge.Bff/README.md
[end-session]: ../../src/Bff/CareBridge.Bff/Authentication/EndSessionHandles.cs
[ticketstore]: ../../src/Bff/CareBridge.Bff/Sessions/DatabaseTicketStore.cs
[proxy-routes]: ../../src/Bff/CareBridge.Bff/Proxy/ProxyRoutes.cs
[spa-hosting]: ../../src/Bff/CareBridge.Bff/Spa/SpaHosting.cs
[spa-session]: ../../src/Frontend/src/shared/auth/session.ts
[jwt]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/Authentication/ConfigureCareBridgeJwtBearer.cs
[subject-ids]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Security/Actors/SubjectUserIds.cs
[concurrency]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Data/Conventions/ConcurrencyToken.cs
[if-match]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Api/Concurrency/ConditionalRequestEndpointExtensions.cs
[npgsql-auth]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Data/Entra/CareBridgeNpgsqlAuthentication.cs
[messaging]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging/CareBridgeMessagingExtensions.cs
[dlq]: ../../src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging/DeadLetters/DeadLetterMonitor.cs
[identity-hosting]: ../../src/AppHost/CareBridge.Hosting/CareBridgeIdentityHostingExtensions.cs
[apphost]: ../../src/AppHost/CareBridge.AppHost/AppHost.cs
[domain-problems]: ../../src/Contexts/CareManagement/CareManagement.Api/Features/Shared/DomainProblems.cs
[opencase]: ../../src/Contexts/CareManagement/CareManagement.Api/Features/OpenCase/OpenCaseEndpoint.cs
[obs-request]: ../../src/Contexts/Monitoring/Monitoring.Api/Features/RecordObservation/RecordObservationRequest.cs
[obs-batch]: ../../src/Contexts/Monitoring/Monitoring.Api/Features/RecordObservationBatch/RecordObservationBatchEndpoint.cs
[task]: ../../src/Contexts/Coordination/Coordination.Domain/CareTasks/CareTask.cs
[inbox]: ../../src/Contexts/Notifications/Notifications.Api/Features/Shared/Inbox.cs
[templates]: ../../src/Contexts/Notifications/Notifications.Api/Infrastructure/Templates/NotificationTemplates.cs
[smtp]: ../../src/Contexts/Notifications/Notifications.Api/Infrastructure/Email/SmtpEmailSender.cs
[routing-policy]: ../../src/Contexts/Notifications/Notifications.Domain/Routing/RoutingPolicy.cs
[audit-export]: ../../src/Contexts/Audit/Audit.Api/Features/ExportAuditRecords/ExportAuditRecordsEndpoint.cs
[audit-chain]: ../../src/Contexts/Audit/Audit.Domain/Chain/AuditRecordHash.cs
[realm]: ../../infra/keycloak/carebridge-realm.json
[insights-readme]: ../../src/Contexts/Insights/README.md
[openapi]: ../../contracts/openapi
[spa-tests]: ../../tests/Bff.Tests/SpaHostingTests.cs
[session-tests]: ../../tests/Bff.Tests/SessionTests.cs
[demo-tests]: ../../tests/Bff.Tests/DemoSignInTests.cs
[csrf-tests]: ../../tests/Bff.Tests/CsrfTests.cs
[livehub-tests]: ../../tests/Bff.Tests/LiveHubTests.cs
[rate-tests]: ../../tests/Bff.Tests/RateLimitTests.cs
[proxy-tests]: ../../tests/Bff.Tests/ProxyTests.cs
[realm-tests]: ../../tests/Identity.Integration.Tests/KeycloakRealmTests.cs
[zerotrust-tests]: ../../tests/BuildingBlocks.Security.Tests/ZeroTrustServiceTests.cs
[entra-tests]: ../../tests/BuildingBlocks.Security.Tests/EntraExternalIdTokenTests.cs
[machine-tests]: ../../tests/BuildingBlocks.Security.Tests/MachineClientTests.cs
[matrix-tests]: ../../tests/CareManagement.Api.Tests/Security/AuthorizationMatrixTests.cs
[opencase-tests]: ../../tests/CareManagement.Api.Tests/Features/OpenCaseTests.cs
[problem-tests]: ../../tests/BuildingBlocks.Api.Tests/Components/ProblemDetailsTests.cs
[openapi-tests]: ../../tests/BuildingBlocks.Api.Tests/OpenApi/OpenApiDocumentTests.cs
[csv-tests]: ../../tests/Audit.Api.Tests/Features/AuditCsvTests.cs
[phi-guard]: ../../tests/Contracts.Tests/Phi/PhiGuard.cs
[trivy]: ../../.github/workflows/trivy.yml
[images]: ../../.github/workflows/images.yml
[gitleaks]: ../../.github/workflows/gitleaks.yml
[security-policy]: ../../SECURITY.md
[adr-018]: ../decisions/018-identity-oidc-bff.md
[identity-doc]: ../architecture/identity.md
[security-doc]: ../architecture/security-and-compliance.md
[audit-doc]: ../architecture/audit-log.md
[azure-doc]: ../deployment/azure.md
[observability-arch]: ../architecture/observability.md
[observability-dev]: ../developer/observability.md
[api-conventions]: ../developer/api-conventions.md
[care-management-readme]: ../../src/Contexts/CareManagement/README.md
