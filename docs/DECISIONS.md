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
- 2026-12-07 — **M0-T5. Bots.** `IBuildPolicy.Next(run, player, ref rng)` returns one command or null. `BotRunner` gives each bot its own stream (`Derive(policySeed, player)`), waits `U(12, 24)` ticks (inclusive) before a bot's first action of a round and after every action, and bots due in the same tick act in player order. Bots only use their own frames and toys.
- 2026-12-07 — Bot rules the task left open, or changed after the first runs:
  - GreedyBot and SynergyBot scrap their weakest toy when a full frame waits at the toy limit and is worth more (stars; SynergyBot adds 5 for a toy of its family). Without this both frames stay full and the bot stops building for the rest of the run.
  - SynergyBot, change from the task: below the toy limit it also takes any part that fits ("a toy now beats no toy"; it is scrapped for a family toy later), and another family's part may go into any frame that still leaves two slots for its family, not only as the last part. With the strict rule it built 1.1 toys in round 1 and lost round 1 in 61% of solo runs (87% with 4 players).
  - SynergyBot order: merge onto its toy → open slot for its family → another family's part that keeps the toy in the family → any open slot (below the limit) → merge onto a frame; then more stars, then nearer the end of the belt. Merging onto unfinished frames first slowed toys down.
- 2026-12-07 — **Sim report.** Battles count only when the team has at least one toy; battle length and timeouts are over all bots. "Losing gets likelier" = mean loss chance of rounds 1–4 < 5–8 < 9–12 for SynergyBot (all team sizes); "bosses are the hardest" = round 6 above rounds 5 and 7, round 12 the highest. The per-family target pools all team sizes; a solo-only row is added because M0 is checked solo. The determinism check (1000 SynergyBot runs, each twice and through `Replay`) runs in `sim`; `dotnet test` runs 100 (5 s in Debug). The full `sim` takes 52 s on 4 cores (target < 5 min).
- 2026-12-07 — **Tuning, was → now, why.** First run with the brief's numbers: RandomBot won 57% solo, Tin SynergyBot 97% (Plush 17%), more players made runs easier, bosses lost 0–5%.
  - Part numbers (`parts.json`):
    - HP: Tin Can 40 → 110, Plush Belly 60 → 180, Wood Block 30 → 100, Bear +10 → +35.
    - Damage: Saw 4 → 6, Hammer 12 → 20, Cork 5 → 11, Slingshot 6 → 11, Drum 2 → 5, Owl +1 → +3; Wrench heal 6 → 10.
    - Armor: Tin Can 2 → 1, Knight +2 → +1.
    - Why: damage is `max(1, dmg − armor)`. With hits of 2–12 and Tin armor of 4–11, Tin toys took 1 damage from almost everything, and a 6-toy Tin team beat every other family in 100% of duels. HP and damage went up about 2.5× while armor stayed small, so armor still matters and nothing is immune. Wood battles also lasted only 5 s.
  - Synergies (`balance.json`): Tin armor [2, 4, 7] → [1, 2, 4]; Plush regen [1, 2, 4] → [2, 3, 5]; Wood interval [15, 30, 45]% → [10, 15, 20]%.
    - Why: family balance. Wood at −45% won 95–100% of 6 v 6 duels.
    - Solo SynergyBot by family is now Tin 41%, Plush 33%, Wood 34%.
  - Army budget base 6 → 8 (per round stays 4). Solo round 1 is now 2 toys + 2 stars, and losing gets likelier round by round.
  - `playerScalePercent` [100, 180, 260, 340] → [100, 210, 320, 430]. Bots fill the toy limit × players and get synergies more easily in bigger teams, so 2–4 SynergyBots won 50–70% against a 47% solo. They are now within 8 pp of solo.
  - New `bossScalePercent` [100, 125, 150, 175] scales boss HP and damage by team size. Before, boss HP scaled with `playerScalePercent` and damage did not, so in a 4-player game the boss was a punching bag (round 6 lost 0–1%, and its timeouts counted).
  - Jack-in-the-Box HP 400 → 1700, damage 10 → 30; Tin General HP 900 → 2200, damage 8 → 20. With the new HP and damage, the old bosses died in seconds. Now a boss round is a spike: solo SynergyBot loses round 6 in 35% of runs, round 12 in 57%, and no other round above 28%.
  - Unchanged: belt intervals and star odds, toy limits, build time, synergy thresholds.
