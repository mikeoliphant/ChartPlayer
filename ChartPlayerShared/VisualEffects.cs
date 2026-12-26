using System;
using System.Collections.Generic;
using AudioPlugSharp;

namespace ChartPlayer
{
    public readonly struct VisualEffectFrameContext
    {
        public readonly double SongTime;
        public readonly float DeltaSeconds;
        public readonly float BeatPhase;
        public readonly int CurrentStreak;
        public readonly float PitchOffsetCents;
        public readonly bool IsPaused;

        public VisualEffectFrameContext(
            double songTime,
            float deltaSeconds,
            float beatPhase,
            int currentStreak,
            float pitchOffsetCents,
            bool isPaused)
        {
            SongTime = songTime;
            DeltaSeconds = deltaSeconds;
            BeatPhase = beatPhase;
            CurrentStreak = currentStreak;
            PitchOffsetCents = pitchOffsetCents;
            IsPaused = isPaused;
        }
    }

    public readonly struct NoteHitEvent
    {
        public readonly int StringIndex;
        public readonly int Fret;
        public readonly int HandFret;
        public readonly bool IsChord;
        public readonly bool IsAccent;
        public readonly float Accuracy01;

        public NoteHitEvent(int stringIndex, int fret, int handFret, bool isChord, bool isAccent, float accuracy01)
        {
            StringIndex = stringIndex;
            Fret = fret;
            HandFret = handFret;
            IsChord = isChord;
            IsAccent = isAccent;
            Accuracy01 = accuracy01;
        }
    }

    public readonly struct NoteMissEvent
    {
        public readonly int StringIndex;
        public readonly int Fret;
        public readonly int HandFret;

        public NoteMissEvent(int stringIndex, int fret, int handFret)
        {
            StringIndex = stringIndex;
            Fret = fret;
            HandFret = handFret;
        }
    }

    public interface IVisualEffect
    {
        string Id { get; }
        string DisplayName { get; }
        bool Enabled { get; set; }
        float Intensity { get; set; }

        void Reset();
        void Update(in VisualEffectFrameContext context);
        void Render(FretPlayerScene3D scene);
    }

    public interface INoteEventVisualEffect : IVisualEffect
    {
        void OnNoteHit(in NoteHitEvent evt);
        void OnNoteMiss(in NoteMissEvent evt);
    }

    public sealed class VisualEffectDescriptor
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public Func<IVisualEffect> Factory { get; }

