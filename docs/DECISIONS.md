# Decisions

Undocumented choices made while building, newest last: date — what — why.

## M0

- 2026-12-07 — **M0-T0.** `Rng` is the Blind Lot PCG32 generator (same golden values) with the float helpers removed: `Range(int, int)`, `Percent(int)`, `Weighted` with integer weights, `Shuffle`, `Derive`. — The belt, the armies and the battle must be bit-identical on every machine in an online game (brief §3.4); without float APIs in `Rng`, Core code cannot drift into floating point by accident.
- 2026-12-07 — The Unity project itself (packages, settings, `.meta` files, scene) is created in T6 on the Mac by `ProjectSetup`, as in Blind Lot; T0–T5 need only .NET 8.
- 2026-12-07 — M0 is checked solo (mouse only): no local second player with a gamepad. Core still models 1–4 players from the start, because the balance simulation and M1 networking need it. The co-op feel is checked at the start of M1 (Multiplayer Play Mode, then a first online game with a friend).
- 2026-12-07 — **M0-T1.** `parts.json` is `{ "parts": [...] }`; a part may set only the fields of its slot, and the loader lists every bad row at once (unknown JSON fields are errors too). `spriteId` defaults to the id. Every family must have a head, a body and a tool.
- 2026-12-07 — Toy stats: stars scale each part's own numbers before they are added (body HP ★ + head HP bonus ★); the full-set +20% HP applies last, rounded down. A head's damage bonus applies only to a tool that does damage, so an Owl on a Wrench does not make a healer attack. Wood synergy shortens the interval at the start of the battle (rounded down, at least `minInterval`); the Drum aura and the Tin General aura apply during the battle.
- 2026-12-07 — Numbers the brief left open, set in `balance.json`: boss move speed (Jack-in-the-Box 12 ticks per cell, Tin General 16), `maxPlayers` 4. Round-dependent values (`toyLimit`, `belt.starWeights`) are `fromRound` tables. Army budget = (6 + 4 × (round − 1)) × playerScale, rounded half up.
