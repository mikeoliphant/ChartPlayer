using System;
using System.Numerics;

namespace ChartPlayer
{
    public enum EHighwayCameraMode
    {
        Dynamic,
        FixedAnchor,
        FullNeck
    }

    public class FretCamera : Camera3D
    {
        public float CameraDistance { get; private set; } = 70;
        public float FocusDist { get; set; } = 600;
        public EHighwayCameraMode Mode { get; set; } = EHighwayCameraMode.Dynamic;
        public float FixedMinFret { get; set; } = 1;
        public float FixedMaxFret { get; set; } = 12;

        const float MinSpanFrets = 8.0f;
        const float MarginFrets = 1.5f;
        const float PositionSmoothTime = 1.45f;
        const float DistanceSmoothTime = 1.80f;
        const float PositionDeadzoneFrets = 2.0f;
        const float DistanceDeadzone = 4.0f;

        float targetCameraDistance = 75;
        float smoothedTargetPositionFret = 4;
        float smoothedTargetDistance = 75;
        float positionFret = 4;
        float positionVelocity = 0;
        float distanceVelocity = 0;

        public FretCamera()
        {
            Position = new Vector3(0, 0, 5);
            Up = Vector3.UnitY;
            Forward = new Vector3(0, 0, -1);

            FieldOfView = (float)Math.PI / 4.0f;
        }

        static float SafeFinite(float value, float fallback)
        {
            return (float.IsNaN(value) || float.IsInfinity(value)) ? fallback : value;
        }

        static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float deltaTime)
        {
            smoothTime = Math.Max(0.0001f, smoothTime);
            float omega = 2.0f / smoothTime;
            float x = omega * deltaTime;
            float exp = 1.0f / (1.0f + x + (0.48f * x * x) + (0.235f * x * x * x));
            float change = current - target;
            float temp = (velocity + (omega * change)) * deltaTime;
            velocity = (velocity - (omega * temp)) * exp;
            return target + ((change + temp) * exp);
        }

        public void Update(float minFret, float maxFret, float targetFocusFret, float focusZ, float deltaSeconds, bool snapImmediately)
        {
            float clampedDt = Math.Clamp(SafeFinite(deltaSeconds, 0.016f), 0.0f, 0.1f);

            float desiredMin;
            float desiredMax;

            switch (Mode)
            {
                case EHighwayCameraMode.FullNeck:
                    desiredMin = 0.0f;
                    desiredMax = 24.0f;
                    break;

                case EHighwayCameraMode.FixedAnchor:
                    desiredMin = Math.Clamp(SafeFinite(FixedMinFret, 1.0f), 0.0f, 23.0f);
                    desiredMax = Math.Clamp(SafeFinite(FixedMaxFret, 12.0f), desiredMin + MinSpanFrets, 24.0f);
                    break;

                default:
                    if (minFret <= maxFret)
                    {
                        desiredMin = Math.Max(0.0f, SafeFinite(minFret, 1.0f) - MarginFrets);
                        desiredMax = Math.Min(24.0f, SafeFinite(maxFret, 5.0f) + MarginFrets);

                        float span = desiredMax - desiredMin;
                        if (span < MinSpanFrets)
                        {
                            float center = (desiredMin + desiredMax) * 0.5f;
                            desiredMin = Math.Max(0.0f, center - (MinSpanFrets * 0.5f));
                            desiredMax = Math.Min(24.0f, desiredMin + MinSpanFrets);
                            desiredMin = Math.Max(0.0f, desiredMax - MinSpanFrets);
                        }
                    }
                    else
                    {
                        float fallbackCenter = Math.Clamp(SafeFinite(targetFocusFret, 3.0f), 2.5f, 21.5f);
                        desiredMin = fallbackCenter - 2.5f;
                        desiredMax = fallbackCenter + 2.5f;
                    }
                    break;
            }

            float fretDist = Math.Max(0.0f, (desiredMax - desiredMin) - 10.0f);
            float rawTargetDistance = 65.0f + (Math.Max(fretDist, 4.0f) * 3.0f);

            float rawTargetPositionFret = (desiredMin + desiredMax) * 0.5f;
            if (Mode == EHighwayCameraMode.Dynamic)
            {
                rawTargetPositionFret = Math.Clamp(rawTargetPositionFret, Math.Max(0.0f, targetFocusFret - 3.0f), targetFocusFret + 5.0f);
            }

            rawTargetPositionFret = Math.Clamp(SafeFinite(rawTargetPositionFret, 4.0f), 2.5f, 22.0f);
            rawTargetDistance = SafeFinite(rawTargetDistance, 77.0f);

            if (snapImmediately)
            {
                smoothedTargetPositionFret = rawTargetPositionFret;
                smoothedTargetDistance = rawTargetDistance;
                positionFret = rawTargetPositionFret;
                CameraDistance = rawTargetDistance;
                positionVelocity = 0.0f;
                distanceVelocity = 0.0f;
            }
            else
            {
                // Apply deadzone in Dynamic mode so tiny note-window churn doesn't creep the camera
                if (Mode != EHighwayCameraMode.Dynamic || Math.Abs(rawTargetPositionFret - smoothedTargetPositionFret) > PositionDeadzoneFrets)
                    smoothedTargetPositionFret = rawTargetPositionFret;

                if (Mode != EHighwayCameraMode.Dynamic || Math.Abs(rawTargetDistance - smoothedTargetDistance) > DistanceDeadzone)
                    smoothedTargetDistance = rawTargetDistance;

                float posSmooth = (Mode == EHighwayCameraMode.Dynamic) ? PositionSmoothTime : 0.45f;
                float distSmooth = (Mode == EHighwayCameraMode.Dynamic) ? DistanceSmoothTime : 0.45f;

                positionFret = SafeFinite(
                    SmoothDamp(positionFret, smoothedTargetPositionFret, ref positionVelocity, posSmooth, clampedDt),
                    smoothedTargetPositionFret);
                CameraDistance = SafeFinite(
                    SmoothDamp(CameraDistance, smoothedTargetDistance, ref distanceVelocity, distSmooth, clampedDt),
                    smoothedTargetDistance);
            }

            targetCameraDistance = smoothedTargetDistance;

            float safeFov = SafeFinite(FieldOfView, (float)Math.PI / 4.0f);
            FieldOfView = Math.Clamp(safeFov, 0.35f, 1.4f);

            float fretOffset = (10.0f - positionFret) / 4.0f;
            float camX = SafeFinite(FretPlayerScene3D.GetFretPosition(Math.Clamp(positionFret + fretOffset, 0.0f, 24.0f)), 0.0f);
            float camZ = SafeFinite(SafeFinite(focusZ, 0.0f) + CameraDistance, CameraDistance);
            float lookX = SafeFinite(FretPlayerScene3D.GetFretPosition(Math.Clamp(positionFret, 0.0f, 24.0f)), camX);
            float lookZ = SafeFinite(camZ - (FocusDist * 0.3f), camZ - 180.0f);

            Position = new Vector3(camX, 50.0f, camZ);
            SetLookAt(new Vector3(lookX, 0.0f, lookZ));
        }
    }
}
