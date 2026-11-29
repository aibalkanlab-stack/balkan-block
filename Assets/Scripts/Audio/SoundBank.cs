using System;
using System.Collections.Generic;
using BalkanBlock.Core;
using UnityEngine;

namespace BalkanBlock.Audio
{
    public enum SoundId
    {
        Rifle,
        Shotgun,
        Sniper,
        Reload,
        Jump,
        Land,
        Footstep,
        Hit,
        Kill,
        Death,
        Coin,
        Click,
        Empty,
        GrenadeThrow,
        Explosion,
        Pickup,
        Headshot,
        ReloadDone,
        Shell,
        ImpactStone,
        ImpactMetal,
        ImpactWood,
        ImpactGlass,
        ImpactFlesh,
        FootstepStone,
        FootstepWood,
        FootstepDirt,
        FootstepMetal
    }

    public sealed class SoundBank : MonoBehaviour
    {
        private readonly Dictionary<SoundId, AudioClip> clips = new Dictionary<SoundId, AudioClip>();
        private readonly Dictionary<SoundId, AudioClip> generatedClips = new Dictionary<SoundId, AudioClip>();
        private readonly Dictionary<SoundId, AudioClip[]> foleyVariants = new Dictionary<SoundId, AudioClip[]>();
        private readonly Dictionary<SoundId, AudioClip> lastPlayed = new Dictionary<SoundId, AudioClip>();
        private readonly List<AudioSource> globalSources = new List<AudioSource>();
        private readonly List<SoundId> globalVoiceSounds = new List<SoundId>();
        private readonly List<AudioSource> spatialSources = new List<AudioSource>();
        private AudioSource source;
        private AudioClip lastPlayedClip;
        private SettingsModel settings = new SettingsModel();
        private System.Random cosmeticRandom = new System.Random(481516);
        private int spatialCursor;
        private const int MaxVoicesPerSound = 2;

        public int SpatialSourceCount => spatialSources.Count;
        public IReadOnlyList<AudioSource> SpatialSources => spatialSources;
        public AudioClip LastPlayedClip => lastPlayedClip;

        public AudioClip GetLastPlayedClip(SoundId id)
        {
            return lastPlayed.TryGetValue(id, out AudioClip clip) ? clip : null;
        }

        public AudioClip GetClip(SoundId id)
        {
            if (foleyVariants.TryGetValue(id, out AudioClip[] variants))
            {
                return variants[cosmeticRandom.Next(variants.Length)];
            }

            return clips.TryGetValue(id, out AudioClip clip) ? clip : null;
        }

        public AudioClip PeekClip(SoundId id)
        {
            if (foleyVariants.TryGetValue(id, out AudioClip[] variants))
            {
                return variants[0];
            }

            return clips.TryGetValue(id, out AudioClip clip) ? clip : null;
        }

        public void Initialize(SettingsModel model)
        {
            settings = model;
            source = GetComponent<AudioSource>();
            if (source == null)
            {
                source = gameObject.AddComponent<AudioSource>();
            }

            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.volume = 1f;
            CreateGlobalPool();
            CreateFoleyVariants();
            CreateClips();
            CreateSpatialPool();
        }

        public void SetSettings(SettingsModel model)
        {
            settings = model;
            foreach (AudioSource audio in globalSources)
            {
                audio.volume = 1f;
            }
        }

        public void Play(SoundId id, float volume = 1f)
        {
            if (globalSources.Count == 0 || !TrySelectClip(id, out AudioClip clip))
            {
                return;
            }

            lastPlayedClip = clip;
            int voiceIndex = SelectGlobalVoice(id);
            AudioSource audio = globalSources[voiceIndex];
            audio.Stop();
            audio.clip = clip;
            audio.volume = Mathf.Clamp01(volume);
            audio.pitch = CosmeticPitch(id);
            globalVoiceSounds[voiceIndex] = id;
            audio.Play();
        }

