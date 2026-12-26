using System;
using UILayout;

namespace ChartPlayer
{
    public sealed class HitSparksEffect : INoteEventVisualEffect
    {
        public const string EffectId = "hit_sparks";
        const int MaxParticles = 384;
        const float Gravity = 3.2f;

        struct SparkParticle
        {
            public bool Active;
            public float Fret;
            public int StringIndex;
            public float Age;
            public float Duration;
            public float DriftX;
            public float DriftY;
            public float Phase;
            public float IntensityScale;
        }

        readonly SparkParticle[] pool = new SparkParticle[MaxParticles];
        readonly Random rng = new Random();
        int writeIndex = 0;

        public string Id => EffectId;
        public string DisplayName => "Hit Sparks";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 1.0f;

        public void Reset()
        {
            Array.Clear(pool, 0, pool.Length);
            writeIndex = 0;
        }

        public void OnNoteHit(in NoteHitEvent evt)
        {
            if (!Enabled || Intensity <= 0.001f)
                return;

            float fret = evt.Fret == 0 ? (evt.HandFret + 1.5f) : evt.Fret;
            int count = evt.IsChord ? 6 : 10;
            float scale = Math.Clamp(0.65f + (0.35f * evt.Accuracy01) + (evt.IsAccent ? 0.25f : 0.0f), 0.3f, 1.35f);

            for (int i = 0; i < count; i++)
            {
                double angle = (Math.PI * 2.0 * i / count) + ((rng.NextDouble() - 0.5) * 0.35);
                float speed = 0.9f + ((float)rng.NextDouble() * 1.1f);

                pool[writeIndex] = new SparkParticle
                {
                    Active = true,
                    Fret = fret,
                    StringIndex = evt.StringIndex,
                    Age = 0.0f,
                    Duration = 0.45f + ((float)rng.NextDouble() * 0.25f),
                    DriftX = (float)Math.Cos(angle) * speed,
                    DriftY = ((float)Math.Sin(angle) * speed * 1.4f) + 0.8f,
                    Phase = (float)(rng.NextDouble() * Math.PI * 2.0),
                    IntensityScale = scale
                };

                writeIndex = (writeIndex + 1) % MaxParticles;
            }
        }

        public void OnNoteMiss(in NoteMissEvent evt)
        {
        }

        public void Update(in VisualEffectFrameContext context)
        {
            if (context.IsPaused || context.DeltaSeconds <= 0.0f)
                return;

            float dt = Math.Clamp(context.DeltaSeconds, 0.0f, 0.1f);
            for (int i = 0; i < MaxParticles; i++)
            {
                if (!pool[i].Active)
                    continue;

                pool[i].Age += dt;
                if (pool[i].Age >= pool[i].Duration)
                    pool[i].Active = false;
            }
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (Intensity <= 0.001f || !scene.DisplayNotes)
                return;

            UIImage sparkPixel = Layout.Current.GetImage("GuitarDetected");
            if (sparkPixel == null)
                return;

            float intensity = Math.Clamp(Intensity, 0.0f, 1.0f);

            for (int i = 0; i < MaxParticles; i++)
            {
                if (!pool[i].Active)
                    continue;

                ref readonly SparkParticle sp = ref pool[i];
                if (sp.StringIndex < 0 || sp.StringIndex >= scene.NumStrings)
                    continue;

                float age = sp.Age;
                float progress = age / sp.Duration;
                float fade = MathF.Pow(1.0f - progress, 1.5f) * intensity;
                float twinkle = 0.75f + (0.25f * MathF.Sin((age * 38.0f) + sp.Phase));

                float fretX = (sp.Fret - 0.5f) + (sp.DriftX * age);
                float heightY = scene.GetEffectStringHeight(scene.GetEffectStringOffset(sp.StringIndex))
                    + (sp.DriftY * age)
                    - (0.5f * Gravity * age * age);

                float scale = (0.022f * sp.IntensityScale * (1.0f - (progress * 0.65f))) * twinkle;

                UIColor outerColor = scene.GetEffectStringColor(sp.StringIndex);
                outerColor.A = (byte)Math.Clamp(fade * 255.0f, 0.0f, 255.0f);
                scene.DrawEffectVerticalImage(sparkPixel, fretX, scene.StartTime, heightY, outerColor, scale);

                UIColor coreColor = UIColor.White;
                coreColor.A = (byte)Math.Clamp(fade * fade * 255.0f, 0.0f, 255.0f);
                scene.DrawEffectVerticalImage(sparkPixel, fretX, scene.StartTime, heightY, coreColor, scale * 0.55f);
            }
        }
    }

    public sealed class StrikeFlashEffect : INoteEventVisualEffect
    {
        public const string EffectId = "strike_flash";
        const int MaxFlashes = 64;
        const float FlashDuration = 0.65f;
        const float FadeTail = 0.50f;

