# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- Development workflow harness: task-managed lifecycle (`/plan` → `/execute` →
  `/review` → `/improve` → `/verify`, plus `/backlog`, `/pipeline`, `/status`,
  `/spec`, `/test`, `/commit`), TDD discipline, vertical-slice philosophy, and
  the `management/` task system. Adapted for .NET 10 / C# 14.
