using BalkanBlock.Update;
using NUnit.Framework;

namespace BalkanBlock.Tests
{
    public sealed class UpdateCheckerTests
    {
        [Test]
        public void ParseReadsVersionUrlAndChecksum()
        {
            UpdateManifest manifest = UpdateChecker.Parse(
                "{\"version\":\"0.3.0\",\"url\":\"https://example.com/game.zip\",\"sha256\":\"abc123\"}");

            Assert.That(manifest, Is.Not.Null);
            Assert.That(manifest.version, Is.EqualTo("0.3.0"));
            Assert.That(manifest.url, Is.EqualTo("https://example.com/game.zip"));
            Assert.That(manifest.sha256, Is.EqualTo("abc123"));
        }

        [Test]
        public void ParseRejectsGarbageAndIncompleteManifests()
        {
            Assert.That(UpdateChecker.Parse("not json"), Is.Null);
            Assert.That(UpdateChecker.Parse(""), Is.Null);
            Assert.That(UpdateChecker.Parse("{\"version\":\"0.3.0\"}"), Is.Null);
            Assert.That(UpdateChecker.Parse("{\"url\":\"https://example.com/game.zip\"}"), Is.Null);
        }

        [Test]
        public void IsNewerComparesSemanticVersions()
        {
            Assert.That(UpdateChecker.IsNewer("0.2.0", "0.3.0"), Is.True);
            Assert.That(UpdateChecker.IsNewer("0.2.0", "0.2.1"), Is.True);
            Assert.That(UpdateChecker.IsNewer("1.0.0", "0.9.9"), Is.False);
            Assert.That(UpdateChecker.IsNewer("0.2.0", "0.2.0"), Is.False);
            Assert.That(UpdateChecker.IsNewer("0.3.0", "0.2.0"), Is.False);
        }

        [Test]
        public void IsNewerTreatsMissingLocalVersionAsOldestAndRejectsInvalidRemote()
        {
            Assert.That(UpdateChecker.IsNewer("", "0.1.0"), Is.True);
            Assert.That(UpdateChecker.IsNewer(null, "0.1.0"), Is.True);
            Assert.That(UpdateChecker.IsNewer("0.2.0", "banana"), Is.False);
            Assert.That(UpdateChecker.IsNewer("0.2.0", ""), Is.False);
        }
    }
}