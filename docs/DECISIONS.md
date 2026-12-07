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
- 2026-12-07 — **M0-T3.** `ArmyGenerator.Generate` spends the budget exactly, not within ±2 stars: ★1 toys while 3 stars are left and there is room, then +1★ on a random part below ★3 until the budget is gone. It stops early only when every part is ★3.
- 2026-12-07 — Rules the brief left open:
  - The secondary family is drawn from the two other families. A part's family is primary (70%), secondary (20%) or any of the three (10%). With no secondary family, the 20% also goes to "any".
  - Toy count is capped by the round's toy limit × players and by the free cells of the enemy half (36, minus 1 for a boss).
  - On a boss round the escort's budget is the round's budget × `escortBudgetPercent` (rounded half up); the boss stands in the middle of the front column (column 6, row 3).
  - Formation: toys are sorted by role (Guard → melee → Drum → ranged → healer), then by generation order, and fill the enemy half from the front column, top to bottom. This mirrors how a player would set up and keeps healers behind.
- 2026-12-07 — **M0-T4.** `RunSession` holds the whole run. It changes only through `Apply(Command)`, `Tick()` and `ContinueAfterBattle()`. The belt (`Derive(seed, round, 0xBE17)`) and the army (`Derive(seed, round, 0xA2A7)`) come from their own per-round streams, so what players do never changes what the belt brings or whom they fight.
- 2026-12-07 — Rules the brief left open:
  - Order inside `Tick()`: the belt moves, parts at `X ≥ length` drop off, a part appears at `X = 0` if `BuildTick % interval == 0`, `BuildTick` grows, then the end of Build is checked. A part is on the belt for 229 ticks (11.4 s).
  - The next part is rolled when the previous one appears (`Upcoming`, `TicksToNextSpawn`), so the game can ring a second before a ★3 shows up.
  - The belt and hands are emptied at the end of Build; frames and toys stay. A new round starts with an empty belt.
  - `Ready` that does not change anything is rejected (keeps the log short); `Ready` flags reset every round.
  - A toy comes alive after any accepted command, and at the start of a round, since the limit may have grown. Frames are checked player by player, frame 0 then 1. The toy belongs to the frame's owner, whoever placed the last part.
  - Losing round 12 loses the run even with springs left (task: "after round 12 → Won / Lost"); the final boss is the last stand.
  - `MoveToy` to the toy's own cell is rejected ("same cell").
  - `Replay(seed, players, cfg, catalog, log, until)` applies the commands logged for a tick before that tick's `Tick()`, calls `ContinueAfterBattle()` itself, and throws if a logged command is rejected or left over.
- 2026-12-07 — `RunSession.PutOnBelt` is `internal` and exists only for tests (`InternalsVisibleTo("ToyLine.Core.Tests")`, the name of both the Unity and the .NET test assembly). Tests get the parts they need through a real `Grab`.
