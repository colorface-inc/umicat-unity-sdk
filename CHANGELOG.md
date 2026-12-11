# Changelog

## 0.1.0 — unreleased

First skeleton of the Unity SDK for an umicat AI service (umicat-design
ADR-070).

- `UmicatClient` / `UmicatAI`: `Configure`, `Act`, `Complete`, `SignIn`,
  `IsDevSession`, `UseDrafts`, `FakeReplies`, mirroring the Godot SDK's surface.
- Steam sign-in through a pluggable `SteamTicketProvider` (hex Web API ticket
  for identity `umicat`) — no dependency on any one Steam wrapper.
- Short-lived token with renew margin; on a 401, one fresh ticket and one retry.
- Editor-only developer path (`UMICAT_DEV_TOKEN` or `UmicatOptions.DevToken`),
  with `?playbooks=draft` and `?fake=1` in dev sessions.
- Error codes mapped from HTTP status; never throws.
- Innkeeper sample; EditMode tests for status mapping and the not-configured path.

Validated 2026-12-11 (Unity 6000.0.85f2): unit tests 11/11, and the full
layer-3 e2e incl. both Steam phases ALL CHECKS PASSED. See TESTING.md.
Not done: UPM git-URL / Asset Store listing.
