# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- `Ambystech.Relate.AgentFramework`: Microsoft Agent Framework providers for graph recall and persistent chat history. Versioned in lockstep with `Ambystech.Relate`.

## [1.0.1] - 2026-11-28

### Changed
- Reorganized sources into `Database/`, `Results/`, `Values/`, `Errors/`, `Data/` and `Interop/`, one type per file. No public API or namespace changes.
- Split tests by feature; moved long README sections into `docs/`.
- Single version source in `Directory.Build.props`; `LICENSE` is now packed.

### Added
- `examples/TeamGraph` sample app.
- Package icon, and fixed README rendering on NuGet.
- `samples/Ambystech.Relate.Samples.GraphCursor`: an MCP server demo where the agent walks the graph with `next_hop` / `take` instead of writing Cypher, with an audit graph and tests.

## [1.0.0]

- First stable release.

## [0.1.0]

- Initial release: driver-style API and ADO.NET provider over Relate engine 1.0.2 (C ABI v2).