- 2026-12-07 — **❌ RandomBot: wins < 2% and median losing round 4–6** (now 20% and round 12). Not fixable with numbers. Rule changes for the person to decide:
  - Why it fails:
    - With 12 parts, merging is easy. By round 4 every bot has ★3 on nearly every part: RandomBot solo has 33.8 stars of a possible 36 (`stars_r4` in `balance.csv`). Late rounds don't move this: RandomBot round 12 has 53.9 of 54.
    - From then on, the belt no longer decides anything; only which parts a toy is made of does. That difference shows mainly at the bosses: RandomBot loses round 6 in 43% of runs vs 35% for SynergyBot, and round 12 in 71% vs 57%.
    - An army strong enough to beat RandomBot by round 5 also beats SynergyBot: with budget base 10 and +6 per round, SynergyBot won 7% and RandomBot 5%.
  - Proposals:
    1. A part sink, so the belt matters all run. Merge only equal stars (★1 + ★1 = ★2, ★2 + ★2 = ★3: 4 parts for ★3 instead of 3), or more parts per family (M2's 30 parts make a match rarer).
    2. Also an M0 fun-check question: after round 4, is Build still interesting when all toys are ★3?
  - Related: losing round 12 ends the run even with springs left (T4 decision), so every bot's median losing round is 12. If a lost final round cost a spring and replayed the boss instead, runs would be longer and more forgiving.
- 2026-12-07 — **❌ SynergyBot by family, all team sizes pooled** (Tin −11 pp; solo is within ±6). Tin is fine solo (41%) but weak in teams (17–24%).
  - Likely cause: big battles favour range (Slingshot 4, Cork 3) and many overlapping Drum auras, while every Tin toy is a slow melee unit.
  - Second cause: with 2–4 players, every family reaches synergy level 3 without coordinating (thresholds 2/4/6 count toys of the whole team). Wood's level 3 then outweighs Tin's.
  - Proposal for M1, when co-op is checked: thresholds that grow with the team (e.g. 2/4/6 per player). Then a team must agree on a family to get a bonus, which is what the brief wants ("для бонусу треба домовлятися"). Then retune per family.
- 2026-12-07 — **Decision (person): no merge rule change in M0.** "Merge only equal stars" waits for M2, when there are 30 parts and a match gets rarer. Revisit the RandomBot ❌ and `stars_r4` then. The round 12 question (a lost final round ends the run vs costs a spring and replays the boss) is unanswered; the default stays: it ends the run.
- 2026-12-07 — **M0-T6.** Unity 6.3 LTS (6000.3.30f1) on Apple Silicon. Packages copied from Blind Lot (`manifest.json` and `packages-lock.json` are identical): URP 17.3.0, uGUI 2.0.0 (TextMeshPro is part of it), Input System 1.20.2, Test Framework 1.6.0, Newtonsoft JSON 3.2.2. Assemblies: `ToyLine.Game` (Core, Input System, uGUI, TMP), `ToyLine.Tools.Editor` (Editor only), `ToyLine.Game.Tests` (PlayMode).
- 2026-12-07 — `ProjectSetup` is Blind Lot's, renamed. One addition: it sets Active Input Handling to "Input System package" itself (`activeInputHandler` in ProjectSettings.asset through `SerializedObject`; there is no public API), so a fresh checkout needs no clicks. The editor reads the value at start.
- 2026-12-07 — Opening a folder without `ProjectSettings/` makes Unity treat it as a new project and add its template packages (Purchasing, Analytics, Timeline, AI Navigation, Collab, IDE plugins…) to `manifest.json`. They were removed by restoring Blind Lot's manifest before the next start, and the lock file matches again.
- 2026-12-07 — `GameBoot` (T6) only loads `GameData` and builds the Core catalog and config, so a broken `parts.json` or `balance.json` fails `MainSceneRunsWithoutErrors`. `Strings.csv` holds only the title until T7 brings `Strings` and `StringsTableTests`. Batchmode: EditMode 105/105 (the same tests as `dotnet test`), PlayMode 1/1.
