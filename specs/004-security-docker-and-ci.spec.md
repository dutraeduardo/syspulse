# Spec 004 — Security, Containers, Dev Runner, Harness & CI

## Goal
Ensure `syspulse` is reproducible, secure by default, container-ready with non-root users, runnable locally with one command, and verified by a four-job GitHub Actions pipeline.

## Invariants
- Zero committed credentials; `scripts/dev-up.sh` generates an ephemeral key via `openssl rand -hex 24` when `SYSPULSE_API_KEY` is unset.
- Every Dockerfile uses multi-stage builds and runs as a non-root user.
- Dedicated local ports: `127.0.0.1:5190` (API) and `127.0.0.1:3190` (Web).
- GitHub Actions workflow uses `permissions: { contents: read }`.
- `trufflehog` filesystem scan reports 0 verified and 0 unverified secrets.

## Contracts
- `scripts/dev-up.sh`: starts API, Web, and Rust agent together, handles `SIGINT`/`SIGTERM` cleanup cleanly via `trap`.
- `scripts/harness-check.mjs`: validates specs, docs, `traceability.json`, zero-dependency invariants for Rust agent and `SysPulse.Domain`, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, Dockerfiles, and CI workflow.
- `.github/workflows/ci.yml`: parallel jobs `agent-rust`, `backend-dotnet`, `web-nextjs`, `harness`.

## Failure Modes
- Missing `SYSPULSE_API_KEY` in production container: backend fails closed on write requests and logs clear warning.
- Interrupted `dev-up.sh`: trap kills all spawned child PIDs and prevents orphaned listeners on `5190`/`3190`.

## Acceptance Criteria
- `AC-16`: `scripts/harness-check.mjs` exits `0` verifying specs, zero-dep invariants, security directives, and Dockerfiles.
- `AC-17`: `bash -n scripts/*.sh` exits `0`.
- `AC-18`: All 4 GitHub Actions CI jobs pass on `main` and `develop`.
- `AC-19`: `trufflehog` reports `0` secrets across the repository.
