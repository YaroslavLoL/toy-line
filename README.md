# Toy Line (working title)

Online co-op toy-assembly autobattler for 1–4 players: everyone grabs toy parts from one shared conveyor in real time,
builds wind-up toys from a head, a body and a tool, and the team's toys fight a generated army on a 12×6 table.
Unity 6.3 LTS, Windows / Steam.

- Brief: [`docs/brief.md`](docs/brief.md)
- M0 tasks: [`docs/m0-tasks.md`](docs/m0-tasks.md)
- Decisions log: [`docs/DECISIONS.md`](docs/DECISIONS.md)

## Core without Unity

Everything the game decides lives in `Assets/ToyLine/Core` (pure C#). The same code builds under .NET 8:

```
dotnet test dotnet/ToyLine.Core.Tests
dotnet run -c Release --project dotnet/ToyLine.Cli -- sim --runs 2000 --players 1,2,3,4 --seed 1 --out Reports/
dotnet run -c Release --project dotnet/ToyLine.Cli -- bench
```

`sim` plays whole runs with three bots (Random, Greedy, Synergy) for each team size and writes
[`Reports/balance.md`](Reports/balance.md) (the brief's §5 targets, ✅/❌) and `Reports/balance.csv`.
Tuning lives in `Assets/ToyLine/Data/parts.json` and `balance.json`; rule tests use frozen copies in
`Assets/ToyLine/Tests/EditMode/Fixtures`, so tuning never breaks them.
