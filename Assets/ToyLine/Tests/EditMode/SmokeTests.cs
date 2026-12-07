using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    public class SmokeTests
    {
        [Test]
        public void CoreVersionIsSet()
        {
            Assert.IsFalse(string.IsNullOrEmpty(CoreInfo.Version));
        }
    }
}