        struct FlashItem
        {
            public bool Active;
            public float Fret;
            public int StringIndex;
            public float Age;
            public float Accuracy01;
        }

        readonly FlashItem[] pool = new FlashItem[MaxFlashes];
        int writeIndex = 0;

        public string Id => EffectId;
        public string DisplayName => "Strike-Line Flash";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 1.0f;

        public void Reset()
        {
            Array.Clear(pool, 0, pool.Length);
            writeIndex = 0;
        }

        public void OnNoteHit(in NoteHitEvent evt)
        {
            if (!Enabled || Intensity <= 0.001f)
                return;

            pool[writeIndex] = new FlashItem
            {
                Active = true,
                Fret = evt.Fret == 0 ? (evt.HandFret + 1.5f) : evt.Fret,
                StringIndex = evt.StringIndex,
                Age = 0.0f,
                Accuracy01 = Math.Clamp(evt.Accuracy01, 0.25f, 1.0f)
            };

            writeIndex = (writeIndex + 1) % MaxFlashes;
        }

        public void OnNoteMiss(in NoteMissEvent evt)
        {
        }

        public void Update(in VisualEffectFrameContext context)
        {
            if (context.IsPaused || context.DeltaSeconds <= 0.0f)
                return;

            float dt = Math.Clamp(context.DeltaSeconds, 0.0f, 0.1f);
            for (int i = 0; i < MaxFlashes; i++)
            {
                if (!pool[i].Active)
                    continue;

                pool[i].Age += dt;
                if (pool[i].Age >= FlashDuration)
                    pool[i].Active = false;
            }
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (Intensity <= 0.001f || !scene.DisplayNotes)
                return;

            UIImage glowPx = Layout.Current.GetImage("GuitarDetected");
            if (glowPx == null)
                return;

            float intensity = Math.Clamp(Intensity, 0.0f, 1.0f);

            for (int i = 0; i < MaxFlashes; i++)
            {
                if (!pool[i].Active)
                    continue;

                ref readonly FlashItem hf = ref pool[i];
                float age = hf.Age;
                float holdTime = Math.Max(0.0f, FlashDuration - FadeTail);
                float fadeWindow = FlashDuration - holdTime;
                float fadeProgress = (age <= holdTime) ? 0.0f : (age - holdTime) / fadeWindow;
                float alpha = MathF.Pow(1.0f - fadeProgress, 1.35f) * intensity * hf.Accuracy01;

                float growProgress = age / FlashDuration;
                float easedGrow = 1.0f - ((1.0f - growProgress) * (1.0f - growProgress));

                UIColor burstColor = (hf.StringIndex >= 0 && hf.StringIndex < scene.NumStrings)
                    ? scene.GetEffectStringColor(hf.StringIndex)
                    : UIColor.White;
                burstColor.A = (byte)Math.Clamp(alpha * 70.0f, 0.0f, 255.0f);

                float fretX = hf.Fret - 0.5f;
                float baseY = scene.GetEffectStringHeight(scene.GetEffectStringOffset(Math.Clamp(hf.StringIndex, 0, Math.Max(0, scene.NumStrings - 1))));

                scene.DrawEffectVerticalImage(glowPx, fretX, scene.StartTime, baseY, burstColor, 0.08f + (easedGrow * 0.10f));
            }
        }
    }

    public sealed class SustainGlowEffect : IVisualEffect
    {
        public const string EffectId = "sustain_glow";
        float pitchLockFactor = 1.0f;

        public string Id => EffectId;
        public string DisplayName => "Sustain Ribbon Glow";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 0.8f;

        public void Reset()
        {
            pitchLockFactor = 1.0f;
        }

        public void Update(in VisualEffectFrameContext context)
        {
            float absCents = Math.Clamp(Math.Abs(context.PitchOffsetCents), 0.0f, 50.0f);
            float targetLock = 1.0f - (absCents / 50.0f) * 0.45f;
            float alpha = 1.0f - MathF.Exp(-10.0f * Math.Clamp(context.DeltaSeconds, 0.0f, 0.1f));
            pitchLockFactor += (targetLock - pitchLockFactor) * alpha;
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (Intensity <= 0.001f || !scene.DisplayNotes)
                return;

            scene.RenderActiveSustainHalos(Math.Clamp(Intensity, 0.0f, 1.0f) * pitchLockFactor);
        }
    }

    public sealed class BeatPulseEffect : IVisualEffect
    {
        public const string EffectId = "beat_pulse";

        public string Id => EffectId;
        public string DisplayName => "Beat Grid Pulse";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 0.7f;
        public float CurrentMultiplier { get; private set; } = 1.0f;

