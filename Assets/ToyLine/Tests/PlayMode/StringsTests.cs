using NUnit.Framework;

namespace ToyLine.Game.Tests
{
    public class StringsTests
    {
        [Test]
        public void ParsesQuotedFieldsAndFormatsInvariant()
        {
            var rows = Strings.ParseCsv("key,en\r\nx.n,{0:N0}\na.b,\"Say \"\"hi\"\", then go\"\n");
            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual(new[] { "a.b", "Say \"hi\", then go" }, rows[2]);

            Strings.Load("key,en\nx.n,{0:N0}\nx.line,one\\ntwo\n");
            Assert.AreEqual("12,500", Strings.Format("x.n", 12500));
            Assert.AreEqual("one\ntwo", Strings.Get("x.line"));
        }

        [TearDown]
        public void Reload()
        {
            var data = UnityEngine.Resources.FindObjectsOfTypeAll<GameData>();
            if (data.Length > 0 && data[0].IsComplete) Strings.Load(data[0].StringsCsv);
        }
    }
}
