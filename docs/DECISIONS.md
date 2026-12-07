# Decisions

Undocumented choices made while building, newest last: date — what — why.

## M0

- 2026-12-07 — **M0-T0.** `Rng` is the Blind Lot PCG32 generator (same golden values) with the float helpers removed: `Range(int, int)`, `Percent(int)`, `Weighted` with integer weights, `Shuffle`, `Derive`. — The belt, the armies and the battle must be bit-identical on every machine in an online game (brief §3.4); without float APIs in `Rng`, Core code cannot drift into floating point by accident.
- 2026-12-07 — The Unity project itself (packages, settings, `.meta` files, scene) is created in T6 on the Mac by `ProjectSetup`, as in Blind Lot; T0–T5 need only .NET 8.
- 2026-12-07 — M0 is checked solo (mouse only): no local second player with a gamepad. Core still models 1–4 players from the start, because the balance simulation and M1 networking need it. The co-op feel is checked at the start of M1 (Multiplayer Play Mode, then a first online game with a friend).
- 2026-12-07 — **M0-T1.** `parts.json` is `{ "parts": [...] }`; a part may set only the fields of its slot, and the loader lists every bad row at once (unknown JSON fields are errors too). `spriteId` defaults to the id. Every family must have a head, a body and a tool.
- 2026-12-07 — Toy stats: stars scale each part's own numbers before they are added (body HP ★ + head HP bonus ★); the full-set +20% HP applies last, rounded down. A head's damage bonus applies only to a tool that does damage, so an Owl on a Wrench does not make a healer attack. Wood synergy shortens the interval at the start of the battle (rounded down, at least `minInterval`); the Drum aura and the Tin General aura apply during the battle.
- 2026-12-07 — Numbers the brief left open, set in `balance.json`: boss move speed (Jack-in-the-Box 12 ticks per cell, Tin General 16), `maxPlayers` 4. Round-dependent values (`toyLimit`, `belt.starWeights`) are `fromRound` tables. Army budget = (6 + 4 × (round − 1)) × playerScale, rounded half up.
- 2026-12-07 — **M0-T2.** The battle draws no random numbers: every rule in the brief is deterministic, so `BattleSim` takes no `Rng` (one is added when a random effect appears). Unit ids alternate team / enemy in the order the caller passes them (team by `ToyId`, enemies by generation order).
- 2026-12-07 — Rules the brief left open:
  - A unit moves only if a free neighbour is closer to its target than where it stands, by Chebyshev distance and then Manhattan distance; a tie goes horizontal → diagonal → vertical. Otherwise it waits (no pathfinding).
  - The move counter resets whenever a unit stops to act, so walking again waits a full `moveTicks`.
  - Taunt applies when a unit picks a target (when its target dies and every 20 ticks), not between those moments.
  - A healer heals allies, never itself. It walks until its enemy target is within its range (2), then heals the most-hurt ally in range.
  - Jack-in-the-Box retargets the toy it jumped to.
  - Regen shows as a `Regen` event, so the game can pop a number.
- 2026-12-07 — Speed (`dotnet run -c Release --project dotnet/ToyLine.Cli -- bench`): 24 v 24 median 1.1 ms (p95 6.2 ms), 12 v 12 0.6 ms, 6 v 6 0.25 ms; the brief's < 2 ms holds.
  - Random armies of ★1–★3 parts often reach the 60 s limit (36% of 24 v 24 fights). A diagnostic showed none of them are stalls: units are still attacking at the end, the armies are just tanky (healers, regen, armor).
  - Battle length and timeouts are T5 targets for bot-built armies.