        public void Reset()
        {
            CurrentMultiplier = 1.0f;
        }

        public void Update(in VisualEffectFrameContext context)
        {
            float phase = Math.Clamp(context.BeatPhase, 0.0f, 1.0f);
            // Smooth pulse peaking at downbeat (phase == 0)
            float pulse = MathF.Exp(-phase * 6.0f);
            CurrentMultiplier = 1.0f + (pulse * 0.55f * Math.Clamp(Intensity, 0.0f, 1.0f));
        }

        public void Render(FretPlayerScene3D scene)
        {
            // Applied as a pure color multiplier in FretPlayerScene3D.DrawBeat
        }
    }

    public sealed class StreakAuraEffect : IVisualEffect
    {
        public const string EffectId = "streak_aura";
        float currentWarmth = 0.0f;

        public string Id => EffectId;
        public string DisplayName => "Streak Stage Glow";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 0.75f;

        public void Reset()
        {
            currentWarmth = 0.0f;
        }

        public void Update(in VisualEffectFrameContext context)
        {
            float target = 0.0f;
            if (context.CurrentStreak >= 100)
                target = 1.0f;
            else if (context.CurrentStreak >= 50)
                target = 0.72f;
            else if (context.CurrentStreak >= 25)
                target = 0.45f;
            else if (context.CurrentStreak >= 10)
                target = 0.25f;

            float alpha = 1.0f - MathF.Exp(-4.0f * Math.Clamp(context.DeltaSeconds, 0.0f, 0.1f));
            currentWarmth += (target - currentWarmth) * alpha;
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (Intensity <= 0.001f || currentWarmth <= 0.01f || !scene.DisplayNotes)
                return;

            scene.RenderStreakAuraRails(currentWarmth, Math.Clamp(Intensity, 0.0f, 1.0f));
        }
    }

    public sealed class MissIndicatorEffect : INoteEventVisualEffect
    {
        public const string EffectId = "miss_indicator";
        const int MaxMarkers = 32;
        const float MarkerDuration = 0.35f;

        struct MissMarker
        {
            public bool Active;
            public float Fret;
            public int StringIndex;
            public float Age;
        }

        readonly MissMarker[] pool = new MissMarker[MaxMarkers];
        int writeIndex = 0;

        public string Id => EffectId;
        public string DisplayName => "Subtle Miss Marker";
        public bool Enabled { get; set; } = true;
        public float Intensity { get; set; } = 0.85f;

        public void Reset()
        {
            Array.Clear(pool, 0, pool.Length);
            writeIndex = 0;
        }

        public void OnNoteHit(in NoteHitEvent evt)
        {
        }

        public void OnNoteMiss(in NoteMissEvent evt)
        {
            if (!Enabled || Intensity <= 0.001f)
                return;

            pool[writeIndex] = new MissMarker
            {
                Active = true,
                Fret = evt.Fret == 0 ? (evt.HandFret + 1.5f) : evt.Fret,
                StringIndex = evt.StringIndex,
                Age = 0.0f
            };

            writeIndex = (writeIndex + 1) % MaxMarkers;
        }

        public void Update(in VisualEffectFrameContext context)
        {
            if (context.IsPaused || context.DeltaSeconds <= 0.0f)
                return;

            float dt = Math.Clamp(context.DeltaSeconds, 0.0f, 0.1f);
            for (int i = 0; i < MaxMarkers; i++)
            {
                if (!pool[i].Active)
                    continue;

                pool[i].Age += dt;
                if (pool[i].Age >= MarkerDuration)
                    pool[i].Active = false;
            }
        }

        public void Render(FretPlayerScene3D scene)
        {
            if (Intensity <= 0.001f || !scene.DisplayNotes)
                return;

            UIImage px = Layout.Current.GetImage("NoteMute");
            if (px == null)
                return;

            float intensity = Math.Clamp(Intensity, 0.0f, 1.0f);

            for (int i = 0; i < MaxMarkers; i++)
            {
                if (!pool[i].Active)
                    continue;

                ref readonly MissMarker mf = ref pool[i];
                float progress = mf.Age / MarkerDuration;
                float alpha = MathF.Pow(1.0f - progress, 1.35f) * intensity;

                UIColor redFlash = UIColor.Red;
                redFlash.A = (byte)Math.Clamp(alpha * 110.0f, 0.0f, 255.0f);

                float fretX = mf.Fret - 0.5f;
                int safeString = Math.Clamp(mf.StringIndex, 0, Math.Max(0, scene.NumStrings - 1));
                float height = scene.GetEffectStringHeight(scene.GetEffectStringOffset(safeString));

                scene.DrawEffectVerticalImage(px, fretX, scene.StartTime, height, redFlash, 0.12f);
            }
        }
    }
}
