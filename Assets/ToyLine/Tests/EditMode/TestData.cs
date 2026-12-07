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
        private static PartCatalog _catalog;
        private static BalanceConfig _config;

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