        private int SelectGlobalVoice(SoundId id)
        {
            int freeVoice = -1;
            int sameSoundVoices = 0;
            int oldestSameVoice = -1;
            float oldestSameTime = -1f;
            for (int i = 0; i < globalSources.Count; i++)
            {
                AudioSource audio = globalSources[i];
                if (!audio.isPlaying)
                {
                    if (freeVoice < 0)
                    {
                        freeVoice = i;
                    }

                    continue;
                }

                if (globalVoiceSounds[i] == id)
                {
                    sameSoundVoices++;
                    if (audio.time > oldestSameTime)
                    {
                        oldestSameTime = audio.time;
                        oldestSameVoice = i;
                    }
                }
            }

            if (sameSoundVoices >= MaxVoicesPerSound)
            {
                return oldestSameVoice;
            }

            if (freeVoice >= 0)
            {
                return freeVoice;
            }

            int oldestVoice = 0;
            float oldestTime = -1f;
            for (int i = 0; i < globalSources.Count; i++)
            {
                if (globalSources[i].time > oldestTime)
                {
                    oldestTime = globalSources[i].time;
                    oldestVoice = i;
                }
            }

            return oldestVoice;
        }

        public void PlayAt(SoundId id, Vector3 position, float volume = 1f)
        {
            if (spatialSources.Count == 0 || !TrySelectClip(id, out AudioClip clip))
            {
                return;
            }

            lastPlayedClip = clip;
            AudioSource audio = spatialSources[spatialCursor];
            spatialCursor = (spatialCursor + 1) % spatialSources.Count;
            audio.Stop();
            audio.gameObject.SetActive(true);
            audio.transform.position = position;
            audio.clip = clip;
            audio.volume = Mathf.Clamp01(volume);
            audio.pitch = CosmeticPitch(id);
            audio.Play();
        }

        private void Update()
        {
            for (int i = 0; i < spatialSources.Count; i++)
            {
                AudioSource audio = spatialSources[i];
                if (audio.gameObject.activeSelf && !audio.isPlaying)
                {
                    audio.gameObject.SetActive(false);
                }
            }
        }

        private float CosmeticPitch(SoundId id)
        {
            return id == SoundId.Rifle || id == SoundId.Shotgun || id == SoundId.Sniper || id == SoundId.Shell
                ? 0.97f + (float)cosmeticRandom.NextDouble() * 0.06f
                : 1f;
        }

        private bool TrySelectClip(SoundId id, out AudioClip clip)
        {
            clip = null;
            if (foleyVariants.TryGetValue(id, out AudioClip[] variants))
            {
                int index = variants.Length > 1
                    ? cosmeticRandom.Next(variants.Length)
                    : 0;
                if (variants.Length > 1 && lastPlayed.TryGetValue(id, out AudioClip previous)
                    && variants[index] == previous)
                {
                    index = (index + 1) % variants.Length;
                }

                clip = variants[index];
                lastPlayed[id] = clip;
                return true;
            }

            if (clips.TryGetValue(id, out clip))
            {
                lastPlayed[id] = clip;
                return true;
            }

            return false;
        }

        private void CreateFoleyVariants()
        {
            AddVariants(SoundId.Rifle, "gun-rifle");
            AddVariants(SoundId.Shotgun, "gun-shotgun");
            AddVariants(SoundId.Sniper, "gun-sniper");
            AddVariants(SoundId.Reload, "gun-reload");
            AddVariants(SoundId.ReloadDone, "gun-reload");
            AddVariants(SoundId.Land, "move-landing");
            AddVariants(SoundId.FootstepStone, "foot-concrete");
            AddVariants(SoundId.FootstepWood, "foot-wood");
            AddVariants(SoundId.FootstepDirt, "foot-grass");
            AddVariants(SoundId.FootstepMetal, "foot-metal-stairs");
            AddVariants(SoundId.ImpactStone, "impact-stone");
            AddVariants(SoundId.ImpactMetal, "impact-metal");
            AddVariants(SoundId.ImpactWood, "impact-wood");
            AddVariants(SoundId.ImpactGlass, "impact-glass");
            AddVariants(SoundId.ImpactFlesh, "impact-punch");
            AddVariants(SoundId.Explosion, "exp-grenade");
        }

