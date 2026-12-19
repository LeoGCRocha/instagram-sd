# ADR 0008: Identity is the X-User-Id header

Status: accepted (2026-12-17)

## Context

This is a study project of a system design, not a product. Authentication adds code that proves nothing about the design.

## Decision

The caller identifies itself with the `X-User-Id` header (`PhotoEndpoints.CurrentUser`). `POST /users` creates a user from a
name and an email. Search and download are public. A missing header is a 401, an unknown user a 404.

## Consequences

- Anyone can act as anyone. Never deploy it as is.
- Real auth would replace `CurrentUser` only; the endpoints and use cases stay.
