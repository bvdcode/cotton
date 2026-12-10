# 13. Authentication, Sessions, and Password Security

Cotton combines short-lived access tokens with database-backed refresh sessions. Password, passkey, OIDC, TOTP, and recovery flows all issue the same application session model after their own credential checks succeed.

## Session model

An access token carries the authenticated user and role for normal API authorization. A refresh token is stored as an HttpOnly cookie and corresponds to a server-side session record containing its lifetime, revocation state, and client metadata.

The server validates both the token cryptography and the current session state. Deleting or revoking a session therefore invalidates future refreshes and protected requests that require an active session.

Refresh rotation replaces the presented refresh credential rather than extending it in place. Reuse of an invalidated credential is rejected. Expired session rows are removed later by retention work but grant no access after expiry.

## .NET SDK session coordination

Clients for the same server and account share one `ICottonTokenStore` instance. The SDK serializes token rotation, sign-in persistence and logout through that instance. A waiting request reuses a completed rotation. An implicit refresh rechecks the store after waiting, so a completed logout cannot be undone by a stale token snapshot.

Caller cancellation prevents a refresh from starting or cancels waiting for another operation. Once the refresh request starts, the SDK completes response reading and saves the complete replacement pair before reporting caller cancellation. The configured `HttpClient.Timeout` bounds the request and response read; an explicitly infinite timeout remains infinite. Token persistence is awaited without the caller's cancellation token.

Logout waits for an active rotation and revokes the replacement token. Once the logout request starts, local credentials are cleared even if that request fails or is canceled. A sign-in whose credentials are saved afterward remains signed in. Cancellation while waiting to start logout leaves the session unchanged.

Refresh failures preserve stored credentials and propagate the original failure through `CottonTokenRefreshException`. The SDK does not automatically replay a failed refresh. After a successful refresh, the original authorized request is retried at most once. Persistent storage failures are reported to the caller; a custom token store owns durable, complete-pair persistence and concurrency-safe reads.

Automated SDK tests cover cancellation before dispatch, during response reading and persistence, finite response deadlines, parallel clients, canceled waiters, rejected and malformed responses, persistence failure, retry bounds, and overlapping refresh/sign-in/logout operations.

These guarantees apply to a running process with an available response and working storage. A terminated process or a lost response after the server commits a rotation can still leave the old credential on disk. Recovering that case requires an explicit server protocol for recovering the same rotation result; the SDK cannot reconstruct a lost token. Sharing storage through different store instances or different processes also requires coordination outside this in-process lock. Dispose clients only after their active operations finish.

## Password login

Password login:

1. normalizes and validates the account identifier;
2. applies the interactive authentication limiter using the trusted client address;
3. verifies the stored password hash with the configured password-hash policy;
4. evaluates account state and TOTP requirements;
5. records relevant security metadata;
6. issues the access token and refresh session.

Authentication failures do not reveal whether an account exists. Password verification uses the stored self-describing hash parameters so policy upgrades can be handled deliberately.

## TOTP

TOTP setup creates a pending secret and requires a valid code before activation. Login accepts only the configured clock window and counts failures atomically. Reaching the failure threshold locks or rejects further attempts according to the account policy and produces a security notification.

Disabling TOTP is an authenticated security mutation and must not leave stale pending setup state.

## Instance authentication policy

In **Admin → Security**, **Require two-factor authentication** requires password plus TOTP or a WebAuthn sign-in with user verification. **Require a hardware security key** narrows this to an approved, attested FIDO2 key with user verification. An administrator must enroll a qualifying method before saving a stricter policy. Users should enroll a qualifying method before the policy takes effect. Access and refresh sessions issued with weaker methods require sign-in again. App-code approval carries the authentication method of the approving session.

SSO sign-in and WebDAV Basic authentication are unavailable while either requirement is enabled. Password recovery retains an enrolled TOTP factor under an enforced policy.

For the hardware-key setting, configure `Authentication__HardwareFido2__AllowedAaguids__0` with an approved FIDO2 model's AAGUID and `Authentication__HardwareFido2__AttestationTrustRoots__0` with a base64-encoded DER attestation root certificate from a trusted source. Add indexed entries for additional models and roots. Users register their keys in their profiles after the trust configuration is active. Enrollment requires a trusted attestation from an approved model and device-bound credentials. Previously registered credentials can be enrolled again with the configured trust policy.

## Password and email recovery

Forgot-password and email-verification flows use random, expiring, single-purpose tokens. The server never emails a password or reusable session credential.

Changing or resetting a password revokes sessions as required by policy and sends a security email when a deliverable verified address is available. Security notification delivery is best-effort after the account mutation; an email outage must not roll back a completed password change.

## Session management

Users can list their active sessions and revoke an individual session. Revocation is persisted first, then propagated to connected clients through the real-time channel so affected devices can leave authenticated state promptly.

Logout clears the refresh cookie even when the server-side credential is already absent or invalid. This keeps the client outcome deterministic without treating an invalid token as a valid session.

## WebDAV credentials

WebDAV uses a dedicated application token instead of the account password. Issuing or replacing that token is an authenticated operation. Revocation takes effect through the same server-side credential validation used by WebDAV Basic authentication.

## Bootstrap and public instances

A fresh private instance may permit first-administrator bootstrap only during the configured startup window and only while no administrator exists. The window is not a permanent bypass.

Public/demo account behavior is explicitly enabled by server mode and remains separate from private-instance administrator creation. Demo conveniences must not silently activate in a normal deployment.

## Abuse protection

Interactive login, refresh, and OIDC start/callback paths use limits keyed by the trusted client address produced by the proxy policy. Password changes and TOTP disable requests share a separate limit of ten requests per minute per signed-in account on each server process. When that budget is exhausted, the server returns HTTP 429 with `Retry-After`. Normal internal workloads such as preview generation are coordinated with semaphores or queues rather than receiving user-visible abuse responses.

## Security invariants

- Raw passwords, refresh tokens, reset tokens, and WebDAV tokens are never stored in plaintext.
- A raw forwarding header is never accepted as client identity outside the trusted-proxy boundary.
- Account lookup differences are not exposed through public failure messages.
- Security-critical changes are persisted before notifications are emitted.
- Authentication alternatives issue the same constrained application session rather than creating parallel authorization models.

## Related sections

See [Passkeys and OIDC](14-passkeys-oidc.md), [Real-Time Events, Notifications, and Email](16-realtime-notifications-email.md), [WebDAV](17-webdav.md), and [Security Hardening](22-security-hardening.md).
