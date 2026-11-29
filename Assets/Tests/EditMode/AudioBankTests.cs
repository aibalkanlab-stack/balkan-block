using System.Collections.Generic;
using System.Reflection;
using BalkanBlock.Audio;
using BalkanBlock.Effects;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace BalkanBlock.Tests
{
    public sealed class AudioBankTests
    {
        private GameObject soundObject;
        private SoundBank bank;

        [SetUp]
        public void SetUp()
        {
            soundObject = new GameObject("Audio bank test");
            bank = soundObject.AddComponent<SoundBank>();
            bank.Initialize(new BalkanBlock.Core.SettingsModel());
        }

        [TearDown]
        public void TearDown()
        {
            if (soundObject != null)
            {
                Object.DestroyImmediate(soundObject);
            }
        }

        [TestCase(SoundId.Rifle)]
        [TestCase(SoundId.Shotgun)]
        [TestCase(SoundId.Sniper)]
        [TestCase(SoundId.Reload)]
        [TestCase(SoundId.ReloadDone)]
        [TestCase(SoundId.Land)]
        [TestCase(SoundId.FootstepStone)]
        [TestCase(SoundId.FootstepWood)]
        [TestCase(SoundId.FootstepDirt)]
        [TestCase(SoundId.FootstepMetal)]
        [TestCase(SoundId.ImpactStone)]
        [TestCase(SoundId.ImpactMetal)]
        [TestCase(SoundId.ImpactWood)]
        [TestCase(SoundId.ImpactGlass)]
        [TestCase(SoundId.ImpactFlesh)]
        [TestCase(SoundId.Explosion)]
        public void GameplaySoundsUseImportedFoley(SoundId id)
        {
            AudioClip clip = bank.GetClip(id);

            Assert.That(clip, Is.Not.Null, id.ToString());
            Assert.That(clip.name, Does.StartWith("BB_"));
            Assert.That(clip.length, Is.GreaterThan(0.02f));
            Assert.That(clip.length, Is.LessThanOrEqualTo(4f));
            Assert.That(clip.channels, Is.EqualTo(1));
            AudioImporter importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
            Assert.That(importer, Is.Not.Null);
            Assert.That(importer.defaultSampleSettings.sampleRateSetting, Is.EqualTo(AudioSampleRateSetting.OverrideSampleRate));
            Assert.That(importer.defaultSampleSettings.sampleRateOverride, Is.EqualTo(48000));

            bank.Play(id);
            Assert.That(bank.LastPlayedClip, Is.Not.Null);
            Assert.That(bank.LastPlayedClip.loadState, Is.EqualTo(AudioDataLoadState.Loaded));
            Object.DestroyImmediate(soundObject);
            AudioClip retained = clip;
            soundObject = null;
            Assert.That(retained, Is.Not.Null);
            Assert.That(retained.name, Does.StartWith("BB_"));
        }

        [TestCase("gun-rifle", 3)]
        [TestCase("gun-shotgun", 3)]
        [TestCase("gun-sniper", 3)]
        [TestCase("gun-reload", 3)]
        [TestCase("move-landing", 3)]
        [TestCase("foot-concrete", 6)]
        [TestCase("foot-wood", 6)]
        [TestCase("foot-grass", 5)]
        [TestCase("foot-metal-stairs", 6)]
        [TestCase("impact-stone", 2)]
        [TestCase("impact-metal", 2)]
        [TestCase("impact-wood", 2)]
        [TestCase("impact-glass", 2)]
        [TestCase("impact-punch", 2)]
        [TestCase("exp-grenade", 2)]
        public void ImportedFoleyHasAudibleSignalWithoutClipping(string family, int expectedCount)
        {
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Resources/Audio/Foley" });
            List<AudioClip> clips = new List<AudioClip>();
            foreach (string guid in guids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(assetPath).StartsWith($"BB_{family}-"))
                {
                    clips.Add(AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath));
                }
            }

            Assert.That(clips.Count, Is.EqualTo(expectedCount), family);
            foreach (AudioClip clip in clips)
            {
                float[] samples = new float[clip.samples * clip.channels];
                clip.GetData(samples, 0);
                float peak = 0f;
                foreach (float sample in samples)
                {
                    peak = Mathf.Max(peak, Mathf.Abs(sample));
                }

                Assert.That(peak, Is.GreaterThan(0.01f), $"{clip.name} is effectively silent");
                Assert.That(peak, Is.LessThanOrEqualTo(1.001f), $"{clip.name} clips after import");
            }
        }

        [TestCase(SoundId.Rifle)]
        [TestCase(SoundId.Shotgun)]
        [TestCase(SoundId.Sniper)]
        [TestCase(SoundId.Reload)]
        [TestCase(SoundId.Land)]
        [TestCase(SoundId.FootstepStone)]
        [TestCase(SoundId.ImpactMetal)]
        [TestCase(SoundId.Explosion)]
        public void RepeatedFoleyUsesDistinctRecordings(SoundId id)
        {
            bank.Play(id);
            AudioClip first = bank.LastPlayedClip;
            bank.Play(id);
            AudioClip second = bank.LastPlayedClip;

            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(second.name, Is.Not.EqualTo(first.name));
        }

        [Test]
        public void EveryImportedFoleyVariantCanBeSelected()
        {
            FieldInfo variantsField = typeof(SoundBank).GetField(
                "foleyVariants", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo randomField = typeof(SoundBank).GetField(
                "cosmeticRandom", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo historyField = typeof(SoundBank).GetField(
                "lastPlayed", BindingFlags.Instance | BindingFlags.NonPublic);
            var variants = (Dictionary<SoundId, AudioClip[]>)variantsField.GetValue(bank);
            var history = (Dictionary<SoundId, AudioClip>)historyField.GetValue(bank);
            AudioClip[] expected = variants[SoundId.ImpactStone];
            HashSet<AudioClip> played = new HashSet<AudioClip>();

            for (int seed = 0; seed < 64; seed++)
            {
                history.Clear();
                randomField.SetValue(bank, new System.Random(seed));
                bank.Play(SoundId.ImpactStone);
                played.Add(bank.LastPlayedClip);
            }

            Assert.That(expected.Length, Is.GreaterThan(1));
            Assert.That(played, Is.EquivalentTo(expected));
        }

        [Test]
        public void ReinitializingPreservesGeneratedClips()
        {
            FieldInfo generatedField = typeof(SoundBank).GetField(
                "generatedClips", BindingFlags.Instance | BindingFlags.NonPublic);
            var generated = (Dictionary<SoundId, AudioClip>)generatedField.GetValue(bank);
            var before = new Dictionary<SoundId, AudioClip>(generated);

            bank.Initialize(new BalkanBlock.Core.SettingsModel());

            var after = (Dictionary<SoundId, AudioClip>)generatedField.GetValue(bank);
            Assert.That(after.Count, Is.EqualTo(before.Count));
            foreach (KeyValuePair<SoundId, AudioClip> entry in before)
            {
                Assert.That(after[entry.Key], Is.SameAs(entry.Value), entry.Key.ToString());
            }
        }

        [Test]
        public void RepeatedFoleyIsLimitedToTwoSimultaneousVoices()
        {
            FieldInfo poolField = typeof(SoundBank).GetField(
                "globalSources", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(poolField, Is.Not.Null, "Global playback has no bounded voice pool");
            var voices = (List<AudioSource>)poolField.GetValue(bank);

            for (int i = 0; i < 8; i++)
            {
                bank.Play(SoundId.Rifle);
            }

            int activeRifleVoices = 0;
            foreach (AudioSource voice in voices)
            {
                if (voice.isPlaying && voice.clip != null && voice.clip.name.StartsWith("BB_gun-rifle"))
                {
                    activeRifleVoices++;
                }
            }

            Assert.That(activeRifleVoices, Is.GreaterThan(0));
            Assert.That(activeRifleVoices, Is.LessThanOrEqualTo(2));
        }

        [Test]
        public void PlaybackHistoryKeepsTheSelectedClipForEachSound()
        {
            bank.Play(SoundId.Rifle);
            bank.Play(SoundId.Shell);

            Assert.That(bank.GetLastPlayedClip(SoundId.Rifle), Is.Not.Null);
            Assert.That(bank.GetLastPlayedClip(SoundId.Rifle).name, Does.StartWith("BB_gun-rifle"));
            Assert.That(bank.GetLastPlayedClip(SoundId.Shell).name, Is.EqualTo("Tone"));
            Assert.That(bank.LastPlayedClip, Is.EqualTo(bank.GetLastPlayedClip(SoundId.Shell)));
        }

        [Test]
        public void MaterialFootstepsUseTheExpectedSurfaceFamily()
        {
            Assert.That(FootstepSounds.For(ImpactMaterial.Stone), Is.EqualTo(SoundId.FootstepStone));
            Assert.That(FootstepSounds.For(ImpactMaterial.Brick), Is.EqualTo(SoundId.FootstepStone));
            Assert.That(FootstepSounds.For(ImpactMaterial.Wood), Is.EqualTo(SoundId.FootstepWood));
            Assert.That(FootstepSounds.For(ImpactMaterial.Dirt), Is.EqualTo(SoundId.FootstepDirt));
            Assert.That(FootstepSounds.For(ImpactMaterial.Metal), Is.EqualTo(SoundId.FootstepMetal));
            Assert.That(FootstepSounds.For(ImpactMaterial.Cloth), Is.EqualTo(SoundId.FootstepDirt));
        }

        [Test]
        public void FoleyPlaybackHonorsVolumeBounds()
        {
            bank.Play(SoundId.Rifle, 2f);
            Assert.That(bank.GetComponent<AudioSource>().volume, Is.EqualTo(1f));

            bank.PlayAt(SoundId.ImpactStone, Vector3.zero, -1f);
            AudioSource spatial = bank.SpatialSources[0];
            Assert.That(spatial.volume, Is.EqualTo(0f));
            Assert.That(spatial.clip, Is.Not.Null);
        }
    }
}