        private void AddVariants(SoundId id, string prefix)
        {
            List<AudioClip> loaded = new List<AudioClip>();
            for (int i = 1; i <= 12; i++)
            {
                string number = i.ToString("00");
                AudioClip clip = Resources.Load<AudioClip>($"Audio/Foley/BB_{prefix}-{number}");
                if (clip == null)
                {
                    for (int step = 1; step <= 6; step++)
                    {
                        clip = Resources.Load<AudioClip>($"Audio/Foley/BB_{prefix}-{number}_step{step}");
                        if (clip != null)
                        {
                            loaded.Add(clip);
                        }
                    }
                }

                if (clip != null && !loaded.Contains(clip))
                {
                    loaded.Add(clip);
                }
            }

            if (loaded.Count > 0)
            {
                foleyVariants[id] = loaded.ToArray();
            }
        }

        private void CreateGlobalPool()
        {
            if (globalSources.Count > 0)
            {
                return;
            }

            globalSources.Add(source);
            globalVoiceSounds.Add(SoundId.Click);
            int count = Application.platform == RuntimePlatform.WebGLPlayer || settings.QualityLevel == 0 ? 4 : 8;
            for (int i = 1; i < count; i++)
            {
                GameObject go = new GameObject($"GlobalSFX_{i}");
                go.transform.SetParent(transform, false);
                AudioSource audio = go.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 0f;
                audio.dopplerLevel = 0f;
                audio.volume = 1f;
                globalSources.Add(audio);
                globalVoiceSounds.Add(SoundId.Click);
            }
        }

        private void CreateSpatialPool()
        {
            if (spatialSources.Count > 0)
            {
                return;
            }

            int count = Application.platform == RuntimePlatform.WebGLPlayer || settings.QualityLevel == 0 ? 12 : 24;
            for (int i = 0; i < count; i++)
            {
                GameObject go = new GameObject($"SFX_{i}");
                go.transform.SetParent(transform, false);
                AudioSource audio = go.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;
                audio.rolloffMode = AudioRolloffMode.Logarithmic;
                audio.minDistance = 7f;
                audio.maxDistance = 55f;
                audio.dopplerLevel = 0f;
                audio.volume = 1f;
                go.SetActive(false);
                spatialSources.Add(audio);
            }
        }

        private void CreateClips()
        {
            if (generatedClips.Count > 0)
            {
                return;
            }

            if (!foleyVariants.ContainsKey(SoundId.FootstepStone))
            {
                clips[SoundId.Footstep] = CreateGun(0.065f, 95f, 25, 10);
            }

            clips[SoundId.Jump] = CreateTone(SoundId.Jump, "Tone", 0.12f, 210f, 0.24f, false);
            clips[SoundId.Hit] = CreateTone(SoundId.Hit, "Tone", 0.07f, 1050f, 0.42f, false);
            clips[SoundId.Headshot] = CreateSuccess(SoundId.Headshot, "Success", 0.16f, new[] { 1320f, 1760f });
            clips[SoundId.Kill] = CreateSuccess(SoundId.Kill, "Success", 0.26f, new[] { 660f, 880f, 1100f });
            clips[SoundId.Death] = CreateSuccess(SoundId.Death, "Success", 0.42f, new[] { 300f, 220f, 150f });
            clips[SoundId.Coin] = CreateSuccess(SoundId.Coin, "Success", 0.16f, new[] { 990f, 1320f });
            clips[SoundId.Click] = CreateTone(SoundId.Click, "Tone", 0.055f, 520f, 0.28f, true);
            clips[SoundId.Empty] = CreateTone(SoundId.Empty, "Tone", 0.045f, 170f, 0.32f, true);
            clips[SoundId.GrenadeThrow] = CreateTone(SoundId.GrenadeThrow, "Tone", 0.13f, 340f, 0.26f, true);
            clips[SoundId.Pickup] = CreateSuccess(SoundId.Pickup, "Success", 0.18f, new[] { 740f, 990f });
            if (!foleyVariants.ContainsKey(SoundId.ReloadDone))
            {
                clips[SoundId.ReloadDone] = CreateTone(SoundId.ReloadDone, "Tone", 0.085f, 920f, 0.3f, true);
            }

            clips[SoundId.Shell] = CreateTone(SoundId.Shell, "Tone", 0.038f, 1480f, 0.14f, true);
        }

