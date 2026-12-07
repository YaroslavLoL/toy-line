# Decisions

Undocumented choices made while building, newest last: date — what — why.

## M0

- 2026-12-07 — **M0-T0.** `Rng` is the Blind Lot PCG32 generator (same golden values) with the float helpers removed: `Range(int, int)`, `Percent(int)`, `Weighted` with integer weights, `Shuffle`, `Derive`. — The belt, the armies and the battle must be bit-identical on every machine in an online game (brief §3.4); without float APIs in `Rng`, Core code cannot drift into floating point by accident.
- 2026-12-07 — The Unity project itself (packages, settings, `.meta` files, scene) is created in T6 on the Mac by `ProjectSetup`, as in Blind Lot; T0–T5 need only .NET 8.
- 2026-12-07 — M0 is checked solo (mouse only): no local second player with a gamepad. Core still models 1–4 players from the start, because the balance simulation and M1 networking need it. The co-op feel is checked at the start of M1 (Multiplayer Play Mode, then a first online game with a friend).
