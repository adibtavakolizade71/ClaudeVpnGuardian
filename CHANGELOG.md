# Changelog

All notable changes to this project are documented in this file.

The format loosely follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project uses [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-07-27

Initial public release.

### Added

- **ClaudeVpnGuardian** Windows Service (.NET 8): fail-closed VPN kill switch for
  Claude Desktop / Claude Code.
  - 8-point VPN health check (adapter presence, up/IPv4/gateway, real default route,
    internet connectivity, multi-provider public IP/country check, DNS resolution
    through the VPN's own resolver).
  - Network-wide default-deny firewall lockdown (`DefaultOutboundAction=Block` on all
    profiles) with narrow, explicit allow-listing for the VPN client executable(s) and
    the VPN adapter itself, plus a defense-in-depth per-application block layer for
    Claude/Node.
  - DNS kill switch (redirect to loopback) and IPv6 binding disable on all non-VPN
    adapters, with backup/restore and multi-identifier (GUID/MAC/description/index/
    alias) adapter re-resolution across renames.
  - Explicit process-tree tracking and termination for Claude and its child Node
    processes (never affects unrelated processes), with auto-restart once the VPN is
    healthy again.
  - Event-driven architecture (`NetworkChange` events, WMI process-start trace) plus a
    lightweight periodic safety watchdog as a backstop for silent VPN tunnel failures.
  - Crash-safe startup (stale-state cleanup before re-engaging lockdown), startup
    self-test, single-instance guard.
  - Recovery CLI modes independent of the running service: `--panic-reset`,
    `--diagnostics`, `--restore-backup <path>`.
- **ClaudeVpnGuardian.Tray**: WPF management console (no protection logic of its own -
  reads the service's published status, launches the guardian executable for
  recovery/diagnostic actions, and performs plain process/service management).
  - Tray icon reflecting Protected / Connecting / Lockdown active / Service
    unavailable, with live status, logs, configuration, VPN adapter selector (with
    vendor auto-detection and rich per-adapter inspection), backup browser, Emergency
    Restore / Panic Reset, and diagnostics report windows.
- `install.ps1` / `uninstall.ps1` for a scripted install, and a one-click Inno Setup
  installer/uninstaller (see `installer/`) that publishes the Release build, registers
  the service (Automatic start, configured failure recovery), installs the Tray app,
  creates Start Menu/Desktop shortcuts, and launches the Tray app - no manual
  PowerShell required.
- `ARCHITECTURE.md` and `SECURITY.md` documenting every subsystem, the threat model,
  known limitations, and recovery procedures.
- Unit test suite (`tests/ClaudeVpnGuardian.Tests`) covering the pure-logic pieces
  (adapter pattern matching, PowerShell-escaping helpers, health-result DTOs,
  safe-by-default configuration values).