        private AudioClip CreateGun(float duration, float frequency, float noiseAmount, float bassAmount)
        {
            const int sampleRate = 44100;
            int sampleCount = Mathf.CeilToInt(duration * sampleRate);
            float[] data = new float[sampleCount];
            System.Random random = new System.Random(sampleCount * 31 + (int)frequency);
            for (int i = 0; i < sampleCount; i++)
            {
                float t = (float)i / sampleRate;
                float progress = (float)i / sampleCount;
                float envelope = Mathf.Exp(-progress * 9f);
                float crackEnvelope = Mathf.Exp(-progress * 34f);
                float noise = ((float)random.NextDouble() * 2f - 1f) * noiseAmount / 100f;
                float body = Mathf.Sin(2f * Mathf.PI * (frequency * t - frequency * 0.7f * t * t)) * bassAmount / 100f;
                float sub = Mathf.Sin(2f * Mathf.PI * (frequency * 0.42f * t - frequency * 0.24f * t * t)) * bassAmount / 135f;
                float click = Mathf.Sin(2f * Mathf.PI * 1800f * t) * 0.11f;
                data[i] = Mathf.Clamp((noise * envelope + body * envelope + sub * envelope + click * crackEnvelope) * 0.72f, -1f, 1f);
            }

            return MakeGeneratedClip(SoundId.Footstep, "Gun", data, sampleRate);
        }

        private AudioClip CreateTone(SoundId id, string name, float duration, float frequency, float amplitude, bool noisy)
        {
            const int sampleRate = 44100;
            int sampleCount = Mathf.CeilToInt(duration * sampleRate);
            float[] data = new float[sampleCount];
            System.Random random = new System.Random((int)frequency);
            for (int i = 0; i < sampleCount; i++)
            {
                float progress = (float)i / sampleCount;
                float envelope = Mathf.Sin(progress * Mathf.PI) * Mathf.Exp(-progress * 2f);
                float tone = Mathf.Sin(2f * Mathf.PI * frequency * i / sampleRate) * amplitude * envelope;
                float noise = noisy ? ((float)random.NextDouble() * 2f - 1f) * 0.22f * envelope : 0f;
                data[i] = Mathf.Clamp(tone + noise, -1f, 1f);
            }

            return MakeGeneratedClip(id, name, data, sampleRate);
        }

        private AudioClip CreateSuccess(SoundId id, string name, float duration, float[] frequencies)
        {
            const int sampleRate = 44100;
            int sampleCount = Mathf.CeilToInt(duration * sampleRate);
            float[] data = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                float t = (float)i / sampleRate;
                int note = Mathf.Min(frequencies.Length - 1, (int)(t / duration * frequencies.Length));
                float local = t / duration * frequencies.Length - note;
                float envelope = Mathf.Sin(Mathf.Clamp01(local) * Mathf.PI) * (1f - local * 0.45f);
                data[i] = Mathf.Sin(2f * Mathf.PI * frequencies[note] * t) * 0.24f * envelope;
            }

            return MakeGeneratedClip(id, name, data, sampleRate);
        }

        private AudioClip MakeGeneratedClip(SoundId id, string name, float[] data, int sampleRate)
        {
            AudioClip clip = MakeClip(name, data, sampleRate);
            clips[id] = clip;
            generatedClips[id] = clip;
            return clip;
        }

        private static AudioClip MakeClip(string name, float[] data, int sampleRate)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, sampleRate, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        private void OnDestroy()
        {
            foreach (AudioClip clip in generatedClips.Values)
            {
                if (clip != null)
                {
                    Destroy(clip);
                }
            }

            clips.Clear();
            generatedClips.Clear();
            foleyVariants.Clear();
            lastPlayed.Clear();
            globalSources.Clear();
            globalVoiceSounds.Clear();
            lastPlayedClip = null;
        }
    }
}
