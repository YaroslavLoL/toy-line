# Toy Line (working title)

Online co-op toy-assembly autobattler for 1–4 players: everyone grabs toy parts from one shared conveyor in real time,
builds wind-up toys from a head, a body and a tool, and the team's toys fight a generated army on a 12×6 table.
Unity 6.3 LTS, Windows / Steam.

- Brief: [`docs/brief.md`](docs/brief.md)
- M0 tasks: [`docs/m0-tasks.md`](docs/m0-tasks.md)
- M1 tasks (online co-op): [`docs/m1-tasks.md`](docs/m1-tasks.md)
- Decisions log: [`docs/DECISIONS.md`](docs/DECISIONS.md)
- M0 result and the fun check: [`docs/MILESTONE-M0.md`](docs/MILESTONE-M0.md)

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

## Open in Unity

Unity **6.3 LTS (6000.3.30f1)**. Packages, project settings and `.meta` files are committed (M0-T6), the same set as
Blind Lot: URP with the 2D Renderer, Input System only, uGUI + TextMeshPro, Test Framework, Newtonsoft JSON.

1. Unity Hub → **Projects → Add → Add project from disk** → pick this folder.
2. Open `Assets/ToyLine/Scenes/Main.unity` and press **Play**. The scene holds only the camera and `GameBoot`; the game
   is built from code (T7–T8).
3. Window → General → Test Runner → **EditMode** (Core tests, same as `dotnet test`) and **PlayMode** (game tests) → Run All.

Batchmode, with this project closed in the editor (`U=/Applications/Unity/Hub/Editor/6000.3.30f1/Unity.app/Contents/MacOS/Unity`
on macOS):

```bash
$U -batchmode -projectPath . -runTests -testPlatform EditMode -testResults Logs/editmode.xml -logFile Logs/editmode.log
```

```bash
$U -batchmode -projectPath . -runTests -testPlatform PlayMode -testResults Logs/playmode.xml -logFile Logs/playmode.log
```

Dev builds for friends (Windows x64 and macOS, Mono; Windows Build Support (Mono) must be installed in Unity Hub):
menu **ToyLine → Build**, or

```bash
$U -batchmode -quit -projectPath . -executeMethod ToyLine.Tools.BuildScript.BuildAll -logFile Logs/build.log
```

They land in `Build/Windows/` and `Build/macOS/` with `steam_appid.txt` and a README, zipped to
`Build/ToyLine-Windows.zip` and `Build/ToyLine-macOS.zip` (`docs/MILESTONE-M1.md`, "Як роздати збірку друзям").

Project setup is a script, `Assets/ToyLine/Tools/Editor/ProjectSetup.cs` (menu **ToyLine → Setup**); it is idempotent and
already applied. It creates the URP assets, the `Main` scene and `Data/GameData.asset` (points at `parts.json`,
`balance.json`, `Strings.csv`), and sets Active Input Handling to the Input System package.
