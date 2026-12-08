using System;
using System.IO;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// Finds Assets/ToyLine/Data both under Unity (cwd = project root)
    /// and under `dotnet test` (cwd = bin folder) by walking up the directory tree.
    /// </summary>
    public static class TestData
    {
        private static string _dataDir;
        private static string _fixturesDir;
        private static PartCatalog _catalog;
        private static BalanceConfig _config;
        private static PartCatalog _rulesCatalog;
        private static BalanceConfig _rulesConfig;
        private static ArenaCatalog _arenas;

        public static string DataDir
        {
            get
            {
                if (_dataDir != null) return _dataDir;
                var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
                while (dir != null)
                {
                    var candidate = Path.Combine(dir.FullName, "Assets", "ToyLine", "Data");
                    if (Directory.Exists(candidate)) return _dataDir = candidate;
                    dir = dir.Parent;
                }
                throw new DirectoryNotFoundException("Assets/ToyLine/Data not found above " + Directory.GetCurrentDirectory());
            }
        }

        /// <summary>Assets/ToyLine/Tests/EditMode/Fixtures: frozen data for rule tests.</summary>
        public static string FixturesDir
        {
            get
            {
                if (_fixturesDir != null) return _fixturesDir;
                var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
                while (dir != null)
                {
                    var candidate = Path.Combine(dir.FullName, "Assets", "ToyLine", "Tests", "EditMode", "Fixtures");
                    if (Directory.Exists(candidate)) return _fixturesDir = candidate;
                    dir = dir.Parent;
                }
                throw new DirectoryNotFoundException("Assets/ToyLine/Tests/EditMode/Fixtures not found above " + Directory.GetCurrentDirectory());
            }
        }

        public static string ReadText(string fileName)
        {
            return File.ReadAllText(Path.Combine(DataDir, fileName));
        }

        /// <summary>The shipped parts.json (shared; tests must not modify it).</summary>
        public static PartCatalog Catalog
        {
            get { return _catalog ?? (_catalog = PartCatalog.FromJson(ReadText("parts.json"))); }
        }

        /// <summary>A fresh copy of the shipped balance.json, so a test may change it.</summary>
        public static BalanceConfig NewConfig()
        {
            return BalanceConfig.FromJson(ReadText("balance.json"));
        }

        /// <summary>The shipped balance.json (shared; tests must not modify it).</summary>
        public static BalanceConfig Config
        {
            get { return _config ?? (_config = NewConfig()); }
        }

        /// <summary>The shipped arenas.json, checked against the shipped balance (shared; tests must not modify it).</summary>
        public static ArenaCatalog Arenas
        {
            get { return _arenas ?? (_arenas = ArenaCatalog.FromJson(ReadText("arenas.json"), Config.Arena)); }
        }

        private static Rules _rules;

        /// <summary>The shipped parts, balance and maps together (shared; tests must not modify them).</summary>
        public static Rules Rules
        {
            get { return _rules ?? (_rules = new Rules(Config, Catalog, Arenas)); }
        }

        /// <summary>The shipped parts and maps with another balance (a test's modified copy).</summary>
        public static Rules RulesWith(BalanceConfig cfg)
        {
            return new Rules(cfg, Catalog, Arenas);
        }

        /// <summary>
        /// Frozen copy of the brief's original parts (Fixtures/rules-parts.json). Rule tests (stats, battle) use it,
        /// so tuning the shipped data never changes what they check.
        /// </summary>
        public static PartCatalog RulesCatalog
        {
            get { return _rulesCatalog ?? (_rulesCatalog = PartCatalog.FromJson(File.ReadAllText(Path.Combine(FixturesDir, "rules-parts.json")))); }
        }

        /// <summary>A fresh copy of the frozen balance (Fixtures/rules-balance.json), so a test may change it.</summary>
        public static BalanceConfig NewRulesConfig()
        {
            return BalanceConfig.FromJson(File.ReadAllText(Path.Combine(FixturesDir, "rules-balance.json")));
        }

        /// <summary>The frozen balance (shared; tests must not modify it).</summary>
        public static BalanceConfig RulesConfig
        {
            get { return _rulesConfig ?? (_rulesConfig = NewRulesConfig()); }
        }

        private static ArenaCatalog _rulesArenas;

        /// <summary>Frozen copy of the maps (Fixtures/rules-arenas.json), checked against the frozen balance.</summary>
        public static ArenaCatalog RulesArenas
        {
            get { return _rulesArenas ?? (_rulesArenas = ArenaCatalog.FromJson(File.ReadAllText(Path.Combine(FixturesDir, "rules-arenas.json")), RulesConfig.Arena)); }
        }

        /// <summary>The frozen parts and maps with a frozen balance (a fresh copy unless given).</summary>
        public static Rules FrozenRules(BalanceConfig cfg = null)
        {
            return new Rules(cfg ?? NewRulesConfig(), RulesCatalog, RulesArenas);
        }

        public static ToyBlueprint RulesToy(string head, string body, string tool, int headStars = 1, int bodyStars = 1, int toolStars = 1)
        {
            return new ToyBlueprint(new PartStack(RulesCatalog.Get(head), headStars), new PartStack(RulesCatalog.Get(body), bodyStars),
                new PartStack(RulesCatalog.Get(tool), toolStars));
        }

        public static PartStack P(string id, int stars = 1)
        {
            return new PartStack(Catalog.Get(id), stars);
        }

        public static ToyBlueprint Toy(string head, string body, string tool, int headStars = 1, int bodyStars = 1, int toolStars = 1)
        {
            return new ToyBlueprint(P(head, headStars), P(body, bodyStars), P(tool, toolStars));
        }
    }
}