        public VisualEffectDescriptor(string id, string displayName, string description, Func<IVisualEffect> factory)
        {
            Id = id;
            DisplayName = displayName;
            Description = description;
            Factory = factory;
        }
    }

    [Serializable]
    public class VisualEffectConfig
    {
        public string Id { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 1.0f;

        public VisualEffectConfig()
        {
        }

        public VisualEffectConfig(string id, bool enabled = true, float intensity = 1.0f)
        {
            Id = id;
            Enabled = enabled;
            Intensity = Math.Clamp(intensity, 0.0f, 1.0f);
        }

        public VisualEffectConfig Clone()
        {
            return new VisualEffectConfig(Id, Enabled, Intensity);
        }
    }

    public sealed class VisualEffectStack
    {
        public static readonly IReadOnlyList<VisualEffectDescriptor> Catalog = new List<VisualEffectDescriptor>
        {
            new VisualEffectDescriptor(
                HitSparksEffect.EffectId,
                "Hit Sparks",
                "Short burst of string-colored particles on note hits",
                () => new HitSparksEffect()),
            new VisualEffectDescriptor(
                StrikeFlashEffect.EffectId,
                "Strike-Line Flash",
                "Subtle glow pulse at the hit fret and string",
                () => new StrikeFlashEffect()),
            new VisualEffectDescriptor(
                SustainGlowEffect.EffectId,
                "Sustain Ribbon Glow",
                "Soft outer halo along active held sustains",
                () => new SustainGlowEffect()),
            new VisualEffectDescriptor(
                BeatPulseEffect.EffectId,
                "Beat Grid Pulse",
                "Gentle brightness pulse on measure downbeats",
                () => new BeatPulseEffect()),
            new VisualEffectDescriptor(
                StreakAuraEffect.EffectId,
                "Streak Stage Glow",
                "Ambient anchor rail tint that warms with streak milestones",
                () => new StreakAuraEffect()),
            new VisualEffectDescriptor(
                MissIndicatorEffect.EffectId,
                "Subtle Miss Marker",
                "Brief muted X marker when a note passes unhit",
                () => new MissIndicatorEffect())
        };

        readonly List<IVisualEffect> activeEffects = new List<IVisualEffect>();
        readonly HashSet<string> faultedEffectIds = new HashSet<string>();

        public IReadOnlyList<IVisualEffect> ActiveEffects => activeEffects;
        public IReadOnlyList<VisualEffectDescriptor> AvailableCatalog => Catalog;

        public static List<VisualEffectConfig> CreateDefaultConfigs()
        {
            return new List<VisualEffectConfig>
            {
                new VisualEffectConfig(HitSparksEffect.EffectId, enabled: true, intensity: 1.0f),
                new VisualEffectConfig(StrikeFlashEffect.EffectId, enabled: true, intensity: 1.0f),
                new VisualEffectConfig(MissIndicatorEffect.EffectId, enabled: true, intensity: 1.0f)
            };
        }

        public static List<VisualEffectConfig> NormalizeConfigs(IEnumerable<VisualEffectConfig> configs)
        {
            if (configs == null)
                return CreateDefaultConfigs();

            List<VisualEffectConfig> normalized = new List<VisualEffectConfig>();
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (VisualEffectConfig config in configs)
            {
                if (config != null && !string.IsNullOrWhiteSpace(config.Id) && ids.Add(config.Id))
                    normalized.Add(config.Clone());
            }

            return normalized;
        }

        public static IVisualEffect CreateById(string effectId)
        {
            if (string.IsNullOrEmpty(effectId))
                return null;

            for (int i = 0; i < Catalog.Count; i++)
            {
                if (Catalog[i].Id == effectId)
                    return Catalog[i].Factory();
            }

            return null;
        }

        public void AddEffect(IVisualEffect effect)
        {
            if (effect == null || string.IsNullOrEmpty(effect.Id))
                return;

            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i].Id == effect.Id)
                    return;
            }

            faultedEffectIds.Remove(effect.Id);
            activeEffects.Add(effect);
        }

        public bool RemoveEffect(string effectId)
        {
            if (string.IsNullOrEmpty(effectId))
                return false;

            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i].Id == effectId)
                {
                    activeEffects.RemoveAt(i);
                    faultedEffectIds.Remove(effectId);
                    return true;
                }
            }

            return false;
        }

        public void ClearEffects()
        {
            activeEffects.Clear();
            faultedEffectIds.Clear();
        }

        public bool MoveEffect(string effectId, int newIndex)
        {
            if (string.IsNullOrEmpty(effectId) || activeEffects.Count == 0)
                return false;

            int currentIndex = -1;
            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i].Id == effectId)
                {
                    currentIndex = i;
                    break;
                }
            }

            if (currentIndex < 0)
                return false;

            int clampedIndex = Math.Clamp(newIndex, 0, activeEffects.Count - 1);
            if (clampedIndex == currentIndex)
                return false;

            IVisualEffect item = activeEffects[currentIndex];
            activeEffects.RemoveAt(currentIndex);
            activeEffects.Insert(clampedIndex, item);
            return true;
        }

        public void ApplyConfigs(IEnumerable<VisualEffectConfig> configs)
        {
            ClearEffects();

            if (configs == null)
                return;

            foreach (VisualEffectConfig config in configs)
            {
                if (config == null || string.IsNullOrEmpty(config.Id))
                    continue;

                IVisualEffect effect = CreateById(config.Id);
                if (effect == null)
                    continue;

                effect.Enabled = config.Enabled;
                effect.Intensity = Math.Clamp(config.Intensity, 0.0f, 1.0f);
                AddEffect(effect);
            }
        }

        public List<VisualEffectConfig> ExportConfigs()
        {
            var result = new List<VisualEffectConfig>(activeEffects.Count);
            for (int i = 0; i < activeEffects.Count; i++)
            {
                IVisualEffect effect = activeEffects[i];
                result.Add(new VisualEffectConfig(effect.Id, effect.Enabled, effect.Intensity));
            }
            return result;
        }

        public void Reset()
        {
            for (int i = 0; i < activeEffects.Count; i++)
            {
                try
                {
                    activeEffects[i].Reset();
                }
                catch (Exception ex)
                {
                    HandleFault(activeEffects[i], ex);
                }
            }
        }

        public void NotifyNoteHit(in NoteHitEvent evt)
        {
            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i] is INoteEventVisualEffect receiver && receiver.Enabled)
                {
                    try
                    {
                        receiver.OnNoteHit(evt);
                    }
                    catch (Exception ex)
                    {
                        HandleFault(receiver, ex);
                    }
                }
            }
        }

        public void NotifyNoteMiss(in NoteMissEvent evt)
        {
            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i] is INoteEventVisualEffect receiver && receiver.Enabled)
                {
                    try
                    {
                        receiver.OnNoteMiss(evt);
                    }
                    catch (Exception ex)
                    {
                        HandleFault(receiver, ex);
                    }
                }
            }
        }

        public void Update(in VisualEffectFrameContext context)
        {
            for (int i = 0; i < activeEffects.Count; i++)
            {
                IVisualEffect effect = activeEffects[i];
                if (!effect.Enabled)
                    continue;

                try
                {
                    effect.Update(context);
                }
                catch (Exception ex)
                {
                    HandleFault(effect, ex);
                }
            }
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (scene == null)
                return;

            for (int i = 0; i < activeEffects.Count; i++)
            {
                IVisualEffect effect = activeEffects[i];
                if (!effect.Enabled)
                    continue;

                try
                {
                    effect.Render(scene);
                }
                catch (Exception ex)
                {
                    HandleFault(effect, ex);
                }
            }
        }

        public float GetBeatPulseMultiplier()
        {
            for (int i = 0; i < activeEffects.Count; i++)
            {
                if (activeEffects[i] is BeatPulseEffect beatPulse && beatPulse.Enabled)
                    return beatPulse.CurrentMultiplier;
            }

            return 1.0f;
        }

        void HandleFault(IVisualEffect effect, Exception ex)
        {
            if (effect == null)
                return;

            effect.Enabled = false;

            if (faultedEffectIds.Add(effect.Id))
            {
                Logger.Log($"Visual effect '{effect.Id}' disabled due to error: {ex.Message}");
            }
        }
    }
}
