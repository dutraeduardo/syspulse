#!/usr/bin/env node
/**
 * Deterministic repository harness check validating SDD specs, documentation,
 * Clean Architecture invariants, Rust safety directives, Dockerfiles, and CI config.
 */

import fs from "node:fs";
import path from "node:path";
import process from "node:process";

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname), "..");
const failures = [];

function check(condition, message) {
  if (!condition) {
    failures.push(message);
  }
}

function readText(relPath) {
  const full = path.join(root, relPath);
  if (!fs.existsSync(full)) {
    failures.push(`Missing required file: ${relPath}`);
    return "";
  }
  return fs.readFileSync(full, "utf8");
}

// 1. Specs & traceability
const requiredSpecs = [
  "specs/001-rust-kernel-collector.spec.md",
  "specs/002-dotnet-api-alerts-sqlite.spec.md",
  "specs/003-rust-desktop-console.spec.md",
  "specs/004-security-docker-and-ci.spec.md",
];
for (const spec of requiredSpecs) {
  const text = readText(spec);
  check(text.includes("## Goal"), `${spec} missing ## Goal`);
  check(text.includes("## Invariants"), `${spec} missing ## Invariants`);
  check(text.includes("## Contracts"), `${spec} missing ## Contracts`);
  check(text.includes("## Failure Modes"), `${spec} missing ## Failure Modes`);
}

const traceabilityRaw = readText("harness/traceability.json");
if (traceabilityRaw) {
  const trace = JSON.parse(traceabilityRaw);
  check(Array.isArray(trace.mappings) && trace.mappings.length >= 15, "traceability.json incomplete");
}

// 2. Docs
for (const doc of [
  "README.md",
  "CHANGELOG.md",
  "docs/ARCHITECTURE.md",
  "docs/SECURITY.md",
  "docs/API.md",
  "docs/GUIDE_PT_BR.md",
]) {
  check(readText(doc).length > 100, `Document too short or missing: ${doc}`);
}

// 3. Ensure web/ is completely removed
check(!fs.existsSync(path.join(root, "web")), "web/ directory must be removed in v1.0.0");

// 4. Rust agent safety & zero external dependencies
const cargoToml = readText("agent/syspulse-agent/Cargo.toml");
const depsSection = cargoToml.split("[dependencies]")[1]?.split("\n[")[0]?.trim() ?? "";
const nonCommentDeps = depsSection
  .split("\n")
  .map((l) => l.trim())
  .filter((l) => l && !l.startsWith("#"));
check(nonCommentDeps.length === 0, `Rust agent must have zero external dependencies, found: ${nonCommentDeps.join(", ")}`);

const agentLibRs = readText("agent/syspulse-agent/src/lib.rs");
check(agentLibRs.includes("#![forbid(unsafe_code)]"), "agent lib.rs must enforce #![forbid(unsafe_code)]");
check(agentLibRs.includes("#![deny(missing_docs)]"), "agent lib.rs must enforce #![deny(missing_docs)]");

// 5. Rust desktop safety & zero WebView
const desktopCargo = readText("desktop/Cargo.toml");
check(desktopCargo.includes("eframe"), "desktop/Cargo.toml must depend on eframe");
check(desktopCargo.includes("egui_plot"), "desktop/Cargo.toml must depend on egui_plot");
check(!/webkit|tauri|wry|cef/i.test(desktopCargo), "desktop/Cargo.toml must not use any WebView dependency");

const desktopLibRs = readText("desktop/src/lib.rs");
check(desktopLibRs.includes("#![forbid(unsafe_code)]"), "desktop/src/lib.rs must enforce #![forbid(unsafe_code)]");
check(desktopLibRs.includes("#![deny(missing_docs)]"), "desktop/src/lib.rs must enforce #![deny(missing_docs)]");

// 6. .NET Domain zero NuGet packages & strict compiler flags across all layers
const domainCsproj = readText("backend/src/SysPulse.Domain/SysPulse.Domain.csproj");
check(!domainCsproj.includes("<PackageReference"), "SysPulse.Domain must have zero NuGet PackageReferences");

for (const proj of [
  "backend/src/SysPulse.Domain/SysPulse.Domain.csproj",
  "backend/src/SysPulse.Application/SysPulse.Application.csproj",
  "backend/src/SysPulse.Infrastructure/SysPulse.Infrastructure.csproj",
  "backend/src/SysPulse.Api/SysPulse.Api.csproj",
]) {
  const text = readText(proj);
  check(text.includes("<Nullable>enable</Nullable>"), `${proj} must enable Nullable`);
  check(text.includes("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>"), `${proj} must treat warnings as errors`);
  check(text.includes("<GenerateDocumentationFile>true</GenerateDocumentationFile>"), `${proj} must generate XML docs`);
}

// 7. Constant-time auth & fail-closed check
const filterCs = readText("backend/src/SysPulse.Api/Security/ApiKeyEndpointFilter.cs");
check(filterCs.includes("FixedTimeEquals"), "ApiKeyEndpointFilter must use FixedTimeEquals");
check(filterCs.includes("Status503ServiceUnavailable"), "ApiKeyEndpointFilter must fail closed with HTTP 503");

// 8. Dockerfiles & non-root USER
for (const df of ["agent/Dockerfile", "backend/Dockerfile"]) {
  const text = readText(df);
  check(/^\s*USER\s+(?!root)\S+/m.test(text), `${df} must run as a non-root USER`);
}
check(readText("docker-compose.yml").length > 50, "docker-compose.yml missing or empty");

// 9. CI workflow & least-privilege permissions
const ciYml = readText(".github/workflows/ci.yml");
check(ciYml.includes("contents: read"), "ci.yml must declare contents: read permissions");
for (const job of ["agent-rust:", "backend-dotnet:", "desktop-rust:", "harness:"]) {
  check(ciYml.includes(job), `ci.yml missing job ${job}`);
}

if (failures.length > 0) {
  console.error("HARNESS CHECK FAILED:");
  for (const f of failures) {
    console.error(`  - ${f}`);
  }
  process.exit(1);
}

console.log("HARNESS CHECK PASSED (specs, docs, Clean Architecture, zero-WebView Rust desktop, security, Docker, CI).");
